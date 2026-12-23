import io
import json
import os
from pathlib import Path
import stat
import sys
import tempfile
import unittest
from concurrent.futures import ThreadPoolExecutor
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'macos'))
import codex_quota_monitor as monitor


class Notifications(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        home = Path(tmp.name)
        env = patch.dict(os.environ, HOME=str(home), CODEX_HOME=str(home), CODEX_QUOTA_DISPATCHING='')
        env.start()
        self.addCleanup(env.stop)
        self.config = home / 'config.toml'
        self.config.write_text('model = "example"\n')
        self.support, self.settings, self.hook = map(Path, monitor.notification_paths())
        self.chain = self.support / 'notify-chain.json'
        self.wrapper = ['/usr/bin/python3', str(self.hook), '--dispatch']
        self.helper = ['/test/SkyComputerUseClient', 'turn-ended']
        self.data = {'webhook': 'https://open.feishu.cn/open-apis/bot/v2/hook/test'}
        self.event = {'type': 'agent-turn-complete', 'thread-id': 'a', 'turn-id': '1',
                      'input-messages': ['private'], 'last-assistant-message': '测试结果ABC'}
        self.save()

    def card_content(self, post):
        post.assert_called_once()
        data = post.call_args.args[0].data
        self.assertLessEqual(len(data), 20000)
        payload = json.loads(data)
        self.assertEqual(payload['msg_type'], 'interactive')
        self.assertNotIn('content', payload)
        self.assertEqual(payload['card']['schema'], '2.0')
        self.assertTrue(payload['card']['config']['update_multi'])
        self.assertEqual(payload['card']['header']['title']['content'], '【Codex】')
        element, = payload['card']['body']['elements']
        self.assertEqual(element['tag'], 'markdown')
        return element['content']

    @patch('urllib.request.urlopen')
    def test_card_markdown_and_mentions(self, post):
        post.return_value.__enter__.return_value.read.return_value = b'{"code":0}'
        text = Path(__file__).with_name('feishu-card.md').read_text().strip()
        self.event['last-assistant-message'] = text + '\r\n<at id=all></at>'
        self.assertEqual(monitor.dispatch(json.dumps(self.event), True), 0)
        self.assertEqual(self.card_content(post), text + '\n&#60;at id=all>&#60;/at>')

    @patch('urllib.request.urlopen')
    def test_card_size_includes_json_escapes(self, post):
        post.return_value.__enter__.return_value.read.return_value = b'{"code":0}'
        self.event['last-assistant-message'] = '```text\n' + '测试💡"\\\n' * 2500
        self.assertEqual(monitor.dispatch(json.dumps(self.event), True), 0)
        text = self.card_content(post)
        self.assertIn('\n```\n\n…内容已截断', text)
        self.assertNotIn('\ufffd', text)

    def save(self):
        with patch('sys.stdin', io.StringIO(json.dumps(self.data))):
            self.assertEqual(monitor.notification_main(['--save-settings']), 0)

    @patch('urllib.request.urlopen')
    def test_session_title_and_keyword_fallback(self, post):
        index = self.config.parent / 'session_index.jsonl'
        index.write_text('{"id":"a","thread_name":"旧名"}\n{"id":"a","thread_name":"新会话"}\n'
                         '{"id":"other","thread_name":"不同会话"}\n{"id":"a"')
        self.assertEqual(monitor.session_title(self.event), '【新会话】')
        post.return_value.__enter__.return_value.read.side_effect = [b'{"code":19024}', b'{"code":0}']
        self.assertEqual(monitor.dispatch(json.dumps(self.event), False), 0)
        headers = [json.loads(c.args[0].data)['card']['header'] for c in post.call_args_list]
        self.assertEqual([h['title']['content'] for h in headers], ['【新会话】']*2)
        self.assertNotIn('subtitle', headers[0])
        self.assertEqual(headers[1]['subtitle']['content'], '【Codex】')

    def test_permissions_and_upgrade(self):
        for file in [self.settings, self.chain, self.config, *self.config.parent.glob('config.toml.bak-*')]:
            self.assertEqual(stat.S_IMODE(file.stat().st_mode), 0o600)
        self.assertEqual(stat.S_IMODE(self.support.stat().st_mode), 0o700)
        self.assertNotIn(self.data['webhook'], self.config.read_text())
        self.hook.write_text('old script')
        monitor.update_hook()
        self.assertEqual(self.hook.read_bytes(), Path(monitor.__file__).read_bytes())

    def test_recursive_legacy_helper_migration_is_stable(self):
        outer = self.helper + ['--previous-notify', json.dumps(self.wrapper)]
        self.chain.write_text(json.dumps([outer]))
        self.save()
        first = self.config.read_text()
        self.assertEqual(json.loads(first.splitlines()[0].split('=', 1)[1]), outer)
        self.assertEqual(json.loads(self.chain.read_text()), [])
        self.save()
        self.assertEqual(first, self.config.read_text())
        self.assertEqual(json.loads(self.chain.read_text()), [])

    def test_existing_notifier_preserved(self):
        previous = ['tool', '--arg']
        self.config.write_text('notify = ' + json.dumps(self.helper + ['--previous-notify', json.dumps(previous)]) + '\n')
        self.save()
        self.save()
        self.assertEqual(json.loads(self.chain.read_text()), [previous])

    def test_unknown_config_unchanged(self):
        old = 'notify = something\n[model_providers.sample]\n'
        self.config.write_text(old)
        with self.assertRaises(monitor.NotificationError):
            self.save()
        self.assertEqual(self.config.read_text(), old)

    @patch('urllib.request.urlopen')
    def test_payload_and_redaction(self, post):
        post.return_value.__enter__.return_value.read.return_value = b'{"code":0}'
        self.assertEqual(monitor.dispatch(json.dumps(self.event), True), 0)
        self.assertEqual(self.card_content(post), '测试结果ABC')
        for name in ('notify-status.json', 'notify-recent.json'):
            content = (self.support / name).read_text()
            for secret in ('private', '测试结果ABC', self.data['webhook']):
                self.assertNotIn(secret, content)

    @patch('urllib.request.urlopen')
    def test_legacy_name_ignored_and_removed_on_save(self, post):
        post.return_value.__enter__.return_value.read.return_value = b'{"code":0}'
        self.data['device_name'] = '旧设备'
        monitor.write_json(self.settings, self.data)
        self.event['last-assistant-message'] = '第一行\n第二行'
        self.assertEqual(monitor.dispatch(json.dumps(self.event), True), 0)
        self.assertEqual(self.card_content(post), '第一行\n第二行')
        self.save()
        self.assertEqual(json.loads(self.settings.read_text()), {'webhook': self.data['webhook']})

    @patch('urllib.request.urlopen')
    def test_settings_preview_has_no_hostname(self, post):
        post.return_value.__enter__.return_value.read.return_value = b'{"code":0}'
        with patch('sys.stdin', io.StringIO(json.dumps(self.data))):
            self.assertEqual(monitor.notification_main(['--test-settings']), 0)
        self.assertEqual(self.card_content(post), '**飞书卡片测试成功**\n任务结束后，最后回复会显示在这里。')

    @patch('urllib.request.urlopen')
    def test_rejected_then_retried(self, post):
        post.return_value.__enter__.return_value.read.side_effect = [b'{"code":19024}', b'{}', b'{"StatusCode":0}']
        self.assertEqual(monitor.dispatch(json.dumps(self.event), True), 1)
        self.assertIn('19024', (self.support / 'notify-status.json').read_text())
        self.assertEqual(monitor.dispatch(json.dumps(self.event), True), 1)
        self.assertEqual(monitor.dispatch(json.dumps(self.event), True), 0)

    @patch.object(monitor, 'send_feishu')
    def test_parallel_and_repeated_events(self, send):
        events = [json.dumps(dict(self.event, **{'turn-id': str(i)})) for i in range(8)] * 3
        with ThreadPoolExecutor(8) as pool:
            self.assertEqual(list(pool.map(lambda e: monitor.dispatch(e, True), events)), [0]*24)
        self.assertEqual(send.call_count, 8)

    @patch.object(monitor, 'send_feishu')
    def test_recursion_and_irrelevant_events(self, send):
        with patch.dict(os.environ, CODEX_QUOTA_DISPATCHING='1'):
            monitor.dispatch(json.dumps(self.event), True)
        monitor.dispatch('{"type":"unrelated"}', True)
        send.assert_not_called()

    def test_wrong_destination_rejected(self):
        self.data['webhook'] = 'https://example.org/open-apis/bot/v2/hook/test'
        with self.assertRaises(monitor.NotificationError):
            self.save()
        self.assertNotIn('example.org', self.settings.read_text())


if __name__ == '__main__':
    unittest.main()
