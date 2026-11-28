param(
  [string] $BaseUrl = 'http://localhost:5135'
)

$ErrorActionPreference = 'Stop'

function Invoke-Api {
  param(
    [string] $Method,
    [string] $Path,
    [object] $Body,
    [string] $Token,
    [string] $IfMatch
  )

  $argsList = @('-4', '-sS', '-X', $Method, "$BaseUrl$Path", '-w', "`n%{http_code}")

  if ($Token) {
    $argsList += @('-H', "Authorization: Bearer $Token")
  }

  if ($IfMatch) {
    $argsList += @('-H', "If-Match: `"$IfMatch`"")
  }

  $tempFile = $null
  if ($null -ne $Body) {
    # Write without a BOM and let curl read the file: passing JSON with
    # embedded quotes directly to a native exe makes PowerShell strip them.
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

function Ensure-Tenant {
  param(
    [string] $Name,
    [string] $Slug,
    [string] $Email,
    [string] $Password
  )

  $register = Invoke-Api 'POST' '/api/auth/register' @{
    tenantName = $Name
    slug       = $Slug
    email      = $Email
    password   = $Password
    displayName = "$Name Admin"
  }

  if ($register.Status -eq 201 -and $register.Json.accessToken) {
    return $register.Json
  }

  if ($register.Status -ne 409) {
    throw "Could not register ${Slug}: HTTP $($register.Status) $($register.Text)"
  }

  $login = Invoke-Api 'POST' '/api/auth/login' @{ email = $Email; password = $Password }
  if ($login.Status -ne 200 -or -not $login.Json.accessToken) {
    throw "Could not log in to ${Slug}: HTTP $($login.Status) $($login.Text)"
  }

  return $login.Json
}

function Ensure-Project {
  param(
    [string] $Token,
    [string] $Name,
    [string] $Description
  )

  $search = [uri]::EscapeDataString($Name)
  $existing = Invoke-Api 'GET' "/api/projects?search=$search" -Token $Token

  if ($existing.Status -eq 200 -and $existing.Json.totalCount -gt 0) {
    return $existing.Json.items[0]
  }

  $created = Invoke-Api 'POST' '/api/projects' @{
    name        = $Name
    description = $Description
    status      = 'Active'
  } -Token $Token

  if ($created.Status -ne 201) {
    throw "Could not create project '$Name': HTTP $($created.Status) $($created.Text)"
  }

  return $created.Json
}

function Show-Tenant {
  param([object] $Auth, [string] $Label)

  $list = Invoke-Api 'GET' '/api/projects?pageSize=100' -Token $Auth.accessToken

  Write-Host ''
  Write-Host "[$Label] $($Auth.tenant.name) ($($Auth.tenant.slug))"
  Write-Host "  user       : $($Auth.user.email) (TenantAdmin=$($Auth.user.isTenantAdmin))"
  Write-Host "  projects   : $($list.Json.totalCount)"
  foreach ($project in $list.Json.items) {
    Write-Host "    - $($project.name)"
  }

  return $list.Json
}

Write-Host 'Seeding two independent tenants through the public API...'

$acme = Ensure-Tenant 'Acme Analytics' 'acme-analytics' 'acme@saastenant.local' 'Acme12345!'
$globex = Ensure-Tenant 'Globex Logistics' 'globex-logistics' 'globex@saastenant.local' 'Globex12345!'

$null = Ensure-Project $acme.accessToken 'Q4 Revenue Dashboard' 'Acme-only board reporting.'
$null = Ensure-Project $acme.accessToken 'Customer Churn Model' 'Acme-only retention analysis.'
$null = Ensure-Project $globex.accessToken 'Fleet Route Optimizer' 'Globex-only delivery planning.'
$null = Ensure-Project $globex.accessToken 'Warehouse Capacity Plan' 'Globex-only operations planning.'

$acmeProjects = Show-Tenant $acme 'TENANT A'
$globexProjects = Show-Tenant $globex 'TENANT B'

Write-Host ''
Write-Host 'Isolation proof (same database, same tables, different JWT tenant_id):'

$foreignId = $globexProjects.items[0].id
$foreignRead = Invoke-Api 'GET' "/api/projects/$foreignId" -Token $acme.accessToken
Write-Host "  Acme token reads Globex project id  -> $($foreignRead.Status) (expect 404)"

$foreignDelete = Invoke-Api 'DELETE' "/api/projects/$foreignId" -Token $acme.accessToken -IfMatch $globexProjects.items[0].rowVersion
Write-Host "  Acme token deletes Globex project id -> $($foreignDelete.Status) (expect 404)"

$anonymous = Invoke-Api 'GET' '/api/projects'
Write-Host "  Anonymous list                       -> $($anonymous.Status) (expect 401)"

Write-Host ''
Write-Host 'Demo accounts:'
Write-Host '  acme@saastenant.local   / Acme12345!'
Write-Host '  globex@saastenant.local / Globex12345!'
Write-Host "  Dashboard: http://localhost:5173"
Write-Host "  API docs : $BaseUrl/scalar"
