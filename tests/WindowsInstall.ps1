$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'This installation smoke test is only intended for disposable Windows runners.'
}
$setup = Get-Item release\*-Setup.exe
$version = $setup.VersionInfo.ProductVersion
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\CodexQuotaMonitor'
if (Get-Process -Name CodexQuotaMonitor -ErrorAction SilentlyContinue) { throw 'Unexpected running instance' }
& .\previous\build.ps1
Copy-Item .\previous\installer\install.ps1, .\previous\installer\uninstall.ps1 .\previous
# Model an existing user with auto-start enabled. The legacy installer expects a Run entry.
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$entry = '"{0}\Programs\CodexQuotaMonitor\CodexQuotaMonitor.exe" --startup' -f $env:LOCALAPPDATA
New-ItemProperty -Path $runKey -Name CodexQuotaMonitor -PropertyType String -Value $entry -Force | Out-Null
& .\previous\install.ps1
if ((Get-ItemProperty $key).DisplayVersion -ne '0.3.14') { throw 'Previous version not installed' }
$previous = Get-Process -Name CodexQuotaMonitor
if (-not $previous.WaitForInputIdle(15000)) { throw 'Previous version failed to start' }
$previous.Kill()
$previous.WaitForExit()
$settingsDir = Join-Path $env:APPDATA 'CodexQuotaMonitor'
New-Item -ItemType Directory -Force -Path $settingsDir | Out-Null
$settings = Join-Path $settingsDir 'settings.json'
Set-Content -LiteralPath $settings -Value '{"quotaDisplayMode":"weekly","refreshIntervalSeconds":120}' -Encoding utf8
$hook = Join-Path $settingsDir 'codex-feishu-hook.ps1'
Set-Content -LiteralPath $hook -Value '# Old hook' -Encoding utf8
$config = Join-Path $settingsDir 'config.json'
Set-Content -LiteralPath $config -Value '{"webhook":"placeholder"}' -Encoding utf8
$configHash = (Get-FileHash $config).Hash
$settingsHash = (Get-FileHash $settings).Hash
$process = Start-Process -FilePath $setup.FullName -ArgumentList '/S' -Wait -PassThru
if ($process.ExitCode -ne 0) { throw "Installer returned $($process.ExitCode)" }
$dir = Join-Path $env:LOCALAPPDATA 'Programs\CodexQuotaMonitor'
$exe = Get-Item (Join-Path $dir 'CodexQuotaMonitor.exe')
if ((Get-FileHash (Join-Path $dir 'FeishuBridge.exe')).Hash -ne (Get-FileHash .\FeishuBridge.exe).Hash) { throw 'Bridge not installed' }
$systemVersion = (Get-ItemProperty $key).DisplayVersion
if ($exe.VersionInfo.ProductVersion -ne $version -or $version -ne $systemVersion) { throw 'Version mismatch' }
if ((Get-FileHash $exe.FullName).Hash -ne (Get-FileHash .\CodexQuotaMonitor.exe).Hash) { throw 'Installed executable mismatch' }
if ((Get-FileHash $hook).Hash -ne (Get-FileHash .\codex-feishu-hook.ps1).Hash) { throw 'Notification hook not updated' }
if ((Get-FileHash $config).Hash -ne $configHash) { throw 'Notification configuration changed' }
$running = Get-Process -Name CodexQuotaMonitor -ErrorAction SilentlyContinue
if ($running) { throw 'Unexpected running instance before launch' }
$app = Start-Process -FilePath $exe.FullName -PassThru
try {
    if (-not $app.WaitForInputIdle(15000)) { throw 'Application did not initialize' }
    Start-Sleep -Seconds 2
    $app.Refresh()
    if ($app.HasExited -or !$app.MainWindowHandle.ToInt64()) { throw 'Main window did not start' }
    if ((Get-FileHash $settings).Hash -ne $settingsHash) { throw 'Upgrade modified old settings' }
    if ((Get-ItemProperty $runKey).CodexQuotaMonitor -ne $entry) { throw 'Startup command changed' }
    Write-Output "Upgrade from 0.3.14 preserved settings and auto-start."
    Write-Output "Setup=$version, installed=$($exe.VersionInfo.ProductVersion), registry=$systemVersion, main window started."
} finally {
    if (-not $app.HasExited) { Stop-Process -Id $app.Id -Force }
}
