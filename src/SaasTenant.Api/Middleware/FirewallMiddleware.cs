using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SaasTenant.Api.Options;

namespace SaasTenant.Api.Middleware;

/// <summary>
/// A small, dependency-free request firewall. It is not a replacement for a
/// real WAF or reverse proxy, but it blocks common cheap attacks before they
/// reach routing, authentication, or EF Core:
///   - IP allow/deny lists (deny wins)
///   - path traversal / encoded traversal / null bytes
///   - unexpected HTTP methods
///   - oversized request bodies, including chunked requests without Content-Length
/// </summary>
public sealed class FirewallMiddleware
{
    private static readonly string[] AllowedMethods =
        { "GET", "POST", "PUT", "DELETE", "PATCH", "OPTIONS", "HEAD" };

    private readonly RequestDelegate _next;
    private readonly FirewallOptions _options;
    private readonly ILogger<FirewallMiddleware> _logger;
    private readonly IPNetwork[] _deniedRanges;
    private readonly IPNetwork[] _allowedRanges;

    public FirewallMiddleware(
        RequestDelegate next,
        IOptions<FirewallOptions> options,
        ILogger<FirewallMiddleware> logger)
    {
        _next = next;
        _options = options.Value;
        _logger = logger;
        _deniedRanges = ParseRanges(_options.DeniedIpRanges);
        _allowedRanges = ParseRanges(_options.AllowedIpRanges);
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var clientIp = context.Connection.RemoteIpAddress;

        if (clientIp is not null && Matches(clientIp, _deniedRanges))
        {
            await RejectAsync(context, StatusCodes.Status403Forbidden,
                "Client IP is blocked.", "Firewall:ClientDenied");
            return;
        }

        if (_allowedRanges.Length > 0 &&
            (clientIp is null || !Matches(clientIp, _allowedRanges)))
        {
            await RejectAsync(context, StatusCodes.Status403Forbidden,
                "Client IP is not allowed.", "Firewall:ClientNotAllowed");
            return;
        }

        // RawTarget preserves the exact bytes the client sent. Request.Path is
        // already decoded, so checking both defeats naive %2e%2e bypass attempts.
        var rawTarget = context.Features.Get<IHttpRequestFeature>()?.RawTarget
            ?? context.Request.Path.Value
            ?? string.Empty;

        if (ContainsTraversal(rawTarget))
        {
            _logger.LogWarning("Firewall blocked suspicious path from {ClientIp}: {RawTarget}",
                clientIp, Truncate(rawTarget, 200));
            await RejectAsync(context, StatusCodes.Status400BadRequest,
                "The request path is not valid.", "Firewall:InvalidPath");
            return;
        }

        if (!AllowedMethods.Contains(context.Request.Method, StringComparer.OrdinalIgnoreCase))
        {
            await RejectAsync(context, StatusCodes.Status405MethodNotAllowed,
                "The HTTP method is not allowed.", "Firewall:MethodNotAllowed");
            return;
        }

        if (context.Request.ContentLength is long contentLength)
        {
            if (contentLength > _options.MaxRequestBodySizeBytes)
            {
                await RejectAsync(context, StatusCodes.Status413PayloadTooLarge,
                    "The request body is too large.", "Firewall:BodyTooLarge");
                return;
            }

            // Known-length bodies are already bounded by Kestrel. Wrapping them
            // would replace Kestrel's PipeReader-backed stream and break minimal
            // API JSON binding, so only chunked bodies need the counting stream.
            await _next(context);
            return;
        }

        var originalBody = context.Request.Body;
        context.Request.Body = new LimitedRequestBodyStream(originalBody, _options.MaxRequestBodySizeBytes);

        try
        {
            await _next(context);
        }
        catch (RequestTooLargeException)
        {
            if (!context.Response.HasStarted)
                await RejectAsync(context, StatusCodes.Status413PayloadTooLarge,
                    "The request body is too large.", "Firewall:BodyTooLarge");
        }
        finally
        {
            context.Request.Body = originalBody;
        }
    }

    private static bool ContainsTraversal(string value)
    {
        if (value.IndexOf('\0') >= 0 || value.IndexOfAny(new[] { '\r', '\n' }) >= 0)
            return true;

        string decoded;
        try
        {
            decoded = Uri.UnescapeDataString(value);
        }
        catch (UriFormatException)
        {
            // Malformed percent-encoding is itself suspicious.
            return true;
        }

        return decoded.Contains("..", StringComparison.Ordinal)
            || decoded.Contains('\\');
    }

    private static IPNetwork[] ParseRanges(IEnumerable<string> ranges) =>
        ranges
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(TryParseRange)
            .Where(n => n is not null)
            .Select(n => n!.Value)
            .ToArray();

    private static IPNetwork? TryParseRange(string value)
    {
        value = value.Trim();

        if (IPNetwork.TryParse(value, out var network))
            return network;

        if (IPAddress.TryParse(value, out var address))
            return new IPNetwork(address, address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128);

        return null;
    }

    private static bool Matches(IPAddress address, IPNetwork[] ranges) =>
        ranges.Any(range => range.Contains(address));

    private static async Task RejectAsync(
        HttpContext context,
        int statusCode,
        string detail,
        string type)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/problem+json; charset=utf-8";
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = statusCode,
            Title = "Request rejected",
            Detail = detail,
            Type = type
        });
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max] + "...";

    /// <summary>
    /// Stream wrapper that enforces the body limit even when the client uses
    /// chunked transfer encoding and no Content-Length header is available.
    /// </summary>
    private sealed class LimitedRequestBodyStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _limit;
        private long _bytesRead;

        public LimitedRequestBodyStream(Stream inner, long limit)
        {
            _inner = inner;
            _limit = limit;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            if (_bytesRead >= _limit)
                throw new RequestTooLargeException();

            var allowed = (int)Math.Min(buffer.Length, _limit - _bytesRead);
            var read = await _inner.ReadAsync(buffer[..allowed], cancellationToken);
            _bytesRead += read;
            return read;
        }

        public override async Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken)
        {
            if (_bytesRead >= _limit)
                throw new RequestTooLargeException();

            var allowed = (int)Math.Min(count, _limit - _bytesRead);
            var read = await _inner.ReadAsync(buffer, offset, allowed, cancellationToken);
            _bytesRead += read;
            return read;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_bytesRead >= _limit)
                throw new RequestTooLargeException();

            var allowed = (int)Math.Min(count, _limit - _bytesRead);
            var read = _inner.Read(buffer, offset, allowed);
            _bytesRead += read;
            return read;
        }

        public override int ReadByte()
        {
            if (_bytesRead >= _limit)
                throw new RequestTooLargeException();

            _bytesRead++;
            return _inner.ReadByte();
        }

        public override void Flush() => _inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask DisposeAsync()
        {
            await _inner.DisposeAsync();
            GC.SuppressFinalize(this);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _inner.Dispose();
            base.Dispose(disposing);
        }
    }

    private sealed class RequestTooLargeException : Exception;
}
