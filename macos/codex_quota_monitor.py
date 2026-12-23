#!/usr/bin/env python3
import hashlib, tempfile, urllib.error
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

def quota_windows(bucket):
    """Keep each percentage with its own reset, most constrained window first."""
    windows = []
    for key in ('primary', 'secondary'):
        raw = bucket.get(key)
        if not isinstance(raw, dict) or raw.get('usedPercent') is None:
            continue
        minutes = raw.get('windowDurationMins')
        if minutes == 10080:
            label = '每周'
        elif minutes and minutes % 60 == 0:
            label = f'{minutes // 60} 小时'
        else:
            label = f'{minutes} 分钟' if minutes else '当前周期'
        reset = raw.get('resetsAt')
        windows.append({
            'minutes': minutes or 0,
            'window': label,
            'remaining': max(0, min(100, 100 - int(raw['usedPercent']))),
            'reset': time.strftime('%Y-%m-%d %H:%M', time.localtime(reset)) if reset else '未知',
        })
    if not windows:
        raise RuntimeError('Codex 未返回可用额度')
    return sorted(windows, key=lambda w: w['remaining'])


def official():
    if not os.path.isfile(CODEX): raise RuntimeError('找不到 Codex CLI，请先安装并登录 Codex。')
    p=subprocess.Popen([CODEX,'app-server','--stdio'], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True)
    try:
        rpc(p, 1, 'initialize', {'clientInfo': {'name':'codex-quota-monitor-mac','title':'Codex Quota Monitor','version':'1.0.0'}, 'capabilities': None})
        p.stdin.write('{"method":"initialized"}\n'); p.stdin.flush()
        account=rpc(p, 2, 'account/read', {'refreshToken':False}).get('account') or {}
        limits=rpc(p, 3, 'account/rateLimits/read', {})
        bucket=(limits.get('rateLimitsByLimitId') or {}).get('codex') or limits.get('rateLimits') or {}
        windows = quota_windows(bucket)
        # Keep the single-window fields for callers using QUOTA_WINDOW.
        minutes = {'fiveHour': 300, 'weekly': 10080}.get(os.environ.get('QUOTA_WINDOW'))
        selected = next((w for w in windows if not minutes or w['minutes'] == minutes), None)
        if not selected:
            raise RuntimeError('所选额度周期暂不可用')
        return {'email': account.get('email') or '当前 Codex 账号', 'plan': account.get('planType') or 'Codex',
                'windows': windows, **selected}
    finally: p.terminate()

def use_relay(config, name):
    if os.environ.get('QUOTA_FORCE_RELAY') == '1':
        return True
    if os.environ.get('QUOTA_RELAY_ENABLED', '1') != '1':
        return False

    # A named provider can use the default ChatGPT endpoint. Its name alone
    # does not mean it has a balance API.
    base = (config.get('base_url') or '').strip()
    if base:
        return urllib.parse.urlsplit(base).hostname not in ('api.openai.com', 'chatgpt.com')
    if name.lower() == 'openai':
        return False
    manual_base = os.environ.get('QUOTA_BASE_URL', '').strip()
    custom_url = os.environ.get('QUOTA_MODE') == 'custom' and os.environ.get('QUOTA_ENDPOINT', '').strip()
    return bool(manual_base or custom_url)


def main():
    config, name = provider()
    return relay(config, name) if use_relay(config, name) else official()


def notification_paths():
    support = os.path.join(os.path.expanduser('~/Library/Application Support'), 'CodexQuotaMonitor')
    return support, os.path.join(support, 'feishu-settings.json'), os.path.join(support, 'codex-feishu-hook.py')

def read_json(path, default):
    try:
        with open(path, encoding='utf-8') as f:
            return json.load(f)
    except (OSError, ValueError):
        return default


