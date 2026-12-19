#!/usr/bin/env python3
import fcntl, json, os, re, subprocess, sys, time, urllib.request, urllib.parse

CODEX = os.environ.get('CODEX_QUOTA_CODEX_PATH', '/Applications/ChatGPT.app/Contents/Resources/codex-cli/CodexCLI.app/Contents/MacOS/codex')

def provider():
    path = os.path.join(os.environ.get('CODEX_HOME', os.path.expanduser('~/.codex')), 'config.toml')
    try:
        import tomllib
    except ImportError:
        tomllib = None
    if not os.path.exists(path): return {}, 'openai'
    if tomllib:
        with open(path, 'rb') as f: config = tomllib.load(f)
        name = config.get('model_provider', 'openai')
        return config.get('model_providers', {}).get(name, {}), name
    name = 'openai'; sections = {}; section = None
    with open(path, encoding='utf-8') as f:
        for line in f:
            match = re.match(r'^\s*\[model_providers\.(?:"([^"]+)"|\'([^\']+)\'|([^\]]+))\]', line)
            if match:
                section = next(x.strip() for x in match.groups() if x is not None); sections.setdefault(section, {}); continue
            if re.match(r'^\s*\[', line): section = ''; continue
            match = re.match(r'^\s*([\w-]+)\s*=\s*("(?:\\.|[^"\\])*"|\'[^\']*\')', line)
            if not match: continue
            key, raw = match.groups(); value = json.loads(raw) if raw[0] == '"' else raw[1:-1]
            if section is None and key == 'model_provider': name = value
            elif section: sections[section][key] = value
    return sections.get(name, {}), name

def request_json(url, secret=None, user_id=None):
    parts = urllib.parse.urlsplit(url)
    if parts.scheme not in ('http', 'https') or not parts.hostname or parts.username: raise ValueError('余额查询地址无效')
    headers = {'Accept':'application/json', 'User-Agent':'CodexQuotaMonitor/macOS'}
    if secret: headers['Authorization'] = 'Bearer ' + secret.strip()
    if user_id: headers['New-Api-User'] = user_id.strip()
    with urllib.request.urlopen(urllib.request.Request(url, headers=headers), timeout=10) as response:
        data = response.read(1048577)
        if len(data) > 1048576: raise ValueError('余额接口响应过大')
    result = json.loads(data)
    if not isinstance(result, dict): raise ValueError('余额接口返回格式无效')
    return result

def field(data, path):
    for part in path.split('.'):
        if not isinstance(data, dict): return None
        data = data.get(part)
    return data

