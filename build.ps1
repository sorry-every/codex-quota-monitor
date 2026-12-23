$ErrorActionPreference = "Stop"

$projectRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$compiler = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR "Microsoft.NET\Framework\v4.0.30319\csc.exe"
}
if (-not (Test-Path -LiteralPath $compiler)) {
    throw "Windows C# compiler was not found."
}

$source = Join-Path $projectRoot "Program.cs"
$manifest = Join-Path $projectRoot "app.manifest"
$output = Join-Path $projectRoot "CodexQuotaMonitor.exe"
$hook = Join-Path $projectRoot "codex-feishu-hook.ps1"

if (Test-Path -LiteralPath $hook) {
    $hookText = [System.IO.File]::ReadAllText($hook, [System.Text.Encoding]::UTF8)
    $utf8Bom = New-Object System.Text.UTF8Encoding($true)
    [System.IO.File]::WriteAllText($hook, $hookText, $utf8Bom)
}

& $compiler `
    /nologo `
    /target:winexe `
    /platform:anycpu `
    /optimize+ `
    /codepage:65001 `
    /win32manifest:$manifest `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.Drawing.dll `
    /reference:System.Windows.Forms.dll `
    /reference:System.Web.Extensions.dll `
    /reference:System.Security.dll `
    /out:$output `
    $source (Join-Path $projectRoot "CCSwitch.cs") (Join-Path $projectRoot "FeishuChat.cs")

if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE."
}

Push-Location (Join-Path $projectRoot 'bridge')
try {
    $env:CGO_ENABLED = '0'
    & go build -mod=readonly -trimpath -ldflags '-s -w' -o (Join-Path $projectRoot 'FeishuBridge.exe') .
    if ($LASTEXITCODE -ne 0) { throw 'Bridge build failed.' }
} finally { Pop-Location }
Write-Output $output