def cc_sessions(directory, wanted):
    """Limit lookups to Codex sessions matching an authorization-center account."""
    import sqlite3
    from contextlib import closing
    sessions = {}
    if not wanted:
        return sessions

    def add(tokens):
        if not isinstance(tokens, dict):
            return
        account, access = tokens.get('account_id'), tokens.get('access_token')
        if isinstance(account, str) and account in wanted and isinstance(access, str) and access:
            sessions.setdefault(account, access)

    stash = read_json(directory / 'codex-login-stash.json', {})
    logins = stash.get('logins') if isinstance(stash, dict) else None
    if isinstance(logins, dict):
        for login in logins.values():
            if isinstance(login, dict):
                add(login.get('tokens'))
    db = directory / 'cc-switch.db'
    if wanted.difference(sessions) and db.is_file():
        try:
            with closing(sqlite3.connect(db.as_uri() + '?mode=ro', uri=True, timeout=1)) as conn:
                for (raw,) in conn.execute("SELECT settings_config FROM providers WHERE app_type='codex'"):
                    try:
                        config = json.loads(raw)
                    except (TypeError, ValueError):
                        continue
                    auth = config.get('auth') if isinstance(config, dict) else None
                    if isinstance(auth, dict):
                        add(auth.get('tokens'))
        except sqlite3.Error:
            # The login stash remains usable when the provider database is unavailable.
            pass
    return sessions


class NoQuotaRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


def cc_usage(account, access):
    request = urllib.request.Request('https://chatgpt.com/backend-api/wham/usage', headers={
        'Authorization': 'Bearer ' + access, 'ChatGPT-Account-Id': account,
        'User-Agent': 'codex-cli', 'Accept': 'application/json',
    })
    with urllib.request.build_opener(NoQuotaRedirect).open(request, timeout=7) as response:
        data = json.loads(response.read(1048576))
    limits = data.get('rate_limit') or {}
    bucket = {}
    for key in ('primary', 'secondary'):
        raw = limits.get(key + '_window')
        if isinstance(raw, dict):
            bucket[key] = {'windowDurationMins': (raw.get('limit_window_seconds') or 0) // 60,
                           'usedPercent': raw.get('used_percent'), 'resetsAt': raw.get('reset_at')}
    return {'plan': data.get('plan_type') or '', 'windows': quota_windows(bucket)}


def cc_accounts(active, directory=None):
    from collections import Counter
    from concurrent.futures import ThreadPoolExecutor
    from pathlib import Path
    directory = directory or Path.home() / '.cc-switch'
    source = directory / 'codex_oauth_auth.json'
    if not source.is_file():
        return {'accounts': [], 'message': '未找到 CC Switch 的 ChatGPT 授权记录'}
    store = read_json(source, None)
    if not isinstance(store, dict) or not isinstance(store.get('accounts'), dict):
        return {'accounts': [], 'message': '无法读取 CC Switch 授权记录'}
    accounts = [(key, a) for key, a in store['accounts'].items() if isinstance(a, dict)]
    if not accounts:
        return {'accounts': [], 'message': '授权中心暂无 ChatGPT 账号'}

    def field_text(record, name):
        value = record.get(name)
        return value.strip() if isinstance(value, str) else ''

    ids = Counter(field_text(a, 'chatgpt_account_id') for _, a in accounts)
    emails = Counter(field_text(a, 'email').casefold() for _, a in accounts)
    current = field_text(active, 'email').casefold() if active.get('windows') else ''
    rows = []
    for key, account in accounts:
        email = field_text(account, 'email')
        account_id = field_text(account, 'chatgpt_account_id')
        match = bool(current and current == email.casefold() and emails[current] == 1)
        row = {'email': email or '未提供邮箱', 'current': match,
               'default': key == store.get('default_account_id')}
        if match:
            row.update(plan=active.get('plan', ''), windows=active['windows'])
        rows.append((row, account_id))

    wanted = {aid for row, aid in rows if not row['current'] and aid and ids[aid] == 1}
    sessions = cc_sessions(directory, wanted)

    def populate(entry):
        row, aid = entry
        if row['current']:
            return row
        if aid not in sessions:
            row['error'] = '暂无可用登录状态，请在 CC Switch 中查看'
            return row
        try:
            row.update(cc_usage(aid, sessions[aid]))
        except urllib.error.HTTPError as exc:
            row['error'] = ('登录状态不可用，请在 CC Switch 中检查' if exc.code in (401, 403)
                            else '额度查询失败 · HTTP ' + str(exc.code))
        except (OSError, urllib.error.URLError):
            row['error'] = '网络异常，暂时无法查询'
        except (ValueError, TypeError, AttributeError, RuntimeError, OverflowError):
            row['error'] = '未返回可用额度'
        return row

    rows.sort(key=lambda pair: (not pair[0]['current'], not pair[0]['default'], pair[0]['email']))
    with ThreadPoolExecutor(max_workers=3) as pool:
        return {'accounts': list(pool.map(populate, rows))}


