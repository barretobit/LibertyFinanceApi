# Sets up the production database for the API:
#   1. Asks for the database password (typed, never shown) and saves it into the
#      git-ignored LibertyFinanceApi\appsettings.Production.json.
#   2. Writes a full backup into backups\ (backup-database.ps1); without it nothing else runs.
#   3. Runs every sql\*.sql script, in number order, on that database.
#   4. Lists the database's tables, as a check.
# Asks for the password when the file still has the placeholder, or when run with -NewPassword.
#
#   setup-database.bat [-NewPassword]   (or: powershell -ExecutionPolicy Bypass -File .\setup-database.ps1)

param([switch]$NewPassword)

$ErrorActionPreference = 'Stop'

$settingsPath = Join-Path $PSScriptRoot 'LibertyFinanceApi\appsettings.Production.json'
$scriptsFolder = Join-Path $PSScriptRoot 'sql'
$placeholder = 'PASTE_PASSWORD_HERE'

if (-not (Test-Path $settingsPath)) { throw 'LibertyFinanceApi\appsettings.Production.json is missing. Create it with: { "ConnectionStrings": { "LibertyFinance": "<connection string>" } }' }

$settings = Get-Content $settingsPath -Raw | ConvertFrom-Json
# DbConnectionStringBuilder quotes values that hold ; = or quotes, so any password is safe.
$connection = New-Object System.Data.Common.DbConnectionStringBuilder
$connection.set_ConnectionString($settings.ConnectionStrings.LibertyFinance)

if ($NewPassword -or $connection['Password'] -eq $placeholder) {
    $securePassword = Read-Host ('Database password for ' + $connection['User Id']) -AsSecureString
    $password = [System.Net.NetworkCredential]::new('', $securePassword).Password
    if ($password.Length -eq 0) { throw 'No password typed. Nothing changed.' }
    $connection['Password'] = $password
    $settings.ConnectionStrings.LibertyFinance = $connection.ConnectionString
    $settings | ConvertTo-Json -Depth 10 | Set-Content $settingsPath -Encoding UTF8
    Write-Host 'Password saved in LibertyFinanceApi\appsettings.Production.json (git ignores this file).'
}

& (Join-Path $PSScriptRoot 'backup-database.ps1')

# sqlcmd reads the password from SQLCMDPASSWORD, which keeps it off the command line.
$env:SQLCMDPASSWORD = $connection['Password']
try {
    $sqlcmdArguments = @('-S', $connection['Server'], '-d', $connection['Database'], '-U', $connection['User Id'], '-N', '-C', '-W', '-b')

    foreach ($script in Get-ChildItem $scriptsFolder -Filter '*.sql' | Sort-Object Name) {
        Write-Host ('Running sql\' + $script.Name)
        & sqlcmd @sqlcmdArguments -i $script.FullName
        if ($LASTEXITCODE -ne 0) { throw ('sql\' + $script.Name + ' failed.') }
    }

    Write-Host 'Tables in the database:'
    & sqlcmd @sqlcmdArguments -h -1 -Q 'SET NOCOUNT ON; SELECT name FROM sys.tables ORDER BY name'
    if ($LASTEXITCODE -ne 0) { throw 'Could not list the tables.' }
}
finally {
    Remove-Item Env:SQLCMDPASSWORD -ErrorAction SilentlyContinue
}

Write-Host 'Database ready.'
