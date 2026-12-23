# Codex Feishu notification hook for CodexQuotaMonitor.
# Codex calls this script with the JSON event as its final command-line argument.

$ErrorActionPreference = "Stop"

$configDir = Join-Path $env:APPDATA "CodexQuotaMonitor"
$configPath = Join-Path $configDir "config.json"
$logPath = Join-Path $configDir "feishu-notifier.log"

function Write-HookLog {
    param([string]$Message)
    try {
        if (-not (Test-Path -LiteralPath $configDir)) {
            New-Item -ItemType Directory -Path $configDir -Force | Out-Null
        }
        Add-Content -LiteralPath $logPath `
            -Value "$(Get-Date -Format o) $Message" `
            -Encoding UTF8
    } catch {
    }
}

function ConvertTo-CardJson {
    param([string]$Text)
    @{
        msg_type = 'interactive'
        card = @{
            schema = '2.0'
            config = @{ update_multi = $true }
            header = @{ template = 'blue'; title = @{ tag = 'plain_text'; content = '【Codex】' } }
            body = @{ elements = @(@{ tag = 'markdown'; content = $Text }) }
        }
    } | ConvertTo-Json -Depth 10 -Compress
}

function New-CardPayload {
    param([string]$Text)
    # Disable mentions, including @all, in generated replies.
    $Text = ($Text -replace '<(?=/?at\b)', '&#60;').Replace("`r`n", "`n")
    $utf8 = [System.Text.Encoding]::UTF8
    $limit = 20000
    $hi = [Math]::Min($Text.Length, $limit)
    $payload = ConvertTo-CardJson $Text.Substring(0, $hi)
    if ($utf8.GetByteCount($payload) -le $limit) { return $payload }

    # Count JSON escapes and card structure, leaving room for the truncation notice.
    $lo = 0
    while ($lo + 1 -lt $hi) {
        $mid = ($lo + $hi) -shr 1
        $candidate = ConvertTo-CardJson $Text.Substring(0, $mid)
        if ($utf8.GetByteCount($candidate) -le $limit - 100) { $lo = $mid }
        else { $hi = $mid }
    }
    if ($lo -gt 0 -and [char]::IsHighSurrogate($Text[$lo - 1])) { $lo-- }
    $prefix = $Text.Substring(0, $lo)
    if ([regex]::Matches($prefix, '(?m)^ {0,3}```').Count % 2) {
        $prefix += "`n" + '```'
    }
    ConvertTo-CardJson ($prefix + "`n`n…内容已截断，请在 Codex 查看完整回复。")
}

$rawEvent = ""
if (-not [string]::IsNullOrWhiteSpace($env:CODEX_QUOTA_TEST_EVENT)) {
    $rawEvent = $env:CODEX_QUOTA_TEST_EVENT
} elseif ($args.Count -gt 0) {
    # On Windows, a long JSON argument can arrive split across argv entries.
    # Joining preserves the payload while still supporting the normal one-argument case.
    $rawEvent = [string]::Join(" ", [string[]]$args)
} else {
    # Stdin support makes the hook usable with wrappers and older integrations too.
    try { $rawEvent = [Console]::In.ReadToEnd() } catch { $rawEvent = "" }
}

if ([string]::IsNullOrWhiteSpace($rawEvent)) {
    Write-HookLog "Codex called hook without an event payload."
    exit 0
}

try {
    $event = $rawEvent | ConvertFrom-Json
    Write-HookLog "Received Codex event: $([string]$event.type)."
} catch {
    Write-HookLog "Invalid Codex event JSON. PayloadLength=$($rawEvent.Length)"
    exit 0
}

$eventType = [string]$event.type
if ($eventType -ne "agent-turn-complete") {
    Write-HookLog "Ignored Codex event: $eventType."
    exit 0
}

try {
    $config = Get-Content -LiteralPath $configPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $webhook = [string]$config.webhook
    if ([string]::IsNullOrWhiteSpace($webhook)) {
        throw "Webhook is empty."
    }

    $lastMessage = [string]$event.'last-assistant-message'
    if ([string]::IsNullOrWhiteSpace($lastMessage)) {
        $lastMessage = "Codex 本次任务已结束。"
    }

    $payload = New-CardPayload $lastMessage
    $body = [System.Text.Encoding]::UTF8.GetBytes($payload)
    $response = Invoke-RestMethod `
        -Uri $webhook `
        -Method POST `
        -ContentType "application/json; charset=utf-8" `
        -Body $body `
        -TimeoutSec 10

    $code = $response.code
    if ($null -eq $code) { $code = $response.StatusCode }
    if ([string]$code -ne '0') {
        if ([string]$code -match '^\d{1,10}$') { Write-HookLog "Feishu error code $code." }
        throw 'Feishu did not confirm delivery.'
    }

    Write-HookLog "Feishu notification sent."
} catch {
    Write-HookLog "Notification failed: $($_.Exception.GetType().Name)"
    if ($env:CODEX_QUOTA_TEST_MODE -eq "1") {
        exit 1
    }
}

exit 0