def atomic_write(path, data, mode=0o600):
    fd, tmp = tempfile.mkstemp(dir=os.path.dirname(path))
    try:
        with os.fdopen(fd, 'wb') as f:
            os.fchmod(fd, mode)
            f.write(data)
        os.replace(tmp, path)
    finally:
        if os.path.exists(tmp):
            os.unlink(tmp)


def write_json(path, data):
    atomic_write(path, json.dumps(data, ensure_ascii=False).encode('utf-8'))


def update_hook(existing_only=True):
    support, _, hook = notification_paths()
    if existing_only and not os.path.isfile(hook):
        return
    os.makedirs(support, mode=0o700, exist_ok=True)
    os.chmod(support, 0o700)
    if os.path.realpath(__file__) != hook:
        with open(__file__, 'rb') as source:
            script = source.read()
        if os.path.isfile(hook):
            with open(hook, 'rb') as current:
                if current.read() == script:
                    return
        atomic_write(hook, script, 0o700)


def is_helper(command):
    return (len(command) >= 2 and command[1] == 'turn-ended' and
            os.path.basename(command[0]) == 'SkyComputerUseClient')


def parse_command(raw):
    try:
        cmd = json.loads(raw)
    except ValueError:
        try:
            import ast
            cmd = ast.literal_eval(raw)
        except (ValueError, SyntaxError):
            cmd = None
    if not isinstance(cmd, list) or not all(isinstance(x, str) for x in cmd):
        raise NotificationError('无法识别现有 notify 配置，已保留原配置。')
    return cmd


def install_notify_hook():
    support, _, hook = notification_paths()
    home = os.environ.get('CODEX_HOME') or os.path.expanduser('~/.codex')
    path = os.path.join(home, 'config.toml')
    if not os.path.isfile(path):
        raise NotificationError('未找到 Codex 配置文件 config.toml。')
    with open(path, encoding='utf-8') as f:
        content = f.read()
    wrapper = ['/usr/bin/python3', hook, '--dispatch']
    chain_path = os.path.join(support, 'notify-chain.json')
    lines = content.splitlines(keepends=True)
    current = []
    for i, line in enumerate(lines):
        if line.lstrip().startswith('['):
            break
        if re.match(r"""^\s*(?:notify|"notify"|'notify')\s*=""", line):
            raw = line.split('=', 1)[1].strip()
            for j in range(i, len(lines)):
                if j > i:
                    raw += '\n' + lines[j]
                if re.search(r'\]\s*(?:#.*)?$', raw):
                    break
            current = parse_command(raw)
            del lines[i:j+1]
            break

    # Keep Codex's helper on the outside so it receives its normal turn metadata.
    # Migrate the older inverse chain without re-registering this script as a child.
    prior = read_json(chain_path, []) if current == wrapper else [current]
    helper, chain = [], []
    for cmd in prior:
        while is_helper(cmd):
            helper = cmd[:2]
            if len(cmd) == 2:
                cmd = []
            elif len(cmd) == 4 and cmd[2] == '--previous-notify':
                cmd = parse_command(cmd[3])
            else:
                raise NotificationError('无法识别系统通知命令，已保留原配置。')
        if cmd == wrapper and current != wrapper:
            chain.extend(c for c in read_json(chain_path, []) if not is_helper(c) and c != wrapper)
        elif cmd and cmd != wrapper:
            chain.append(cmd)
    command = helper + ['--previous-notify', json.dumps(wrapper)] if helper else wrapper
    updated = 'notify = ' + json.dumps(command, ensure_ascii=False) + '\n' + ''.join(lines)
    update_hook(False)
    if updated != content:
        atomic_write(path + '.bak-' + time.strftime('%Y%m%d%H%M%S') + '-' + str(time.time_ns()), content.encode())
    write_json(chain_path, chain)
    if updated != content:
        atomic_write(path, updated.encode())