def relay(config, name):
    base = os.environ.get('QUOTA_BASE_URL', '').strip() or config.get('base_url', '')
    mode = os.environ.get('QUOTA_MODE', 'auto')
    endpoint = os.environ.get('QUOTA_ENDPOINT', '').strip()
    secret = os.environ.get('QUOTA_SECRET', '').strip()
    inherited = config.get('experimental_bearer_token') or os.environ.get(config.get('env_key', ''), '')
    if not base and not (mode == 'custom' and endpoint): raise ValueError('请填写中转站 Base URL')
    root = base.rstrip('/')
    if root.lower().endswith('/v1'): root = root[:-3]
    errors = []
    for candidate in (['token','sub2api'] if mode == 'auto' else [mode]):
        try:
            url = {'token':root+'/api/usage/token/', 'sub2api':root+'/v1/usage', 'newapi':root+'/api/user/self', 'custom':endpoint or root+'/user/balance'}[candidate]
            a, b = urllib.parse.urlsplit(url), urllib.parse.urlsplit(config.get('base_url',''))
            same = (a.scheme, a.hostname, a.port) == (b.scheme, b.hostname, b.port)
            response = request_json(url, secret or (inherited if same else ''), os.environ.get('QUOTA_USER_ID') if candidate == 'newapi' else None)
            if response.get('success') is False or response.get('code') is False: raise ValueError(response.get('message') or '查询失败')
            unit = os.environ.get('QUOTA_UNIT', 'USD') or 'USD'
            if candidate == 'token':
                if response.get('code') is not True: raise ValueError(response.get('message') or '令牌余额查询失败')
                unlimited = field(response, 'data.unlimited_quota')
                value = field(response, 'data.user_quota.total_available' if unlimited else 'data.total_available')
                if value is None: raise ValueError('响应中缺少余额字段')
                try: status = request_json(root+'/api/status').get('data', {})
                except Exception: status = {}
                divisor = float(status.get('quota_per_unit') or 500000); kind = status.get('quota_display_type')
                rate = 1
                if kind == 'CNY': unit = 'CNY'; rate = float(status.get('usd_exchange_rate') or 1)
                elif kind == 'CUSTOM': unit = status.get('custom_currency_symbol') or unit; rate = float(status.get('custom_currency_exchange_rate') or 1)
                elif kind == 'USD': unit = 'USD'
                value = float(value) / divisor * rate
                label = 'New API 账户余额' if unlimited else 'New API 令牌余额'
            elif candidate == 'newapi':
                value = field(response, 'data.quota')
                if value is None: raise ValueError('响应中缺少 data.quota')
                value = float(value) / 500000; unit = 'USD'; label = 'New API 账户余额'
            elif candidate == 'custom':
                path = os.environ.get('QUOTA_JSON_PATH', 'balance') or 'balance'; value = field(response, path)
                if value is None: raise ValueError('余额字段不存在：'+path)
                value = float(value); label = '自定义接口'
            else:
                value = next((v for v in (field(response,p) for p in ('remaining','balance','data.remaining','data.balance','quota.remaining')) if v is not None), None)
                if value is None:
                    limit, used = field(response,'quota.limit'), field(response,'quota.used')
                    if limit is None or used is None: raise ValueError('响应中缺少余额字段')
                    value = float(limit)-float(used)
                unit = response.get('unit') or field(response,'quota.unit') or 'USD'; value = float(value); label = 'Sub2API'
            return {'balance':value, 'unit':unit, 'email':config.get('name') or name, 'plan':label}
        except Exception as e: errors.append(candidate+'：'+str(e))
    raise ValueError('\n'.join(errors))

def rpc(proc, ident, method, params):
    proc.stdin.write(json.dumps({'id': ident, 'method': method, 'params': params})+'\n'); proc.stdin.flush()
    while True:
        line = proc.stdout.readline()
        if not line: raise RuntimeError('Codex app-server 已退出')
        try: msg=json.loads(line)
        except ValueError: continue
        if msg.get('id') == ident:
            if msg.get('error'): raise RuntimeError(msg['error'].get('message','Codex 请求失败'))
            return msg.get('result', {})

def official():
    if not os.path.isfile(CODEX): raise RuntimeError('找不到 Codex CLI，请先安装并登录 Codex。')
    p=subprocess.Popen([CODEX,'app-server','--stdio'], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True)
    try:
        rpc(p, 1, 'initialize', {'clientInfo': {'name':'codex-quota-monitor-mac','title':'Codex Quota Monitor','version':'1.0.0'}, 'capabilities': None})
        p.stdin.write('{"method":"initialized"}\n'); p.stdin.flush()
        account=rpc(p, 2, 'account/read', {'refreshToken':False}).get('account') or {}
        limits=rpc(p, 3, 'account/rateLimits/read', {})
        bucket=(limits.get('rateLimitsByLimitId') or {}).get('codex') or limits.get('rateLimits') or {}
        windows=[bucket.get('primary'), bucket.get('secondary')]; windows=[x for x in windows if isinstance(x,dict) and 'usedPercent' in x]
        if not windows: raise RuntimeError('Codex 未返回可用额度')
        mode=os.environ.get('QUOTA_WINDOW','auto')
        if mode in ('fiveHour','weekly'): windows=[w for w in windows if w.get('windowDurationMins') == (300 if mode=='fiveHour' else 10080)]
        if not windows: raise RuntimeError('所选额度周期暂不可用')
        w=max(windows,key=lambda x:x.get('usedPercent',0)); remaining=max(0,min(100,100-int(w.get('usedPercent',0))))
        mins=w.get('windowDurationMins'); window='当前周期' if not mins else ('每周' if mins==10080 else f'{mins//60} 小时' if mins%60==0 else f'{mins} 分钟')
        reset=w.get('resetsAt'); reset_text=time.strftime('%Y-%m-%d %H:%M',time.localtime(reset)) if reset else '未知'
        return {'email':account.get('email','当前 Codex 账号'),'plan':account.get('planType','Codex'),'remaining':remaining,'window':window,'reset':reset_text}
    finally: p.terminate()

