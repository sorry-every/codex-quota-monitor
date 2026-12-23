import json
import os
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'macos'))
import codex_quota_monitor as q

class Media(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        env = patch.dict(os.environ, HOME=tmp.name)
        env.start()
        self.addCleanup(env.stop)
        root, cfg, _ = q.notification_paths()
        os.makedirs(root)
        q.write_json(cfg, {'webhook':'https://open.feishu.cn/open-apis/bot/v2/hook/example'})
        q.write_json(os.path.join(root,'bridge.json'), {'AppID':'cli_test','Secret':'fake'})
        self.state = os.path.join(root,'bridge-state.json')
        self.path = Path(tmp.name)/'test.png'
        self.path.write_bytes(b'\x89PNG\r\n\x1a\nexample')

    @patch.object(q,'post_card', return_value=0)
    @patch.object(q,'feishu_api')
    def test_group(self,api,post):
        api.side_effect=[{'tenant_access_token':'token'},{'data':{'image_key':'img_1'}}]
        q.send_attachment(self.path,'group-image','hello')
        card=json.loads(post.call_args.args[1])['card']
        self.assertEqual(card['body']['elements'][1]['img_key'],'img_1')
        self.assertEqual(card['body']['elements'][0]['content'],'hello')

    @patch.object(q,'feishu_api')
    def test_file(self,api):
        with self.assertRaises(q.NotificationError):
            q.send_attachment(self.path,'private-file')
        api.assert_not_called()
        q.write_json(self.state,{'Owner':'paired','AppID':'cli_test'})
        api.side_effect=[{'tenant_access_token':'token'},{'data':{'file_key':'f'}},{'data':{'message_id':'m'}}]
        q.send_attachment(self.path,'private-file')
        self.assertEqual(api.call_args.args[1]['receive_id'],'paired')
        self.assertEqual(api.call_args.args[1]['msg_type'],'file')