class NotificationError(RuntimeError):
    """A message suitable for display without leaking URLs or event contents."""


def validate_webhook(url):
    if not isinstance(url, str) or not re.fullmatch(
            r'https://open\.(?:feishu\.cn|larksuite\.com)/open-apis/bot/(?:v2/)?hook/[a-zA-Z0-9_-]+', url):
        raise NotificationError('请从飞书群机器人设置复制完整的 HTTPS Webhook 地址。')


def session_title(event):
    name = event.get('thread-name') or event.get('thread_name')
    thread = event.get('thread-id') or event.get('thread_id')
    if not name and thread:
        home = os.environ.get('CODEX_HOME') or os.path.expanduser('~/.codex')
        try:
            with open(os.path.join(home, 'session_index.jsonl'), encoding='utf-8', errors='replace') as index:
                for line in index:
                    if thread not in line:
                        continue
                    try:
                        row = json.loads(line)
                    except ValueError:
                        continue
                    if isinstance(row, dict) and row.get('id') == thread:
                        name = row.get('thread_name')
        except OSError:
            pass
    title = ' '.join(name.split()) if isinstance(name, str) else ''
    return '【' + (title[:79] + '…' if len(title) > 80 else title or 'Codex') + '】'


def card_payload(message, title='【Codex】', keyword=False, image_key=None):
    # Keep model output from triggering Feishu mentions, including @all.
    message = re.sub(r'<(?=/?at\b)', '&#60;', message, flags=re.I).replace('\r\n', '\n')

    def encode(text):
        card = {'schema': '2.0', 'config': {'update_multi': True},
                'header': {'template': 'blue', 'title': {'tag': 'plain_text', 'content': title}},
                'body': {'elements': [{'tag': 'markdown', 'content': text}]}}
        if image_key:
            card['body']['elements'].append({'tag': 'img', 'img_key': image_key,
                'alt': {'tag': 'plain_text', 'content': '图片附件'}, 'preview': True})
        if keyword:
            card['header']['subtitle'] = {'tag': 'plain_text', 'content': '【Codex】'}
        return json.dumps({'msg_type': 'interactive', 'card': card}, ensure_ascii=False,
                          separators=(',', ':')).encode()

    # Count the entire encoded request, including JSON escapes and card structure.
    limit = 20000
    payload = encode(message[:limit])
    if len(payload) <= limit:
        return payload
    lo, hi = 0, limit
    while lo + 1 < hi:
        mid = (lo + hi) // 2
        if len(encode(message[:mid])) <= limit - 100:
            lo = mid
        else:
            hi = mid
    prefix = message[:lo]
    if len(re.findall(r'(?m)^ {0,3}```', prefix)) % 2:
        prefix += '\n```'
    return encode(prefix + '\n\n…内容已截断，请在 Codex 查看完整回复。')


def send_feishu(event, settings, timeout=10, image_key=None):
    webhook = settings.get('webhook')
    validate_webhook(webhook)
    last = str(event.get('last-assistant-message') or '')
    message = last if last.strip() else 'Codex 本次任务已结束。'
    title = session_title(event)
    code = post_card(webhook, card_payload(message, title, False, image_key), timeout)
    # 19024 means Feishu explicitly rejected the message. Never retry a timeout.
    if str(code) == '19024' and title != '【Codex】':
        code = post_card(webhook, card_payload(message, title, True, image_key), timeout)
    if str(code) == '19024':
        raise NotificationError('飞书关键词不匹配（19024）。请确认机器人允许【Codex】。')
    if str(code) != '0':
        if str(code).isdigit():
            raise NotificationError('飞书拒绝了消息，错误码 ' + str(code)[:10] + '。请检查机器人安全设置。')
        raise NotificationError('飞书未返回成功确认。')


