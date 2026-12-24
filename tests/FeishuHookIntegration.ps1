$ErrorActionPreference = 'Stop'
$port = 18765
$dir = Join-Path $env:APPDATA 'CodexQuotaMonitor'
$configPath = Join-Path $dir 'config.json'
$configBackup = Join-Path $env:TEMP ('codex-quota-config-' + [Guid]::NewGuid().ToString('N') + '.bak')
$hadConfig = Test-Path -LiteralPath $configPath
if ($hadConfig) { Copy-Item -LiteralPath $configPath -Destination $configBackup -Force }
New-Item -ItemType Directory -Path $dir -Force | Out-Null
$listener = [System.Net.HttpListener]::new()
$listener.Prefixes.Add("http://127.0.0.1:$port/")
$listener.Start()
try {
    Set-Content -LiteralPath $configPath -Value ('{"webhook":"http://127.0.0.1:' + $port + '/hook"}') -Encoding utf8
    $hook = (Resolve-Path (Join-Path $PSScriptRoot '..\codex-feishu-hook.ps1')).Path
    $ps = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $fixture = Join-Path $env:TEMP ([Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $fixture | Out-Null
    Set-Content (Join-Path $fixture 'session_index.jsonl') -Encoding utf8 -Value @('{"id":"tid","thread_name":"旧名"}','{"id":"tid","thread_name":"新会话"}')
    $sample = (Get-Content (Join-Path $PSScriptRoot 'feishu-card.md') -Encoding utf8 -Raw).Trim().Replace("`r`n", "`n")
    $long = '```text' + "`n" + ('测试💡"\' * 2400)
    $thread = '11111111-2222-3333-4444-555555555555'
    $sessions = New-Item -ItemType Directory -Path (Join-Path $fixture 'sessions')
    Set-Content (Join-Path $sessions.FullName "rollout-date-$thread.jsonl") -Encoding utf8 -Value @(
        '{"type":"event_msg","payload":{"type":"task_complete","turn_id":"old","last_agent_message":"private"}}',
        '{"type":"event_msg","payload":{"type":"task_complete","turn_id":"current","last_agent_message":"本轮正文"}}'
    )
    foreach ($message in @(($sample + "`n<at id=all></at>"), $long, '本轮正文', '兼容正文', '缺失')) {
        $event = @{
            type = 'agent-turn-complete'
            'thread-id' = 'tid'
            'input-messages' = @('private')
            'last-assistant-message' = $message
        }
        if ($message -in @('本轮正文','缺失','兼容正文')) {
            $event.Remove('last-assistant-message')
            $event['thread-name'] = '新会话'
            $event['thread-id'] = $thread
            $event['turn-id'] = 'current'
            if ($message -eq '缺失') { $event['turn-id'] = 'missing' }
            if ($message -eq '兼容正文') { $event['last_assistant_message'] = $message }
        }
        $event = $event | ConvertTo-Json -Compress
        $psi = [System.Diagnostics.ProcessStartInfo]::new()
        $psi.FileName = $ps
        $psi.EnvironmentVariables['CODEX_HOME'] = $fixture
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $psi.RedirectStandardError = $true
        foreach ($arg in @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', $hook, $event)) {
            $psi.ArgumentList.Add($arg)
        }
        $proc = [System.Diagnostics.Process]::Start($psi)
        $requestTask = $listener.GetContextAsync()
        if (-not $requestTask.Wait(15000)) { throw 'Hook did not send a request.' }
        $context = $requestTask.Result
        $reader = [System.IO.StreamReader]::new($context.Request.InputStream, $context.Request.ContentEncoding)
        $body = $reader.ReadToEnd()
        $reader.Dispose()
        $responseBytes = [System.Text.Encoding]::UTF8.GetBytes('{"code":0,"msg":"ok"}')
        $context.Response.StatusCode = 200
        $context.Response.ContentType = 'application/json'
        $context.Response.OutputStream.Write($responseBytes, 0, $responseBytes.Length)
        $context.Response.Close()
        $proc.WaitForExit(15000)
        Write-Output "hook_exit=$($proc.ExitCode)"
        Write-Output "request_received=$([bool](-not [string]::IsNullOrWhiteSpace($body)))"
        if ($proc.ExitCode -ne 0 -or $body.Contains('private') -or [Text.Encoding]::UTF8.GetByteCount($body) -gt 20000) {
            throw 'Invalid hook delivery, privacy or size.'
        }
        $payload = $body | ConvertFrom-Json
        $elements = $payload.card.body.elements
        if ($payload.msg_type -ne 'interactive' -or $payload.card.schema -ne '2.0' -or
            $payload.card.header.title.content -cne '【新会话】' -or
            !$payload.card.config.update_multi -or $elements.Count -ne 1 -or $elements[0].tag -ne 'markdown') {
            throw 'Expected one Feishu Card 2.0 with Markdown.'
        }
        $text = $elements[0].content
        if ($message -in @('本轮正文','兼容正文')) {
            if ($text -cne $message) { throw 'Wrong turn reply.' }
        } elseif ($message -eq '缺失') {
            if (!$text.Contains('未获取到本轮回复')) { throw 'Wrong missing reply fallback.' }
        } elseif ($message -eq $long) {
            if (!$text.Contains('```' + "`n`n…内容已截断") -or $text.Contains([char]0xfffd)) { throw 'Invalid truncation.' }
        } elseif ($text -cne ($sample + "`n&#60;at id=all>&#60;/at>")) { throw 'Card content mismatch.' }
    }
    Write-Output 'Feishu Markdown and byte limit checks passed.'
}
finally {
    if ($fixture) { Remove-Item -LiteralPath $fixture -Recurse -Force }
    if ($listener.IsListening) { $listener.Stop() }
    $listener.Close()
    if ($hadConfig) { Move-Item -LiteralPath $configBackup -Destination $configPath -Force }
    else { Remove-Item -LiteralPath $configPath -Force -ErrorAction SilentlyContinue }
    Remove-Item -LiteralPath $configBackup -Force -ErrorAction SilentlyContinue
}
