$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path ${env:ProgramFiles(x86)} 'NSIS\makensis.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = (Get-Command makensis.exe -ErrorAction Stop).Source
}
Push-Location $projectRoot
try {
    & .\build.ps1
    $version = (Get-Item -LiteralPath .\CodexQuotaMonitor.exe).VersionInfo.ProductVersion
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid application version.' }
    New-Item -ItemType Directory -Path release -Force | Out-Null
    & $compiler /V2 /INPUTCHARSET UTF8 "/DAPPVERSION=$version" 'installer\setup.nsi'
    if ($LASTEXITCODE -ne 0) { throw 'NSIS failed to generate the installer.' }
    $setup = Get-Item -LiteralPath "release\CodexQuotaMonitor-$version-Setup.exe"
    if ($setup.VersionInfo.ProductVersion -ne $version) { throw 'Installer version mismatch.' }
    Write-Output $setup.FullName
} finally { Pop-Location }
