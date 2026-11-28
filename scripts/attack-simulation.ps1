param(
  [string] $BaseUrl = 'http://localhost:5135',
  [string] $Email = 'acme@saastenant.local',
  [string] $Password = 'Acme12345!'
)

$ErrorActionPreference = 'Stop'

function Invoke-Curl {
  param(
    [string] $Method,
    [string] $Path,
    [object] $Body,
    [string] $Token
  )

  $argsList = @('-4', '-sS', '--path-as-is', '-X', $Method, "$BaseUrl$Path", '-w', "`n%{http_code}")

  if ($Token) {
    $argsList += @('-H', "Authorization: Bearer $Token")
  }

  $tempFile = $null
  if ($null -ne $Body) {
    # Avoid PowerShell stripping embedded quotes when invoking curl.exe.
    $json = $Body | ConvertTo-Json -Depth 8 -Compress
    $tempFile = [System.IO.Path]::GetTempFileName()
    [System.IO.File]::WriteAllText(
      $tempFile,
      $json,
      (New-Object System.Text.UTF8Encoding($false)))
    $argsList += @('-H', 'Content-Type: application/json', '--data-binary', "@$tempFile")
  }

  try {
    $raw = (& curl.exe @argsList | Out-String).TrimEnd("`r", "`n")
  }
  finally {
    if ($tempFile) { Remove-Item $tempFile -Force -ErrorAction SilentlyContinue }
  }
  $lines = $raw -split "`r?`n"
  $status = [int] $lines[-1]
  $text = if ($lines.Count -gt 1) { ($lines[0..($lines.Count - 2)] -join "`n") } else { '' }

  $jsonResult = $null
  if ($text) {
    try { $jsonResult = $text | ConvertFrom-Json } catch { $jsonResult = $null }
  }

  [pscustomobject]@{ Status = $status; Text = $text; Json = $jsonResult }
}

function Show-Result {
  param([string] $Name, [int] $Actual, [int] $Expected)

  $mark = if ($Actual -eq $Expected) { 'PASS' } else { 'CHECK' }
  Write-Host ("[{0}] {1,-38} -> {2} (expected {3})" -f $mark, $Name, $Actual, $Expected)
}

$login = Invoke-Curl 'POST' '/api/auth/login' @{ email = $Email; password = $Password }
if ($login.Status -ne 200 -or -not $login.Json.accessToken) {
  throw "Login failed: HTTP $($login.Status) $($login.Text). Run seed-demo.ps1 first."
}
$token = $login.Json.accessToken

Write-Host 'Attack simulation against the hardened API'
Write-Host "Target: $BaseUrl"
Write-Host ''

$malformedRaw = (& curl.exe -4 -sS --path-as-is -o NUL -w '%{http_code}' -X POST `
  "$BaseUrl/api/auth/login" -H 'Content-Type: application/json' `
  --data-binary '{ this is not json').Trim()
Show-Result 'Malformed JSON body' ([int] $malformedRaw) 400

$traversal = Invoke-Curl 'GET' '/api/projects/%2e%2e%2fetc%2fpasswd'
Show-Result 'Encoded path traversal' $traversal.Status 400

$badMethod = Invoke-Curl 'TRACE' '/health'
Show-Result 'Unexpected HTTP method' $badMethod.Status 405

$body = '{"name":"' + ('A' * 1200000) + '"}'
$payloadFile = Join-Path $env:TEMP 'saastenant-oversized-body.json'
Set-Content -Path $payloadFile -Value $body -NoNewline -Encoding UTF8
$oversizedRaw = (& curl.exe -4 -sS --path-as-is -o NUL -w '%{http_code}' -X POST `
  "$BaseUrl/api/projects" -H "Authorization: Bearer $token" `
  -H 'Content-Type: application/json' --data-binary "@$payloadFile").Trim()
Remove-Item $payloadFile -Force -ErrorAction SilentlyContinue
Show-Result 'Oversized request body' ([int] $oversizedRaw) 413

$fakeToken = Invoke-Curl 'GET' '/api/projects' -Token 'eyJhbGciOiJIUzI1NiJ9.eyJ0ZW5hbnRfaWQiOiJmYWtlIn0.fake'
Show-Result 'Forged JWT' $fakeToken.Status 401

$sqliSearch = [uri]::EscapeDataString("' OR 1=1 --")
$sqli = Invoke-Curl 'GET' "/api/projects?search=$sqliSearch" -Token $token
Show-Result 'SQL injection in search' $sqli.Status 200
Write-Host ("         totalCount for injection string = {0} (expect 0)" -f $sqli.Json.totalCount)

$xssSearch = [uri]::EscapeDataString('<script>alert(1)</script>')
$xss = Invoke-Curl 'GET' "/api/projects?search=$xssSearch" -Token $token
Show-Result 'XSS payload in search' $xss.Status 200
Write-Host ("         raw <script> present in response = {0} (expect False)" -f ($xss.Text -match '<script>'))

$headers = (& curl.exe -4 -sS -D - -o NUL "$BaseUrl/health") -join "`n"
Write-Host ''
Write-Host 'Security headers on /health:'
foreach ($header in @('X-Content-Type-Options', 'X-Frame-Options', 'Content-Security-Policy', 'Referrer-Policy')) {
  $present = $headers -match "(?i)$([regex]::Escape($header)):"
  Write-Host ("  {0,-26} {1}" -f $header, $(if ($present) { 'present' } else { 'MISSING' }))
}

Write-Host ''
Write-Host 'Rate-limit burst (120 login attempts):'
$codes = 1..120 | ForEach-Object {
  (& curl.exe -4 -sS -o NUL -w '%{http_code}' -X POST "$BaseUrl/api/auth/login" `
    -H 'Content-Type: application/json' `
    --data-binary '{"email":"nobody@example.test","password":"Wrong12345!"}').Trim()
}
$tooMany = @($codes | Where-Object { $_ -eq '429' }).Count
Write-Host "  429 responses = $tooMany (expected > 0 once the 100/min auth limit is reached)"

Write-Host ''
Write-Host 'Done. See docs/security.md for what each control protects against.'
