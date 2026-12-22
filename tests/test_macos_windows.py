import sys
import time
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'macos'))
from codex_quota_monitor import quota_windows


class QuotaWindows(unittest.TestCase):
    def setUp(self):
        self.short = {'windowDurationMins': 300, 'usedPercent': 30, 'resetsAt': 1797904844}
        self.week = {'windowDurationMins': 10080, 'usedPercent': 20, 'resetsAt': 1798440762}

    def test_each_percentage_stays_with_its_own_reset(self):
        for short_used in (10, 30):
            self.short['usedPercent'] = short_used
            for first, second in [(self.short, self.week), (self.week, self.short)]:
                windows = quota_windows({'primary': first, 'secondary': second})
                self.assertEqual(windows[0]['minutes'], 10080 if short_used < 20 else 300)
                self.assertEqual(len(windows), 2)
                for w in windows:
                    raw = self.short if w['minutes'] == 300 else self.week
                    self.assertEqual(w['remaining'], 100 - raw['usedPercent'])
                    self.assertEqual(w['reset'], time.strftime('%Y-%m-%d %H:%M', time.localtime(raw['resetsAt'])))

    def test_tied_percentages_still_show_both(self):
        self.week['usedPercent'] = self.short['usedPercent']
        windows = quota_windows({'primary': self.week, 'secondary': self.short})
        self.assertEqual([w['window'] for w in windows], ['每周', '5 小时'])
        self.assertNotEqual(windows[0]['reset'], windows[1]['reset'])

    def test_only_one_window(self):
        for raw in (self.short, self.week):
            windows = quota_windows({'primary': {'usedPercent': None}, 'secondary': raw})
            self.assertEqual([w['minutes'] for w in windows], [raw['windowDurationMins']])

    def test_missing_reset_is_never_taken_from_other_window(self):
        self.short['resetsAt'] = None
        windows = quota_windows({'primary': self.short, 'secondary': self.week})
        self.assertEqual(windows[0]['reset'], '未知')
        self.assertNotEqual(windows[1]['reset'], '未知')

    def test_no_usable_window(self):
        with self.assertRaisesRegex(RuntimeError, '未返回可用额度'):
            quota_windows({'primary': None, 'secondary': {}})


if __name__ == '__main__':
    unittest.main()
