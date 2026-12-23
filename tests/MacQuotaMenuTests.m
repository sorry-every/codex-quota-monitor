// clang -fobjc-arc -framework Cocoa tests/MacQuotaMenuTests.m -o macos/build/MacQuotaMenuTests
#define main monitorApplicationMain
#import "../macos/Monitor.m"
#undef main
#include <assert.h>

int main(void) {
    @autoreleasepool {
        [NSApplication sharedApplication];
        Monitor *app = [Monitor new];
        app.detail = [NSTextField labelWithString:@""];
        app.value = [NSTextField labelWithString:@""];
        app.period = [NSPopUpButton new];
        app.period.autoenablesItems = NO;
        [app.period addItemsWithTitles:@[@"自动选择额度", @"5 小时额度", @"每周额度"]];
        app.menuDetail = [NSMenuItem new];
        app.quotaItems = @[[NSMenuItem new], [NSMenuItem new]];
        NSMenu *menu = [NSMenu new];
        [menu addItem:app.menuDetail];
        for (NSMenuItem *row in app.quotaItems) {
            row.target = app;
            [menu addItem:row];
        }
        NSDictionary *week = @{@"minutes":@10080, @"window":@"每周", @"remaining":@42, @"reset":@"2026-12-28 14:52"};
        NSDictionary *shortWindow = @{@"minutes":@300, @"window":@"5 小时", @"remaining":@82, @"reset":@"2026-12-22 10:00"};
        app.quotaWindows = @[week, shortWindow];
        [app.period selectItemAtIndex:0];
        [app periodChanged:nil];
        [menu update];
        NSMenuItem *first = app.quotaItems[0], *second = app.quotaItems[1];
        assert(first.enabled && second.enabled);
        assert(first.state == NSControlStateValueOn && second.state == NSControlStateValueOff);
        assert([first.title isEqual:@"每周额度  42%  ·  重置 2026-12-28 14:52"]);
        assert([second.title isEqual:@"5 小时额度  82%  ·  重置 2026-12-22 10:00"]);
        assert([app.value.stringValue isEqual:@"42%"] && [app.detail.stringValue isEqual:@"每周额度 · 重置 2026-12-28 14:52"]);
        puts(first.title.UTF8String);
        puts(second.title.UTF8String);
        [app chooseQuota:second];
        assert([app.value.stringValue isEqual:@"82%"] && [app.detail.stringValue isEqual:@"5 小时额度 · 重置 2026-12-22 10:00"]);
        assert(first.tag == 1 && second.tag == 2);
        puts(first.title.UTF8String);
        puts(second.title.UTF8String);
        [app chooseQuota:second];
        assert([app.value.stringValue isEqual:@"42%"]);
        app.quotaWindows = @[shortWindow];
        [app displayQuota];
        assert(second.hidden && !first.hidden && app.period.indexOfSelectedItem == 0);
        assert(![app.period itemAtIndex:2].enabled);
        assert([app.value.stringValue isEqual:@"82%"]);
        app.quotaWindows = @[shortWindow, week];
        [app displayQuota];
        assert(!second.hidden && [app.value.stringValue isEqual:@"42%"]);
        app.accountAnchor = NSMenuItem.separatorItem;
        [menu addItem:app.accountAnchor];
        NSDictionary *active = @{@"email":@"active@example.org", @"plan":@"plus", @"current":@YES,
                                 @"default":@YES, @"windows":@[week, shortWindow]};
        NSDictionary *unavailable = @{@"email":@"other@example.org", @"error":@"登录状态不可用"};
        [app renderAccounts:@{@"accounts":@[active, unavailable]}];
        assert(app.accountRows.count == 4);
        assert([menu indexOfItem:app.accountRows.firstObject] == [menu indexOfItem:second] + 1);
        assert([menu indexOfItem:app.accountRows.lastObject] + 1 == [menu indexOfItem:app.accountAnchor]);
        NSMenuItem *entry = app.accountRows[2];
        assert([entry.title containsString:@"当前 · 默认"]);
        assert([entry.title containsString:@"5 小时 82% 重置 12-22 10:00"]);
        assert([entry.title containsString:@"每周 42% 重置 12-28 14:52"]);
        assert([app.accountRows[3].title containsString:@"登录状态不可用"]);
        assert(entry.view.subviews.count == 10);
        [app renderAccounts:@{@"accounts":@[active]}];
        assert(app.accountRows.count == 3 && menu.numberOfItems == 7);
        [app renderAccounts:nil];
        assert(menu.numberOfItems == 4);
        [app clearQuota];
        assert(first.hidden && second.hidden && !app.menuDetail.hidden);
        [NSUserDefaults.standardUserDefaults removeObjectForKey:@"period"];
        puts("All quota menu checks passed");
    }
    return 0;
}
