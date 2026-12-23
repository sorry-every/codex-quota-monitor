$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'This installation smoke test is only intended for disposable Windows runners.'
}
$setup = Get-Item release\*-Setup.exe
$version = $setup.VersionInfo.ProductVersion
$process = Start-Process -FilePath $setup.FullName -ArgumentList '/S' -Wait -PassThru
if ($process.ExitCode -ne 0) { throw "Installer returned $($process.ExitCode)" }
$dir = Join-Path $env:LOCALAPPDATA 'Programs\CodexQuotaMonitor'
$exe = Get-Item (Join-Path $dir 'CodexQuotaMonitor.exe')
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\CodexQuotaMonitor'
$systemVersion = (Get-ItemProperty $key).DisplayVersion
if ($exe.VersionInfo.ProductVersion -ne $version -or $version -ne $systemVersion) { throw 'Version mismatch' }
if ((Get-FileHash $exe.FullName).Hash -ne (Get-FileHash .\CodexQuotaMonitor.exe).Hash) { throw 'Installed executable mismatch' }
$running = Get-Process -Name CodexQuotaMonitor -ErrorAction SilentlyContinue
if ($running) { throw 'Unexpected running instance before launch' }
$app = Start-Process -FilePath $exe.FullName -PassThru
try {
    if (-not $app.WaitForInputIdle(15000)) { throw 'Application did not initialize' }
    Start-Sleep -Seconds 2
    $app.Refresh()
    if ($app.HasExited -or !$app.MainWindowHandle.ToInt64()) { throw 'Main window did not start' }
    Write-Output "Setup=$version, installed=$($exe.VersionInfo.ProductVersion), registry=$systemVersion, main window started."
} finally {
    if (-not $app.HasExited) { Stop-Process -Id $app.Id -Force }
}