def feishu_api(path, data, token='', content_type='application/json'):
    headers = {'Content-Type': content_type}
    if token:
        headers['Authorization'] = 'Bearer ' + token
    req = urllib.request.Request('https://open.feishu.cn/open-apis/' + path,
        data=data if isinstance(data, bytes) else json.dumps(data).encode(), headers=headers)
    try:
        with urllib.request.urlopen(req, timeout=45) as resp:
            result = json.loads(resp.read(1048576))
    except urllib.error.HTTPError as exc:
        try:
            result = json.loads(exc.read(65536))
        except ValueError:
            raise exc
    if result.get('code') != 0:
        raise NotificationError('飞书附件请求失败，错误码 %s。请检查应用凭据和资源权限。' % result.get('code'))
    return result


def send_attachment(path, target, caption='', thread=''):
    import uuid
    support, settings, _ = notification_paths()
    cfg = read_json(os.path.join(support, 'bridge.json'), {})
    if not cfg.get('AppID') or not cfg.get('Secret'):
        raise NotificationError('请先在飞书私聊中配置自建应用。')
    if target == 'group-image':
        group = read_json(settings, {})
        validate_webhook(group.get('webhook'))
    elif target in ('private-image', 'private-file'):
        state = read_json(os.path.join(support, 'bridge-state.json'), {})
        if not state.get('Owner') or state.get('AppID') != cfg['AppID']:
            raise NotificationError('请先配对飞书私聊账号。')
    else:
        raise NotificationError('不支持的发送目标。')
    image = target.endswith('-image')
    kind = 'image' if image else 'file'
    maximum = (10 if image else 30) * 1024 * 1024
    if not os.path.isfile(path) or os.path.islink(path):
        raise NotificationError('请选择本机普通文件。')
    with open(path, 'rb') as f:
        blob = f.read(maximum)
    if not blob or len(blob) >= maximum:
        raise NotificationError('请选择非空、低于 %d MB 的附件。' % (maximum >> 20))
    name = re.sub(r'[\x00-\x1f"\\]', '_', os.path.basename(path))
    mime = 'application/octet-stream'
    if image:
        mime = next((v for k,v in [(b'\x89PNG\r\n\x1a\n','image/png'),(b'\xff\xd8\xff','image/jpeg'),
            (b'GIF8','image/gif')] if blob.startswith(k)), None)
        if blob[:4] == b'RIFF' and blob[8:12] == b'WEBP':
            mime = 'image/webp'
        if not mime:
            raise NotificationError('图片支持 PNG、JPEG、GIF 和 WebP。')
    token = feishu_api('auth/v3/tenant_access_token/internal',
        {'app_id': cfg['AppID'], 'app_secret': cfg['Secret']})['tenant_access_token']
    boundary = uuid.uuid4().hex
    fields = {'image_type':'message'} if image else {'file_type':'stream','file_name':name}
    form = ''.join(f'--{boundary}\r\nContent-Disposition: form-data; name="{k}"\r\n\r\n{v}\r\n' for k,v in fields.items())
    form += f'--{boundary}\r\nContent-Disposition: form-data; name="{kind}"; filename="{name}"\r\nContent-Type: {mime}\r\n\r\n'
    payload = form.encode() + blob + f'\r\n--{boundary}--\r\n'.encode()
    key = kind + '_key'
    resource = feishu_api('im/v1/' + kind + 's', payload, token,
        'multipart/form-data; boundary=' + boundary)['data'][key]
    if not resource:
        raise NotificationError('飞书未返回附件标识。')
    if target == 'group-image':
        send_feishu({'thread-id': thread, 'last-assistant-message': caption or '图片附件'},
                    group, timeout=30, image_key=resource)
    else:
        data = {'receive_id':state['Owner'], 'msg_type':kind, 'uuid':uuid.uuid4().hex,
                'content':json.dumps({key:resource})}
        if not feishu_api('im/v1/messages?receive_id_type=open_id',data,token)['data'].get('message_id'):
            raise NotificationError('飞书未确认收到附件。')


def post_card(webhook, payload, timeout):
    request = urllib.request.Request(webhook, data=payload, headers={'Content-Type': 'application/json; charset=utf-8'})
    with urllib.request.urlopen(request, timeout=timeout) as response:
        body = response.read(1048577)
    result = json.loads(body)
    return result.get('code', result.get('StatusCode')) if isinstance(result, dict) else None