def main():
    config, name = provider(); base = config.get('base_url', '')
    third_party = name.lower() != 'openai' or bool(base and urllib.parse.urlsplit(base).hostname != 'api.openai.com')
    return relay(config, name) if (os.environ.get('QUOTA_FORCE_RELAY') == '1' or (os.environ.get('QUOTA_RELAY_ENABLED','1') == '1' and third_party)) else official()

def notification_paths():
    support = os.path.join(os.path.expanduser('~/Library/Application Support'), 'CodexQuotaMonitor')
    return support, os.path.join(support, 'feishu-settings.json'), os.path.join(support, 'codex-feishu-hook.py')

def device_name():
    configured = os.environ.get('CODEX_QUOTA_DEVICE_NAME', '').strip()
    if configured:
        return configured
    _, settings_path, _ = notification_paths()
    try:
        with open(settings_path, encoding='utf-8') as settings_file:
            return str(json.load(settings_file).get('device_name', '')).strip()
    except (OSError, ValueError, AttributeError):
        return ''

def read_webhook():
    executable = os.path.expanduser('~/Applications/CodexQuotaMonitor.app/Contents/MacOS/CodexQuotaMonitor')
    try:
        result = subprocess.run([executable, '--read-feishu'], capture_output=True, text=True, timeout=3)
        return result.stdout.strip() if result.returncode == 0 else ''
    except (OSError, subprocess.TimeoutExpired):
        return ''


def install_notify_hook():
    support, _, hook_path = notification_paths()
    os.makedirs(support, mode=0o700, exist_ok=True)
    source = os.path.realpath(__file__)
    if source != hook_path:
        with open(source, 'rb') as source_file, open(hook_path, 'wb') as hook_file:
            hook_file.write(source_file.read())
        os.chmod(hook_path, 0o700)
    codex_home = os.environ.get('CODEX_HOME') or os.path.expanduser('~/.codex')
    config_path = os.path.join(codex_home, 'config.toml')
    if not os.path.isfile(config_path):
        raise RuntimeError('找不到 Codex 配置文件 ~/.codex/config.toml')
    with open(config_path, encoding='utf-8') as config_file:
        content = config_file.read()
    backup = config_path + '.bak-' + time.strftime('%Y%m%d%H%M%S')
    with open(backup, 'w', encoding='utf-8') as backup_file:
        backup_file.write(content)
    existing_notify = None
    kept = []
    lines = content.replace('\r\n', '\n').replace('\r', '\n').split('\n')
    skipping = False; current_top_level = True; notify_lines = []
    for line in lines:
        if not skipping and line.lstrip().startswith('['):
            current_top_level = False
        if current_top_level and not skipping and re.match(r'^\s*notify\s*=', line, re.I):
            value = line.split('=', 1)[1].strip()
            notify_lines = [value]
            skipping = '[' in value and ']' not in value
            continue
        if skipping:
            notify_lines.append(line.strip())
            if ']' in line:
                skipping = False
            continue
        kept.append(line)
    if notify_lines:
        try:
            existing_notify = json.loads(' '.join(notify_lines))
            if not isinstance(existing_notify, list) or not all(isinstance(x, str) for x in existing_notify):
                existing_notify = None
        except (ValueError, TypeError):
            existing_notify = None
    chain_path = os.path.join(support, 'notify-chain.json')
    wrapper_command = ['/usr/bin/python3', hook_path, '--dispatch']
    chain = []
    if existing_notify == wrapper_command:
        try:
            with open(chain_path, encoding='utf-8') as chain_file:
                chain = json.load(chain_file)
        except (OSError, ValueError):
            chain = []
    elif existing_notify:
        chain = [existing_notify]
    with open(chain_path, 'w', encoding='utf-8') as chain_file:
        json.dump(chain, chain_file, ensure_ascii=False)
    os.chmod(chain_path, 0o600)
    command = json.dumps(wrapper_command, ensure_ascii=False)
    updated = 'notify = ' + command + '\n' + '\n'.join(kept).lstrip()
    temporary = config_path + '.codex-quota.tmp'
    with open(temporary, 'w', encoding='utf-8') as config_file:
        config_file.write(updated.rstrip() + '\n')
    os.replace(temporary, config_path)
    return backup

