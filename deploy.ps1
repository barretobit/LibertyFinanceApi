# Publishes the API to MonsterASP.NET with Web Deploy (profile: MonsterASP).
#
# Double-click deploy.bat, or run:
#   powershell -ExecutionPolicy Bypass -File C:\Code\LibertyFinanceApi\deploy.ps1
#
# The first run asks for the Web Deploy password. After a successful publish it is saved in
# web-deploy-password.secure (git-ignored), encrypted with Windows DPAPI: only this Windows
# user on this PC can read it back. Later runs ask nothing.
# Password changed? Run "deploy.bat -NewPassword" to type it again.

param([switch]$NewPassword)

$ErrorActionPreference = 'Stop'

$projectPath = Join-Path $PSScriptRoot 'LibertyFinanceApi\LibertyFinanceApi.csproj'
$productionSettingsPath = Join-Path $PSScriptRoot 'LibertyFinanceApi\appsettings.Production.json'
$savedPasswordPath = Join-Path $PSScriptRoot 'web-deploy-password.secure'

# The server reads the database connection string from this git-ignored file.
if (-not (Test-Path $productionSettingsPath)) {
    throw 'LibertyFinanceApi\appsettings.Production.json is missing. Create it with: { "ConnectionStrings": { "LibertyFinance": "<connection string>" } }'
}
if (Select-String -Path $productionSettingsPath -Pattern 'PASTE_PASSWORD_HERE' -SimpleMatch -Quiet) {
    throw 'Put the database password in LibertyFinanceApi\appsettings.Production.json first.'
}

$securePassword = $null
if (-not $NewPassword -and (Test-Path $savedPasswordPath)) {
    try {
        $securePassword = (Get-Content -Path $savedPasswordPath -Raw).Trim() | ConvertTo-SecureString
        Write-Host 'Using the saved Web Deploy password.'
    }
    catch {
        # Saved by another Windows user or on another PC: DPAPI cannot read it here.
        Write-Host 'The saved Web Deploy password cannot be read here. Type it again.'
    }
}
$usingSavedPassword = $null -ne $securePassword
if (-not $usingSavedPassword) {
    $securePassword = Read-Host 'Web Deploy password' -AsSecureString
}

# MSBuild reads environment variables as properties: $(Password) is the Web Deploy password.
# Passing it this way keeps it off the command line and needs no escaping.
$env:Password = [System.Net.NetworkCredential]::new('', $securePassword).Password
try {
    dotnet publish $projectPath -c Release -p:PublishProfile=MonsterASP
    $publishFailed = $LASTEXITCODE -ne 0
}
finally {
    Remove-Item Env:Password -ErrorAction SilentlyContinue
}

if ($publishFailed) {
    if ($usingSavedPassword) {
        Write-Host 'If the Web Deploy password changed, run: deploy.bat -NewPassword'
    }
    throw 'Publish failed.'
}

# Saved only after a successful publish, so a mistyped password is never kept.
if (-not $usingSavedPassword) {
    $securePassword | ConvertFrom-SecureString | Set-Content -Path $savedPasswordPath -Encoding Ascii
    Write-Host 'Web Deploy password saved, encrypted for this Windows user.'
}

Write-Host 'Published. Check: https://libertyfinance.runasp.net/'
