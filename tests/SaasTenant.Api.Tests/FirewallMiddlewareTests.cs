using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SaasTenant.Api.Middleware;
using SaasTenant.Api.Options;
using Xunit;

namespace SaasTenant.Api.Tests;

public sealed class FirewallMiddlewareTests
{
    [Fact]
    public async Task Normal_Request_Reaches_Next_Middleware()
    {
        var reached = false;
        var (context, middleware) = Create(terminal: _ =>
        {
            reached = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context);

        reached.Should().BeTrue();
        context.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
    }

    [Fact]
    public async Task Encoded_Path_Traversal_Is_Blocked_Before_Routing()
    {
        var reached = false;
        var (context, middleware) = Create(
            rawTarget: "/api/projects/%2e%2e%2fetc%2fpasswd",
            terminal: _ =>
            {
                reached = true;
                return Task.CompletedTask;
            });

        await middleware.InvokeAsync(context);

        reached.Should().BeFalse();
        context.Response.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
    }

    [Fact]
    public async Task Denied_Ip_Range_Is_Blocked()
    {
        var options = new FirewallOptions
        {
            DeniedIpRanges = new[] { "192.168.10.0/24" }
        };
        var (context, middleware) = Create(
            options,
            ip: IPAddress.Parse("192.168.10.42"));

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
    }

    [Fact]
    public async Task Allow_List_Blocks_Unknown_Ip()
    {
        var options = new FirewallOptions
        {
            AllowedIpRanges = new[] { "127.0.0.1" }
        };
        var (context, middleware) = Create(
            options,
            ip: IPAddress.Parse("10.0.0.5"));

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
    }

    [Fact]
    public async Task Known_Oversized_Content_Length_Is_Blocked()
    {
        var options = new FirewallOptions { MaxRequestBodySizeBytes = 16 };
        var (context, middleware) = Create(options);
        context.Request.ContentLength = 1024;

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status413PayloadTooLarge);
    }

    [Fact]
    public async Task Chunked_Body_Over_Limit_Is_Blocked_While_Reading()
    {
        var options = new FirewallOptions { MaxRequestBodySizeBytes = 4 };
        var (context, middleware) = Create(
            options,
            method: "POST",
            terminal: async ctx => await ctx.Request.Body.CopyToAsync(Stream.Null));
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("12345"));

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status413PayloadTooLarge);
    }

    [Fact]
    public async Task Unexpected_Http_Method_Is_Blocked()
    {
        var (context, middleware) = Create(method: "TRACE");

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status405MethodNotAllowed);
    }

    [Fact]
    public async Task Security_Headers_Are_Added_To_Responses()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        var middleware = new SecurityHeadersMiddleware(
            _ => Task.CompletedTask,
            new TestHostEnvironment());

        await middleware.InvokeAsync(context);

        context.Response.Headers["X-Content-Type-Options"].ToString().Should().Be("nosniff");
        context.Response.Headers["X-Frame-Options"].ToString().Should().Be("DENY");
        context.Response.Headers["Referrer-Policy"].ToString().Should().Be("no-referrer");
        context.Response.Headers["Content-Security-Policy"].ToString()
            .Should().Contain("frame-ancestors 'none'");
        context.Response.Headers["Strict-Transport-Security"].ToString().Should().BeEmpty();
    }

    private static (DefaultHttpContext Context, FirewallMiddleware Middleware) Create(
        FirewallOptions? options = null,
        string method = "GET",
        string path = "/health",
        string? rawTarget = null,
        IPAddress? ip = null,
        RequestDelegate? terminal = null)
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Features.Get<IHttpRequestFeature>()!.RawTarget = rawTarget ?? path;
        context.Connection.RemoteIpAddress = ip ?? IPAddress.Loopback;

        var middleware = new FirewallMiddleware(
            terminal ?? (_ => Task.CompletedTask),
            Microsoft.Extensions.Options.Options.Create(options ?? new FirewallOptions()),
            NullLogger<FirewallMiddleware>.Instance);

        return (context, middleware);
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "SaasTenant.Api.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