def send_feishu(event, webhook, timeout=10):
    if not webhook:
        raise RuntimeError('请先在通知设置中保存飞书机器人 Webhook')
    if not isinstance(event, dict):
        raise RuntimeError('Codex 通知事件格式无效')
    event_type = event.get('type')
    if event_type and event_type != 'agent-turn-complete':
        return False
    last = str(event.get('last-assistant-message') or 'Codex 本次任务已完成。')
    if len(last) > 6000:
        last = last[:6000] + '\n…内容已截断'
    device = device_name() or os.environ.get('HOSTNAME') or os.uname().nodename
    text = '【' + device + '】\n【' + last + '】'
    payload = json.dumps({'msg_type': 'text', 'content': {'text': text}}, ensure_ascii=False).encode('utf-8')
    request = urllib.request.Request(webhook.strip(), data=payload, headers={'Content-Type': 'application/json; charset=utf-8'}, method='POST')
    with urllib.request.urlopen(request, timeout=timeout) as response:
        body = response.read(1048577)
        if len(body) > 1048576:
            raise RuntimeError('飞书响应过大')
    result = json.loads(body) if body else {}
    if result.get('code') is not None and int(result['code']) != 0:
        raise RuntimeError('飞书返回错误：' + str(result.get('msg') or result['code']))
    return True

def notification_main(args):
    if args and args[0] == '--install-hook':
        print(install_notify_hook())
        return 0
    if args and args[0] == '--dispatch':
        args = args[1:]
        raw_event = args[-1] if args else ''
        support, _, _ = notification_paths()
        os.makedirs(support, mode=0o700, exist_ok=True)
        dispatch_lock = open(os.path.join(support, 'notify-dispatch.lock'), 'a')
        try:
            fcntl.flock(dispatch_lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError:
            dispatch_lock.close()
            return 0
        try:
            with open(os.path.join(support, 'notify-chain.json'), encoding='utf-8') as chain_file:
                chain = json.load(chain_file)
        except (OSError, ValueError):
            chain = []
        for command in chain:
            command = list(command)
            if '--previous-notify' in command:
                index = command.index('--previous-notify')
                del command[index:index + 2]
            if any('codex-feishu-hook.py' in part for part in command):
                continue
            try:
                subprocess.run(command + args, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=20, check=False)
            except Exception:
                pass
        if raw_event:
            os.environ['CODEX_QUOTA_TEST_EVENT'] = raw_event
        webhook = read_webhook()
        if raw_event:
            try: send_feishu(json.loads(raw_event), webhook)
            except Exception: pass
        return 0
    raw = os.environ.get('CODEX_QUOTA_TEST_EVENT')
    if not raw and args:
        raw = ' '.join(args)
    if not raw:
        raw = sys.stdin.read()
    if not raw.strip():
        return 0
    try:
        event = json.loads(raw)
        webhook = os.environ.get('CODEX_QUOTA_TEST_WEBHOOK', '') if os.environ.get('CODEX_QUOTA_TEST_MODE') == '1' else read_webhook()
        send_feishu(event, webhook)
        return 0
    except Exception as exc:
        if os.environ.get('CODEX_QUOTA_TEST_MODE') == '1':
            print(str(exc), file=sys.stderr)
            return 1
        return 0

if __name__=='__main__':
    if len(sys.argv) > 1 and sys.argv[1] in ('--install-hook', '--hook', '--dispatch'):
        sys.exit(notification_main(sys.argv[1:]))
    if os.environ.get('CODEX_QUOTA_TEST_EVENT') or (len(sys.argv) > 1 and sys.argv[1].startswith('{')):
        sys.exit(notification_main(sys.argv[1:]))
    try: print(json.dumps(main(),ensure_ascii=False))
    except Exception as e: print(json.dumps({'error':str(e)},ensure_ascii=False))
