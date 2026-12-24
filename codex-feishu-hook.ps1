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

if ($env:CODEX_QUOTA_DISPATCHING -eq '1') { exit 0 }

function Get-SessionTitle {
    param($EventData)
    $name = [string]$EventData.'thread-name'
    if (!$name) { $name = [string]$EventData.thread_name }
    $id = [string]$EventData.'thread-id'
    if (!$id) { $id = [string]$EventData.thread_id }
    if (!$name -and $id) {
        $root = $env:CODEX_HOME
        if (!$root) { $root = Join-Path $env:USERPROFILE '.codex' }
        try {
            foreach ($line in [IO.File]::ReadLines((Join-Path $root 'session_index.jsonl'))) {
                if (!$line.Contains($id)) { continue }
                try { $row = $line | ConvertFrom-Json } catch { continue }
                if ($row.id -ceq $id) { $name = [string]$row.thread_name }
            }
        } catch {}
    }
    $name = ($name -replace '\s+', ' ').Trim()
    if (!$name) { return '【Codex】' }
    $chars = [Globalization.StringInfo]::new($name)
    if ($chars.LengthInTextElements -gt 80) { $name = $chars.SubstringByTextElements(0,79) + '…' }
    return "【$name】"
}

function Get-TurnReply {
    param($Data)
    foreach ($field in @('last-assistant-message','last_assistant_message')) {
        $value = $Data.$field
        if ($value -is [string] -and ![string]::IsNullOrWhiteSpace($value)) { return $value }
    }
    $thread = $Data.'thread-id'
    if (!$thread) { $thread = $Data.thread_id }
    $turn = $Data.'turn-id'
    if (!$turn) { $turn = $Data.turn_id }
    if ($thread -notmatch '^[0-9a-f-]{36}$' -or !$turn) { return }
    $root = $env:CODEX_HOME
    if (!$root) { $root = Join-Path $env:USERPROFILE '.codex' }
    try {
        $files = @(Get-ChildItem -LiteralPath (Join-Path $root 'sessions') -Recurse -File -Filter "rollout-*-$thread.jsonl")
        if ($files.Count -ne 1) { return }
        foreach ($delay in @(0,300,700)) {
            if ($delay) { Start-Sleep -Milliseconds $delay }
            $lines = Get-Content -LiteralPath $files[0].FullName -Tail 48 -Encoding UTF8
            foreach ($line in $lines) {
                if (!$line.Contains('task_complete') -or !$line.Contains([string]$turn)) { continue }
                try { $record = $line | ConvertFrom-Json } catch { continue }
                $item = $record.payload
                if ($record.type -ceq 'event_msg' -and $item.type -ceq 'task_complete' -and
                    $item.turn_id -ceq $turn -and $item.last_agent_message -is [string] -and
                    ![string]::IsNullOrWhiteSpace($item.last_agent_message)) {
                    Write-HookLog 'Using matching turn completion.'
                    return $item.last_agent_message
                }
            }
        }
    } catch { Write-HookLog 'Could not read matching turn completion.' }
}

function ConvertTo-CardJson {
    param([string]$Text)
    $header = @{ template = 'blue'; title = @{ tag = 'plain_text'; content = $script:cardTitle } }
    if ($script:keyword) { $header.subtitle = @{ tag = 'plain_text'; content = '【Codex】' } }
    @{
        msg_type = 'interactive'
        card = @{
            schema = '2.0'
            config = @{ update_multi = $true }
            header = $header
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

    $lastMessage = Get-TurnReply $event
    if ([string]::IsNullOrWhiteSpace($lastMessage)) {
        Write-HookLog 'Missing final reply.'
        $lastMessage = "Codex 本次任务已结束，未获取到本轮回复，请在桌面端查看。"
    }

    $script:cardTitle = Get-SessionTitle $event
    foreach ($script:keyword in @($false, $true)) {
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
        if ([string]$code -ne '19024' -or $script:cardTitle -eq '【Codex】') { break }
    }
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
