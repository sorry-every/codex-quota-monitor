import json
import sqlite3
import sys
import tempfile
import unittest
import urllib.error
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'macos'))
import codex_quota_monitor as monitor


class CCSwitchAccounts(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.directory = Path(tmp.name)
        self.store = self.directory / 'codex_oauth_auth.json'
        self.accounts = {
            'work': {'email': 'work@example.org', 'chatgpt_account_id': 'work-id', 'refresh_token': 'unused'},
            'home': {'email': 'home@example.org', 'chatgpt_account_id': 'home-id'},
        }
        self.write_store()
        self.active = {'email': 'HOME@example.org', 'plan': 'plus', 'windows': [
            {'window': '5 小时', 'minutes': 300, 'remaining': 62, 'reset': '2026-12-23 15:02'}]}
        self.db = self.directory / 'cc-switch.db'
        conn = sqlite3.connect(self.db)
        conn.execute('CREATE TABLE providers (app_type TEXT, settings_config TEXT)')
        for app, aid in [('codex', 'work-id'), ('claude', 'home-id'), ('codex', 'other')]:
            tokens = {'account_id': aid, 'access_token': 'sample-' + aid, 'refresh_token': 'unused'}
            conn.execute('INSERT INTO providers VALUES (?, ?)', (app, json.dumps({'auth': {'tokens': tokens}})))
        conn.commit()
        conn.close()

    def write_store(self):
        self.store.write_text(json.dumps({'accounts': self.accounts, 'default_account_id': 'work'}))

    @patch('urllib.request.build_opener')
    def test_live_and_stored_accounts(self, opener):
        data = {'plan_type': 'plus', 'rate_limit': {
            'primary_window': {'used_percent': 6, 'limit_window_seconds': 18000, 'reset_at': 1797904844},
            'secondary_window': {'used_percent': 45, 'limit_window_seconds': 604800, 'reset_at': 1798440762}}}
        get = opener.return_value.open
        get.return_value.__enter__.return_value.read.return_value = json.dumps(data).encode()
        before = [p.read_bytes() for p in (self.store, self.db)]
        result = monitor.cc_accounts(self.active, self.directory)
        current, other = result['accounts']
        self.assertTrue(current['current'])
        self.assertFalse(current['default'])
        self.assertTrue(other['default'])
        self.assertEqual(current['windows'], self.active['windows'])
        self.assertEqual({w['minutes']: w['remaining'] for w in other['windows']}, {300: 94, 10080: 55})
        self.assertEqual(get.call_count, 1)
        req = get.call_args.args[0]
        self.assertEqual(req.full_url, 'https://chatgpt.com/backend-api/wham/usage')
        self.assertEqual(req.get_header('Chatgpt-account-id'), 'work-id')
        self.assertEqual(req.get_header('Authorization'), 'Bearer sample-work-id')
        self.assertIsNone(monitor.NoQuotaRedirect().redirect_request(None, None, None, None, None, None))
        self.assertEqual(before, [p.read_bytes() for p in (self.store, self.db)])
        for secret in ['sample-', 'unused', 'work-id', 'home-id', 'token']:
            self.assertNotIn(secret, json.dumps(result))

    @patch.object(monitor, 'cc_usage')
    def test_missing_and_expired_sessions(self, usage):
        usage.side_effect = urllib.error.HTTPError('hidden', 401, 'denied', {}, None)
        rows = monitor.cc_accounts(self.active, self.directory)['accounts']
        self.assertEqual(rows[0]['windows'], self.active['windows'])
        self.assertIn('登录状态', rows[1]['error'])
        self.assertNotIn('hidden', json.dumps(rows))
        self.db.unlink()
        rows = monitor.cc_accounts({}, self.directory)['accounts']
        self.assertTrue(all('error' in r for r in rows))
        self.assertFalse(self.db.exists())
        self.assertEqual(usage.call_count, 1)

    @patch.object(monitor, 'cc_usage')
    def test_stash_only_and_removed_account(self, usage):
        self.db.unlink()
        stash = {'logins': {'example': {'tokens': {'account_id': 'work-id', 'access_token': 'sample'}}}}
        (self.directory / 'codex-login-stash.json').write_text(json.dumps(stash))
        usage.return_value = self.active.copy()
        usage.return_value.pop('email')
        monitor.cc_accounts(self.active, self.directory)
        usage.assert_called_once_with('work-id', 'sample')
        del self.accounts['work']
        self.write_store()
        self.assertEqual(len(monitor.cc_accounts(self.active, self.directory)['accounts']), 1)
        self.assertEqual(usage.call_count, 1)

    @patch.object(monitor, 'cc_usage')
    def test_ambiguous_accounts_do_not_share_quotas(self, usage):
        self.accounts['work'] = self.accounts['home'].copy()
        self.write_store()
        rows = monitor.cc_accounts(self.active, self.directory)['accounts']
        self.assertTrue(all('error' in row and not row['current'] for row in rows))
        usage.assert_not_called()

    def test_missing_empty_or_invalid_store(self):
        self.store.unlink()
        self.assertFalse(monitor.cc_accounts({}, self.directory)['accounts'])
        for text in ('{}', 'not json', '{"accounts":{}}'):
            self.store.write_text(text)
            self.assertFalse(monitor.cc_accounts({}, self.directory)['accounts'])


if __name__ == '__main__':
    unittest.main()
