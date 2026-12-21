import os
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'macos'))
import codex_quota_monitor as monitor


class ProviderSelection(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        env = patch.dict(os.environ, {'CODEX_HOME': tmp.name}, clear=True)
        env.start()
        self.addCleanup(env.stop)
        self.config = Path(tmp.name) / 'config.toml'

    def test_custom_chatgpt_account(self):
        self.config.write_text('model_provider = "custom"\n[model_providers.custom]\n'
                               'name = "custom"\nrequires_openai_auth = true\nwire_api = "responses"\n')
        with patch.object(monitor, 'official', return_value={'remaining': 65}), patch.object(monitor, 'relay') as relay:
            self.assertEqual(monitor.main(), {'remaining': 65})
            relay.assert_not_called()

    def test_switch_between_provider_urls(self):
        for url, expected in [('', False), ('https://api.openai.com/v1', False),
                              ('https://chatgpt.com/backend-api/codex', False),
                              ('https://relay.example.com/v1', True),
                              ('https://api.openai.com.example.org/v1', True)]:
            with self.subTest(url=url):
                self.assertEqual(monitor.use_relay({'base_url': url}, 'custom'), expected)

    def test_manual_relay_and_custom_endpoint(self):
        with patch.dict(os.environ, QUOTA_BASE_URL='https://relay.example.org/v1'):
            self.assertTrue(monitor.use_relay({}, 'custom'))
        with patch.dict(os.environ, QUOTA_MODE='custom', QUOTA_ENDPOINT='https://relay.example.org/balance'):
            self.assertTrue(monitor.use_relay({}, 'custom'))
            self.assertFalse(monitor.use_relay({}, 'openai'))

    def test_explicit_overrides(self):
        with patch.dict(os.environ, QUOTA_RELAY_ENABLED='0'):
            self.assertFalse(monitor.use_relay({'base_url': 'https://relay.example.org'}, 'custom'))
        with patch.dict(os.environ, QUOTA_FORCE_RELAY='1'):
            self.assertTrue(monitor.use_relay({}, 'openai'))


if __name__ == '__main__':
    unittest.main()
