<#
.SYNOPSIS
  Restores, builds and tests MoneyGrowth, then prints the configuration steps to do by hand.

.DESCRIPTION
  This script never reads or writes user-secrets, connection strings or migrations, and never starts the API.

.PARAMETER SkipTests
  Skip the test step.

.EXAMPLE
  .\setup.ps1
  .\setup.ps1 -SkipTests
#>
[CmdletBinding()]
param(
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
Set-Location -Path $PSScriptRoot

$Solution = 'MoneyGrowth.slnx'

function Write-Step {
    param([string]$Message)
    Write-Host ''
    Write-Host "== $Message" -ForegroundColor Cyan
}

function Invoke-Dotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet $($args -join ' ') failed with exit code $LASTEXITCODE."
    }
}

Write-Step 'Checking the .NET SDK (global.json requires 10.0.100 or later)'
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'The .NET SDK was not found. Install the .NET 10 SDK from https://dotnet.microsoft.com/download'
}
Invoke-Dotnet --version

Write-Step 'Restoring local tools and NuGet packages'
Invoke-Dotnet tool restore
Invoke-Dotnet restore $Solution

Write-Step 'Building'
Invoke-Dotnet build $Solution --no-restore

if ($SkipTests) {
    Write-Step 'Skipping tests (-SkipTests)'
}
else {
    Write-Step 'Running tests'
    Invoke-Dotnet test $Solution --no-build
}

Write-Step 'Configuration: run these yourself'
Write-Host @'

This script did not read or change your configuration. See which keys you already
have (this prints their values), and set only the missing ones, because
"user-secrets set" replaces an existing value:

  dotnet user-secrets list --project src/MoneyGrowth.Api

1. JWT signing key (random, 64 bytes):

  $bytes = New-Object byte[] 64
  [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
  dotnet user-secrets set "Jwt:Key" ([Convert]::ToBase64String($bytes)) --project src/MoneyGrowth.Api

2. First administrator:

  dotnet user-secrets set "Seed:AdminEmail" "<admin-email>" --project src/MoneyGrowth.Api
  dotnet user-secrets set "Seed:AdminPassword" "<admin-password>" --project src/MoneyGrowth.Api

3. SQL Server connection string. Example for a local SQLEXPRESS instance; use your own server:

  dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost\SQLEXPRESS;Database=MoneyGrowth;Trusted_Connection=True;TrustServerCertificate=True" --project src/MoneyGrowth.Api

4. Apply the migrations, then start the API:

  dotnet run --project src/MoneyGrowth.Api --launch-profile http -- --migrate
  dotnet run --project src/MoneyGrowth.Api --launch-profile http

Swagger: http://localhost:5080/swagger. More details: README.md.
'@