def safe_error(exc):
    if isinstance(exc, NotificationError):
        return str(exc)
    if isinstance(exc, urllib.error.HTTPError):
        return '飞书请求失败，HTTP ' + str(exc.code)
    if isinstance(exc, (TimeoutError, urllib.error.URLError)):
        return '无法连接飞书，请检查网络。'
    if isinstance(exc, OSError):
        return '无法读写通知配置，请检查本机文件权限。'
    return '通知数据或飞书响应无效。'


def dispatch(raw, forward):
    if os.environ.get('CODEX_QUOTA_DISPATCHING') == '1':
        return 0
    support, path, hook = notification_paths()
    os.makedirs(support, mode=0o700, exist_ok=True)
    status = os.path.join(support, 'notify-status.json')
    recent_path = os.path.join(support, 'notify-recent.json')
    try:
        event = json.loads(raw)
        if event.get('type') != 'agent-turn-complete':
            return 0
        # Serialize distinct turns. Keep only opaque identifiers, never the chat or URL.
        identity = [event.get('thread-id'), event.get('turn-id')]
        key = hashlib.sha256(json.dumps(identity).encode()).hexdigest() if identity[1] else None
        with open(os.path.join(support, 'notify-dispatch.lock'), 'a') as lock:
            fcntl.flock(lock, fcntl.LOCK_EX)
            recent = read_json(recent_path, [])
            if key and key in recent:
                return 0
            if forward:
                for cmd in read_json(os.path.join(support, 'notify-chain.json'), []):
                    if not cmd or any(hook in arg or 'codex-feishu-hook.py' in arg for arg in cmd):
                        continue
                    if is_helper(cmd) and '--previous-notify' in cmd:
                        continue
                    try:
                        subprocess.run(cmd + [raw], env=dict(os.environ, CODEX_QUOTA_DISPATCHING='1'),
                                       stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
                                       stderr=subprocess.DEVNULL, timeout=5, check=False)
                    except (OSError, subprocess.TimeoutExpired):
                        pass
            send_feishu(event, read_json(path, {}))
            if key:
                write_json(recent_path, recent[-127:] + [key])
            message = '飞书已确认收到消息。'
            code = 0
    except Exception as exc:
        message = safe_error(exc)
        code = 1
    write_json(status, {'time': time.strftime('%m-%d %H:%M:%S'), 'message': message})
    return code


def notification_main(args):
    mode = args[0]
    if mode == '--attachment':
        send_attachment(args[2], args[1], args[3] if len(args)>3 else '', os.getenv('CODEX_THREAD_ID',''))
    elif mode == '--update-hook':
        update_hook()
    elif mode == '--install-hook':
        install_notify_hook()
    elif mode in ('--save-settings', '--test-settings'):
        settings = json.load(sys.stdin)
        validate_webhook(settings.get('webhook'))
        if mode == '--test-settings':
            send_feishu({'last-assistant-message': '**飞书卡片测试成功**\n任务结束后，最后回复会显示在这里。'}, settings)
        else:
            install_notify_hook()
            write_json(notification_paths()[1], {'webhook': settings['webhook']})
    elif mode == '--hook' and os.environ.get('CODEX_QUOTA_TEST_MODE') == '1':
        send_feishu(json.loads(os.environ['CODEX_QUOTA_TEST_EVENT']),
                    {'webhook': os.environ.get('CODEX_QUOTA_TEST_WEBHOOK')})
    else:
        raw = args[-1] if len(args) > 1 or mode.startswith('{') else sys.stdin.read()
        return dispatch(raw, mode == '--dispatch')
    return 0


if __name__ == '__main__':
    if sys.argv[1:] == ['--cc-accounts']:
        try:
            print(json.dumps(cc_accounts(json.load(sys.stdin)), ensure_ascii=False))
        except Exception:
            print(json.dumps({'accounts': [], 'message': 'CC Switch 账号暂不可用'}))
        sys.exit(0)
    if len(sys.argv) > 1:
        try:
            sys.exit(notification_main(sys.argv[1:]))
        except Exception as exc:
            print(safe_error(exc), file=sys.stderr)
            sys.exit(1)
    try:
        print(json.dumps(main(), ensure_ascii=False))
    except Exception as e:
        print(json.dumps({'error': str(e)}, ensure_ascii=False))
