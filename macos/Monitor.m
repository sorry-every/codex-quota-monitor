#import <Cocoa/Cocoa.h>
#import <sys/stat.h>

static NSInteger periodIndex(NSDictionary *window) {
    NSInteger minutes = [window[@"minutes"] integerValue];
    return minutes == 300 ? 1 : minutes == 10080 ? 2 : 0;
}

@interface Monitor : NSObject <NSApplicationDelegate, NSWindowDelegate>
@property NSStatusItem *item;
@property NSWindow *window;
@property NSWindow *settings;
@property NSWindow *feishuSettings;
@property NSWindow *bridgeWindow;
@property NSTask *bridgeProcess;
@property NSPipe *bridgeInput;
@property NSTextField *bridgeID,*bridgeProject,*bridgeExtraProject,*bridgeStatus;
@property NSSecureTextField *bridgeKey;
@property NSButton *bridgeWrite;
@property NSString *bridgeMessage;
@property NSTextField *account, *value, *detail, *status, *base, *endpoint, *path, *unit, *userID, *feishuStatus;
@property NSSecureTextField *secret;
@property NSSecureTextField *webhook;
@property NSPopUpButton *mode, *period;
@property NSButton *enabled;
@property NSMenuItem *menuDetail;
@property NSArray<NSMenuItem *> *quotaItems;
@property NSArray<NSDictionary *> *quotaWindows;
@property NSMenuItem *accountAnchor;
@property NSArray<NSMenuItem *> *accountRows;
@property NSUInteger accountGeneration;
@property BOOL busy;
@end
@implementation Monitor
- (NSTextField *)label:(NSString *)text frame:(NSRect)frame size:(CGFloat)size {
    NSTextField *field = [NSTextField labelWithString:text]; field.frame = frame; field.font = [NSFont systemFontOfSize:size]; return field;
}
- (NSButton *)button:(NSString *)title action:(SEL)action frame:(NSRect)frame {
    NSButton *button = [NSButton buttonWithTitle:title target:self action:action]; button.frame = frame; button.bezelStyle = NSBezelStyleRounded; return button;
}
- (NSTextField *)textField:(NSRect)frame placeholder:(NSString *)placeholder {
    NSTextField *field = [[NSTextField alloc] initWithFrame:frame]; field.placeholderString = placeholder; return field;
}
- (NSMenu *)textEditingMenu {
    NSMenu *menu=[NSMenu new];
    NSMenuItem *cut=[[NSMenuItem alloc] initWithTitle:@"剪切" action:@selector(cut:) keyEquivalent:@""]; [menu addItem:cut];
    NSMenuItem *copy=[[NSMenuItem alloc] initWithTitle:@"拷贝" action:@selector(copy:) keyEquivalent:@""]; [menu addItem:copy];
    NSMenuItem *paste=[[NSMenuItem alloc] initWithTitle:@"粘贴" action:@selector(paste:) keyEquivalent:@""]; [menu addItem:paste];
    [menu addItem:[NSMenuItem separatorItem]];
    NSMenuItem *selectAll=[[NSMenuItem alloc] initWithTitle:@"全选" action:@selector(selectAll:) keyEquivalent:@""]; [menu addItem:selectAll];
    return menu;
}
- (void)installEditMenu {
    NSMenu *mainMenu=[NSMenu new];
    NSMenuItem *appItem=[NSMenuItem new]; NSMenu *appMenu=[NSMenu new];
    NSString *appName=[[NSProcessInfo processInfo] processName];
    NSMenuItem *quit=[[NSMenuItem alloc] initWithTitle:[@"退出 " stringByAppendingString:appName] action:@selector(terminate:) keyEquivalent:@"q"]; [appMenu addItem:quit]; appItem.submenu=appMenu; [mainMenu addItem:appItem];
    NSMenuItem *editItem=[NSMenuItem new]; NSMenu *editMenu=[[NSMenu alloc] initWithTitle:@"编辑"];
    NSMenuItem *undo=[[NSMenuItem alloc] initWithTitle:@"撤销" action:@selector(undo:) keyEquivalent:@"z"]; [editMenu addItem:undo];
    NSMenuItem *redo=[[NSMenuItem alloc] initWithTitle:@"重做" action:@selector(redo:) keyEquivalent:@"Z"]; [editMenu addItem:redo]; [editMenu addItem:[NSMenuItem separatorItem]];
    NSMenuItem *cut=[[NSMenuItem alloc] initWithTitle:@"剪切" action:@selector(cut:) keyEquivalent:@"x"]; [editMenu addItem:cut];
    NSMenuItem *copy=[[NSMenuItem alloc] initWithTitle:@"拷贝" action:@selector(copy:) keyEquivalent:@"c"]; [editMenu addItem:copy];
    NSMenuItem *paste=[[NSMenuItem alloc] initWithTitle:@"粘贴" action:@selector(paste:) keyEquivalent:@"v"]; [editMenu addItem:paste];
    [editMenu addItem:[NSMenuItem separatorItem]];
    NSMenuItem *selectAll=[[NSMenuItem alloc] initWithTitle:@"全选" action:@selector(selectAll:) keyEquivalent:@"a"]; [editMenu addItem:selectAll]; editItem.submenu=editMenu; [mainMenu addItem:editItem];
    NSApp.mainMenu=mainMenu;
}
- (void)applicationDidFinishLaunching:(NSNotification *)note {
    [self installEditMenu];
    // A drag-and-drop upgrade must also replace the old background script.
    NSString *hook=[[self supportDirectory] stringByAppendingPathComponent:@"codex-feishu-hook.py"];
    if ([NSFileManager.defaultManager fileExistsAtPath:hook]) {
        NSTask *update=[NSTask new]; update.executableURL=[NSURL fileURLWithPath:@"/usr/bin/python3"];
        update.arguments=@[[self hookScriptPath], @"--update-hook"];
        [update launchAndReturnError:NULL];
    }
    self.item = [[NSStatusBar systemStatusBar] statusItemWithLength:NSVariableStatusItemLength]; self.item.button.title = @"◉ --";
    NSMenu *menu = [NSMenu new];
    NSMenuItem *open = [[NSMenuItem alloc] initWithTitle:@"打开主窗口" action:@selector(show:) keyEquivalent:@""]; open.target = self; [menu addItem:open];
    self.menuDetail = [[NSMenuItem alloc] initWithTitle:@"正在读取…" action:nil keyEquivalent:@""]; [menu addItem:self.menuDetail];
    self.quotaItems = @[[NSMenuItem new], [NSMenuItem new]];
    for (NSMenuItem *row in self.quotaItems) {
        row.target = self;
        row.hidden = YES;
        [menu addItem:row];
    }
    self.accountAnchor = NSMenuItem.separatorItem;
    [menu addItem:self.accountAnchor];
    NSMenuItem *refresh = [[NSMenuItem alloc] initWithTitle:@"立即刷新" action:@selector(refresh:) keyEquivalent:@"r"]; refresh.target=self; [menu addItem:refresh];
    NSMenuItem *settings = [[NSMenuItem alloc] initWithTitle:@"中转余额设置" action:@selector(showSettings:) keyEquivalent:@""]; settings.target=self; [menu addItem:settings];
    NSMenuItem *chat = [[NSMenuItem alloc] initWithTitle:@"飞书私聊…" action:@selector(showBridge:) keyEquivalent:@""]; chat.target=self; [menu addItem:chat];
    if ([NSUserDefaults.standardUserDefaults boolForKey:@"bridgeEnabled"]) [self startBridge];
    NSMenuItem *quit = [[NSMenuItem alloc] initWithTitle:@"退出" action:@selector(terminate:) keyEquivalent:@"q"]; quit.target=NSApp; [menu addItem:quit]; self.item.menu=menu;
    [self buildWindow]; [self show:nil]; [self refresh:nil];
    [NSTimer scheduledTimerWithTimeInterval:60 target:self selector:@selector(refresh:) userInfo:nil repeats:YES];
}
- (void)buildWindow {
    self.window = [[NSWindow alloc] initWithContentRect:NSMakeRect(0,0,440,440) styleMask:NSWindowStyleMaskTitled|NSWindowStyleMaskClosable|NSWindowStyleMaskMiniaturizable backing:NSBackingStoreBuffered defer:NO];
    self.window.releasedWhenClosed = NO; self.window.title = @"Codex Quota"; self.window.delegate = self; [self.window center];
    NSView *view = self.window.contentView;
    NSTextField *title = [self label:@"Codex Quota" frame:NSMakeRect(25,385,390,30) size:22]; title.font=[NSFont boldSystemFontOfSize:22]; [view addSubview:title];
    self.account=[self label:@"正在读取当前账号…" frame:NSMakeRect(25,355,390,24) size:13]; [view addSubview:self.account];
    self.value=[self label:@"--" frame:NSMakeRect(25,240,390,80) size:52]; self.value.alignment=NSTextAlignmentCenter; self.value.font=[NSFont boldSystemFontOfSize:52]; [view addSubview:self.value];
    self.detail=[self label:@"正在同步" frame:NSMakeRect(25,205,390,24) size:15]; self.detail.alignment=NSTextAlignmentCenter; [view addSubview:self.detail];
    self.status=[self label:@"" frame:NSMakeRect(25,135,390,55) size:12]; self.status.alignment=NSTextAlignmentCenter; self.status.lineBreakMode=NSLineBreakByWordWrapping; self.status.maximumNumberOfLines=3; [view addSubview:self.status];
    [view addSubview:[self button:@"立即刷新" action:@selector(refresh:) frame:NSMakeRect(20,94,82,32)]];
    [view addSubview:[self button:@"中转余额" action:@selector(showSettings:) frame:NSMakeRect(110,94,86,32)]];
    [view addSubview:[self button:@"飞书通知" action:@selector(showFeishuSettings:) frame:NSMakeRect(204,94,82,32)]];
    self.period=[[NSPopUpButton alloc] initWithFrame:NSMakeRect(294,94,128,32) pullsDown:NO]; [self.period addItemsWithTitles:@[@"自动选择额度",@"5 小时额度",@"每周额度"]]; self.period.autoenablesItems=NO; self.period.target=self; self.period.action=@selector(periodChanged:); [self.period selectItemAtIndex:[[NSUserDefaults standardUserDefaults] integerForKey:@"period"]]; [view addSubview:self.period];
    NSButton *accounts = [NSButton checkboxWithTitle:@"在菜单栏显示 CC Switch 授权中心的 ChatGPT 账号" target:self action:@selector(toggleAccounts:)];
    accounts.frame = NSMakeRect(24,58,394,24);
    accounts.toolTip = @"向 ChatGPT 查询已授权账号的额度。不会切换账号或修改 CC Switch。";
    accounts.state = [NSUserDefaults.standardUserDefaults boolForKey:@"showCCSwitchAccounts"];
    [view addSubview:accounts];
    [view addSubview:[self label:@"每 60 秒自动刷新 · 关闭窗口后继续在菜单栏运行" frame:NSMakeRect(25,25,390,22) size:12]];
}
- (BOOL)windowShouldClose:(NSWindow *)sender { [sender orderOut:nil]; return NO; }
- (void)show:(id)sender { [NSApp activateIgnoringOtherApps:YES]; [self.window makeKeyAndOrderFront:nil]; }
- (void)periodChanged:(id)sender {
    [[NSUserDefaults standardUserDefaults] setInteger:self.period.indexOfSelectedItem forKey:@"period"];
    if (self.quotaWindows.count) [self displayQuota];
    else [self refresh:nil];
}
- (void)chooseQuota:(NSMenuItem *)sender {
    [self.period selectItemAtIndex:sender.tag];
    [self periodChanged:self.period];
}
- (void)displayQuota {
    // The backend orders by remaining quota. Resolve manual selection against
    // the latest snapshot, including when the user switched during a refresh.
    NSInteger choice = [NSUserDefaults.standardUserDefaults integerForKey:@"period"];
    NSMutableArray<NSDictionary *> *ordered = [self.quotaWindows mutableCopy];
    for (NSInteger index = 1; index <= 2; index++) {
        BOOL available = NO;
        for (NSDictionary *window in ordered) {
            if (periodIndex(window) == index) available = YES;
        }
        [self.period itemAtIndex:index].enabled = available;
        if (!available && choice == index) choice = 0;
    }
    [self.period selectItemAtIndex:choice];
    if (choice && ordered.count == 2 && periodIndex(ordered[1]) == choice)
        [ordered exchangeObjectAtIndex:0 withObjectAtIndex:1];

    NSDictionary *current = ordered.firstObject;
    self.value.stringValue = [NSString stringWithFormat:@"%@%%", current[@"remaining"]];
    self.detail.stringValue = [NSString stringWithFormat:@"%@额度 · 重置 %@", current[@"window"], current[@"reset"]];
    self.item.button.title = [@"◉ " stringByAppendingString:self.value.stringValue];
    self.menuDetail.hidden = YES;
    for (NSUInteger i = 0; i < self.quotaItems.count; i++) {
        NSMenuItem *row = self.quotaItems[i];
        row.hidden = i >= ordered.count;
        if (row.hidden) continue;
        NSDictionary *w = ordered[i];
        row.title = [NSString stringWithFormat:@"%@额度  %@%%  ·  重置 %@", w[@"window"], w[@"remaining"], w[@"reset"]];
        row.state = i == 0 ? NSControlStateValueOn : NSControlStateValueOff;
        row.tag = periodIndex(w);
        row.action = row.tag ? @selector(chooseQuota:) : NULL;
    }
}
- (void)clearQuota {
    self.quotaWindows = nil;
    for (NSMenuItem *item in self.period.itemArray) item.enabled = YES;
    for (NSMenuItem *row in self.quotaItems) row.hidden = YES;
    self.menuDetail.hidden = NO;
}
- (NSString *)supportDirectory {
    NSString *base=NSSearchPathForDirectoriesInDomains(NSApplicationSupportDirectory,NSUserDomainMask,YES).firstObject;
    return [base stringByAppendingPathComponent:@"CodexQuotaMonitor"];
}
- (NSDictionary *)readSettings:(NSString *)name {
    NSData *data=[NSData dataWithContentsOfFile:[[self supportDirectory] stringByAppendingPathComponent:name]];
    id object=data ? [NSJSONSerialization JSONObjectWithData:data options:0 error:NULL] : nil;
    return [object isKindOfClass:NSDictionary.class] ? object : @{};
}
- (BOOL)writeSettings:(NSDictionary *)values file:(NSString *)name error:(NSError **)error {
    NSString *directory=[self supportDirectory];
    NSFileManager *fm=NSFileManager.defaultManager;
    NSDictionary *privateDir=@{NSFilePosixPermissions:@0700};
    if (![fm createDirectoryAtPath:directory withIntermediateDirectories:YES attributes:privateDir error:error] ||
        ![fm setAttributes:privateDir ofItemAtPath:directory error:error]) return NO;
    NSData *data=[NSJSONSerialization dataWithJSONObject:values options:0 error:error];
    NSString *path=[directory stringByAppendingPathComponent:name];
    // main sets umask(077) before Cocoa starts, including for atomic replacement files.
    return data && [data writeToFile:path options:NSDataWritingAtomic error:error] &&
           [fm setAttributes:@{NSFilePosixPermissions:@0600} ofItemAtPath:path error:error];
}
- (NSString *)storedSecret {
    return [self readSettings:@"relay-settings.json"][@"secret"] ?: @"";
}
- (void)showSettings:(id)sender {
    if (self.settings) { [NSApp activateIgnoringOtherApps:YES]; [self.settings makeKeyAndOrderFront:nil]; return; }
    NSUserDefaults *defaults=NSUserDefaults.standardUserDefaults;
    self.settings=[[NSWindow alloc] initWithContentRect:NSMakeRect(0,0,480,410) styleMask:NSWindowStyleMaskTitled|NSWindowStyleMaskClosable backing:NSBackingStoreBuffered defer:NO]; self.settings.releasedWhenClosed=NO; self.settings.title=@"中转余额设置"; [self.settings center]; NSView *view=self.settings.contentView;
    self.enabled=[NSButton checkboxWithTitle:@"启用中转站余额查询" target:nil action:nil]; self.enabled.frame=NSMakeRect(22,370,400,24); self.enabled.state=[defaults objectForKey:@"enabled"] ? [defaults boolForKey:@"enabled"] : YES; [view addSubview:self.enabled];
    NSArray *labels=@[@"查询方式",@"Base URL",@"API 密钥 / Access Token",@"New API 用户 ID",@"自定义查询 URL",@"JSON 字段路径",@"备用单位"];
    for (NSInteger i=0;i<labels.count;i++) [view addSubview:[self label:labels[i] frame:NSMakeRect(22,328-i*40,150,24) size:13]];
    self.mode=[[NSPopUpButton alloc] initWithFrame:NSMakeRect(180,326,275,26) pullsDown:NO]; [self.mode addItemsWithTitles:@[@"自动识别",@"New API 令牌",@"Sub2API",@"New API 账户",@"自定义 JSON"]]; [self.mode selectItemAtIndex:[defaults integerForKey:@"mode"]]; [view addSubview:self.mode];
    self.base=[self textField:NSMakeRect(180,286,275,26) placeholder:@"留空使用当前 Codex 配置"]; self.base.stringValue=[defaults stringForKey:@"base"] ?: @""; [view addSubview:self.base];
    self.secret=[[NSSecureTextField alloc] initWithFrame:NSMakeRect(180,246,275,26)]; self.secret.placeholderString=@"留空使用当前 Codex 密钥"; self.secret.stringValue=[self storedSecret]; [view addSubview:self.secret];
    self.userID=[self textField:NSMakeRect(180,206,275,26) placeholder:@"可选"]; self.userID.stringValue=[defaults stringForKey:@"userID"] ?: @""; [view addSubview:self.userID];
    self.endpoint=[self textField:NSMakeRect(180,166,275,26) placeholder:@"自定义模式使用"]; self.endpoint.stringValue=[defaults stringForKey:@"endpoint"] ?: @""; [view addSubview:self.endpoint];
    self.path=[self textField:NSMakeRect(180,126,275,26) placeholder:@"balance"]; self.path.stringValue=[defaults stringForKey:@"path"] ?: @""; [view addSubview:self.path];
    self.unit=[self textField:NSMakeRect(180,86,275,26) placeholder:@"USD"]; self.unit.stringValue=[defaults stringForKey:@"unit"] ?: @""; [view addSubview:self.unit];
    [view addSubview:[self label:@"手填密钥明文保存在本机，仅当前用户可读写。" frame:NSMakeRect(22,30,290,26) size:11]];
    [view addSubview:[self button:@"保存并刷新" action:@selector(saveSettings:) frame:NSMakeRect(315,28,140,32)]];
    [NSApp activateIgnoringOtherApps:YES]; [self.settings makeKeyAndOrderFront:nil];
}
- (void)saveSettings:(id)sender {
    NSError *error=nil;
    if (![self.secret.stringValue isEqualToString:[self storedSecret]] &&
        ![self writeSettings:@{@"secret":self.secret.stringValue} file:@"relay-settings.json" error:&error]) {
        [[NSAlert alertWithError:error] runModal]; return;
    }
    NSUserDefaults *d=NSUserDefaults.standardUserDefaults; [d setBool:self.enabled.state==NSControlStateValueOn forKey:@"enabled"]; [d setInteger:self.mode.indexOfSelectedItem forKey:@"mode"];
    [d setObject:self.base.stringValue forKey:@"base"]; [d setObject:self.userID.stringValue forKey:@"userID"]; [d setObject:self.endpoint.stringValue forKey:@"endpoint"]; [d setObject:self.path.stringValue forKey:@"path"]; [d setObject:self.unit.stringValue forKey:@"unit"]; [self.settings close]; [self refresh:nil];
}
#include "FeishuBridge.inc"
- (void)updateFeishuStatus {
    NSDictionary *last=[self readSettings:@"notify-status.json"];
    NSString *info=last[@"message"];
    self.feishuStatus.stringValue=info.length ? [NSString stringWithFormat:@"上次自动通知  %@  %@", last[@"time"] ?: @"",info] :
        @"卡片支持标题、表格和代码块。";
}
- (void)showFeishuSettings:(id)sender {
    if (self.feishuSettings) { [self updateFeishuStatus]; [NSApp activateIgnoringOtherApps:YES]; [self.feishuSettings makeKeyAndOrderFront:nil]; return; }
    self.feishuSettings=[[NSWindow alloc] initWithContentRect:NSMakeRect(0,0,470,282) styleMask:NSWindowStyleMaskTitled|NSWindowStyleMaskClosable backing:NSBackingStoreBuffered defer:NO];
    self.feishuSettings.releasedWhenClosed=NO; self.feishuSettings.title=@"飞书任务通知"; [self.feishuSettings center]; NSView *view=self.feishuSettings.contentView;
    [view addSubview:[self label:@"任务结束后，将最后回复作为一张飞书卡片发送" frame:NSMakeRect(22,236,425,24) size:14]];
    NSDictionary *settings=[self readSettings:@"feishu-settings.json"];
    [view addSubview:[self label:@"机器人 Webhook" frame:NSMakeRect(22,198,125,24) size:13]];
    self.webhook=[[NSSecureTextField alloc] initWithFrame:NSMakeRect(150,196,295,28)]; self.webhook.placeholderString=@"https://open.feishu.cn/open-apis/bot/v2/hook/…"; self.webhook.stringValue=settings[@"webhook"] ?: @""; self.webhook.menu=[self textEditingMenu]; [view addSubview:self.webhook];
    [view addSubview:[self label:@"Webhook 明文保存在本机，仅当前用户可读写。无需钥匙串密码。" frame:NSMakeRect(22,167,430,20) size:12]];
    self.feishuStatus=[self label:@"" frame:NSMakeRect(22,128,425,36) size:12]; self.feishuStatus.lineBreakMode=NSLineBreakByWordWrapping; self.feishuStatus.maximumNumberOfLines=2; [view addSubview:self.feishuStatus]; [self updateFeishuStatus];
    [view addSubview:[self button:@"保存并启用" action:@selector(saveFeishuSettings:) frame:NSMakeRect(180,90,120,32)]];
    [view addSubview:[self button:@"发送测试" action:@selector(testFeishu:) frame:NSMakeRect(315,90,130,32)]];
    NSArray *titles=@[@"群通知发图…",@"私聊发图…",@"私聊发文件…"];
    for (NSInteger i=0;i<3;i++) {
        NSButton *button=[self button:titles[i] action:@selector(sendAttachment:) frame:NSMakeRect(18+i*146,25,138,34)];
        button.tag=i; [view addSubview:button];
    }
    [NSApp activateIgnoringOtherApps:YES]; [self.feishuSettings makeKeyAndOrderFront:nil];
}
- (void)sendAttachment:(NSButton *)sender {
    NSOpenPanel *panel=[NSOpenPanel openPanel];
    panel.prompt=sender.tag==0 ? @"发送到已保存的群" : @"发送到配对私聊";
    panel.message=sender.tag==0 ? @"图片将发送到已保存的群 Webhook，群成员均可查看。" : @"仅发送到已配对的飞书账号。";
    if (sender.tag!=2) panel.allowedFileTypes=@[@"png",@"jpg",@"jpeg",@"gif",@"webp"];
    [panel beginSheetModalForWindow:self.feishuSettings completionHandler:^(NSModalResponse r){
        if (r!=NSModalResponseOK) return;
        sender.enabled=NO; self.feishuStatus.stringValue=@"正在发送附件…";
        NSTask *task=[NSTask new]; task.executableURL=[NSURL fileURLWithPath:@"/usr/bin/python3"];
        task.arguments=@[[self hookScriptPath],@"--attachment",@[@"group-image",@"private-image",@"private-file"][sender.tag],panel.URL.path];
        NSPipe *output=[NSPipe pipe]; task.standardError=output;
        dispatch_async(dispatch_get_global_queue(QOS_CLASS_UTILITY,0), ^{
            NSString *msg=@"附件组件启动失败。";
            if ([task launchAndReturnError:NULL]) {
                NSData *data=[output.fileHandleForReading readDataToEndOfFile]; [task waitUntilExit];
                msg=task.terminationStatus==0 ? @"飞书已确认收到附件。" : [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
            }
            dispatch_async(dispatch_get_main_queue(),^{ sender.enabled=YES; self.feishuStatus.stringValue=msg ?: @"发送失败。"; });
        });
    }];
}
- (NSString *)hookScriptPath { return [NSBundle.mainBundle pathForResource:@"codex_quota_monitor" ofType:@"py"]; }
- (void)saveFeishuSettings:(NSButton *)sender { [self runNotification:sender test:NO]; }
- (void)testFeishu:(NSButton *)sender { [self runNotification:sender test:YES]; }
- (void)runNotification:(NSButton *)sender test:(BOOL)test {
    NSCharacterSet *spaces=NSCharacterSet.whitespaceAndNewlineCharacterSet;
    NSString *webhook=[self.webhook.stringValue stringByTrimmingCharactersInSet:spaces];
    NSData *settings=[NSJSONSerialization dataWithJSONObject:@{@"webhook":webhook} options:0 error:NULL];
    if (!settings || settings.length>4096 || !webhook.length) {
        self.feishuStatus.stringValue=@"请填写有效的飞书机器人 Webhook。"; return;
    }
    sender.enabled=NO;
    self.feishuStatus.stringValue=test ? @"正在发送测试消息…" : @"正在保存…";
    NSTask *task=[NSTask new]; task.executableURL=[NSURL fileURLWithPath:@"/usr/bin/python3"];
    task.arguments=@[[self hookScriptPath], test ? @"--test-settings" : @"--save-settings"];
    NSPipe *input=[NSPipe pipe], *output=[NSPipe pipe];
    task.standardInput=input; task.standardOutput=output; task.standardError=output;
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_UTILITY,0), ^{
        NSError *error=nil;
        NSString *message=nil;
        if ([task launchAndReturnError:&error]) {
            [input.fileHandleForWriting writeData:settings error:&error];
            [input.fileHandleForWriting closeFile];
            NSData *data=[output.fileHandleForReading readDataToEndOfFile]; [task waitUntilExit];
            if (task.terminationStatus!=0) {
                message=[[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
                if (!message.length) message=@"通知脚本运行失败。";
            }
        }
        dispatch_async(dispatch_get_main_queue(), ^{
            sender.enabled=YES;
            self.feishuStatus.stringValue=error.localizedDescription ?: message ?:
                (test ? @"飞书已确认收到测试消息。" : @"已保存并启用自动通知。可点击“发送测试”验证。");
        });
    });
}
- (NSMenuItem *)accountRow:(NSDictionary *)account {
    NSArray *windows = [account[@"windows"] sortedArrayUsingComparator:^NSComparisonResult(NSDictionary *a, NSDictionary *b) {
        return [a[@"minutes"] compare:b[@"minutes"]];
    }];
    CGFloat height = 34 + 21 * MAX(1, windows.count);
    NSView *view = [[NSView alloc] initWithFrame:NSMakeRect(0, 0, 366, height)];
    NSMutableArray *badges = [NSMutableArray array];
    if ([account[@"plan"] length]) [badges addObject:[account[@"plan"] capitalizedString]];
    if ([account[@"current"] boolValue]) [badges addObject:@"当前"];
    if ([account[@"default"] boolValue]) [badges addObject:@"默认"];
    NSString *caption = [badges componentsJoinedByString:@" · "];
    NSTextField *badge = [self label:caption frame:NSMakeRect(226,height-25,122,18) size:11];
    badge.textColor = [account[@"current"] boolValue] ? NSColor.controlAccentColor : NSColor.secondaryLabelColor;
    badge.alignment = NSTextAlignmentRight;
    [view addSubview:badge];
    CGFloat badgeWidth = MIN(122, ceil(badge.intrinsicContentSize.width));
    NSTextField *email = [self label:account[@"email"] frame:NSMakeRect(20,height-25,320-badgeWidth,19) size:13];
    email.font = [NSFont systemFontOfSize:13 weight:NSFontWeightSemibold];
    email.lineBreakMode = NSLineBreakByTruncatingMiddle;
    email.toolTip = account[@"email"];
    [view addSubview:email];

    NSMutableArray *summary = [NSMutableArray arrayWithObjects:account[@"email"], caption, nil];
    CGFloat y = height-47;
    for (NSDictionary *window in windows) {
        NSString *name = window[@"window"];
        NSString *percent = [NSString stringWithFormat:@"%@%%", window[@"remaining"]];
        NSString *date = window[@"reset"];
        if (date.length == 16) date = [date substringFromIndex:5];
        NSString *reset = [@"重置 " stringByAppendingString:date];
        [view addSubview:[self label:name frame:NSMakeRect(20,y,54,18) size:12]];
        NSProgressIndicator *bar = [[NSProgressIndicator alloc] initWithFrame:NSMakeRect(78,y+3,88,12)];
        bar.style = NSProgressIndicatorStyleBar;
        bar.controlSize = NSControlSizeSmall;
        bar.indeterminate = NO;
        bar.maxValue = 100;
        bar.doubleValue = [window[@"remaining"] doubleValue];
        [view addSubview:bar];
        NSTextField *value = [self label:percent frame:NSMakeRect(169,y,44,18) size:12];
        value.font = [NSFont monospacedDigitSystemFontOfSize:12 weight:NSFontWeightMedium];
        value.alignment = NSTextAlignmentRight;
        [view addSubview:value];
        NSTextField *time = [self label:reset frame:NSMakeRect(217,y,131,18) size:12];
        time.alignment = NSTextAlignmentRight;
        time.textColor = NSColor.secondaryLabelColor;
        [view addSubview:time];
        [summary addObject:[NSString stringWithFormat:@"%@ %@ %@", name, percent, reset]];
        y -= 21;
    }
    if (!windows.count) {
        NSString *message = account[@"error"] ?: @"暂无可用额度";
        NSTextField *status = [self label:message frame:NSMakeRect(20,y,328,18) size:12];
        status.textColor = NSColor.secondaryLabelColor;
        [view addSubview:status];
        [summary addObject:message];
    }
    NSMenuItem *row = [[NSMenuItem alloc] initWithTitle:[summary componentsJoinedByString:@"  "] action:NULL keyEquivalent:@""];
    row.view = view;
    row.accessibilityLabel = row.title;
    return row;
}

- (void)renderAccounts:(NSDictionary *)result {
    NSMenu *menu = self.accountAnchor.menu;
    for (NSMenuItem *row in self.accountRows) [menu removeItem:row];
    self.accountRows = nil;
    if (!result) return;

    NSArray *accounts = result[@"accounts"];
    NSMutableArray *rows = [NSMutableArray arrayWithObject:NSMenuItem.separatorItem];
    NSString *title = accounts.count ? [NSString stringWithFormat:@"CC Switch · ChatGPT  (%lu)", (unsigned long)accounts.count] : result[@"message"];
    [rows addObject:[[NSMenuItem alloc] initWithTitle:title action:NULL keyEquivalent:@""]];
    for (NSDictionary *account in accounts) [rows addObject:[self accountRow:account]];
    NSInteger index = [menu indexOfItem:self.accountAnchor];
    for (NSMenuItem *row in rows) [menu insertItem:row atIndex:index++];
    self.accountRows = rows;
}

- (void)toggleAccounts:(NSButton *)sender {
    BOOL enabled = sender.state == NSControlStateValueOn;
    [NSUserDefaults.standardUserDefaults setBool:enabled forKey:@"showCCSwitchAccounts"];
    if (enabled) {
        [self renderAccounts:@{@"message":@"正在读取 CC Switch 账号…"}];
        [self refresh:nil];
    } else {
        self.accountGeneration++;
        [self renderAccounts:nil];
    }
}

- (void)refreshAccounts:(NSDictionary *)active {
    if (![NSUserDefaults.standardUserDefaults boolForKey:@"showCCSwitchAccounts"]) return;
    NSUInteger generation = ++self.accountGeneration;
    if (!self.accountRows.count) [self renderAccounts:@{@"message":@"正在读取 CC Switch 账号…"}];
    // Only the current account's display data goes to the separate CC Switch reader.
    NSDictionary *snapshot = active[@"windows"] ? @{@"email":active[@"email"], @"plan":active[@"plan"], @"windows":active[@"windows"]} : @{};
    NSData *input = [NSJSONSerialization dataWithJSONObject:snapshot options:0 error:NULL];
    NSString *script = [self hookScriptPath];
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_UTILITY,0), ^{
        NSTask *task = [NSTask new];
        task.executableURL = [NSURL fileURLWithPath:@"/usr/bin/python3"];
        task.arguments = @[script, @"--cc-accounts"];
        NSPipe *source = [NSPipe pipe], *output = [NSPipe pipe];
        task.standardInput = source;
        task.standardOutput = output;
        task.standardError = NSFileHandle.fileHandleWithNullDevice;
        NSDictionary *result = nil;
        if ([task launchAndReturnError:NULL]) {
            [source.fileHandleForWriting writeData:input error:NULL];
            [source.fileHandleForWriting closeFile];
            NSData *data = [output.fileHandleForReading readDataToEndOfFile];
            [task waitUntilExit];
            result = [NSJSONSerialization JSONObjectWithData:data options:0 error:NULL];
        }
        dispatch_async(dispatch_get_main_queue(), ^{
            if (generation == self.accountGeneration)
                [self renderAccounts:result ?: @{@"message":@"CC Switch 账号暂不可用"}];
        });
    });
}

- (void)refresh:(id)sender {
    if (self.busy) return; self.busy=YES; self.status.stringValue=@"正在刷新…";
    NSUserDefaults *d=NSUserDefaults.standardUserDefaults; NSArray *modes=@[@"auto",@"token",@"sub2api",@"newapi",@"custom"];
    NSMutableDictionary *env=[NSProcessInfo.processInfo.environment mutableCopy];
    env[@"QUOTA_RELAY_ENABLED"]=([d objectForKey:@"enabled"] && ![d boolForKey:@"enabled"]) ? @"0" : @"1";
    NSInteger mode=[d integerForKey:@"mode"]; env[@"QUOTA_MODE"]=modes[MAX(0,MIN(4,mode))]; env[@"QUOTA_WINDOW"]=@"auto";
    env[@"QUOTA_BASE_URL"]=[d stringForKey:@"base"] ?: @""; env[@"QUOTA_SECRET"]=[self storedSecret]; env[@"QUOTA_USER_ID"]=[d stringForKey:@"userID"] ?: @""; env[@"QUOTA_ENDPOINT"]=[d stringForKey:@"endpoint"] ?: @""; env[@"QUOTA_JSON_PATH"]=[d stringForKey:@"path"] ?: @""; env[@"QUOTA_UNIT"]=[d stringForKey:@"unit"] ?: @"";
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_UTILITY,0), ^{
        NSTask *task=[NSTask new]; task.executableURL=[NSURL fileURLWithPath:@"/usr/bin/python3"]; task.arguments=@[[NSBundle.mainBundle pathForResource:@"codex_quota_monitor" ofType:@"py"]]; task.environment=env;
        NSPipe *pipe=[NSPipe pipe]; task.standardOutput=pipe; task.standardError=[NSPipe pipe]; NSError *error=nil; NSDictionary *result=nil;
        if ([task launchAndReturnError:&error]) { NSData *data=[[pipe fileHandleForReading] readDataToEndOfFile]; [task waitUntilExit]; result=[NSJSONSerialization JSONObjectWithData:data options:0 error:&error]; }
        dispatch_async(dispatch_get_main_queue(), ^{
            NSString *failure=result[@"error"] ?: error.localizedDescription;
            if (failure || !result) { [self clearQuota]; self.account.stringValue=@"暂时无法获取额度或余额"; self.item.button.title=@"◉ !"; self.value.stringValue=@"--"; self.detail.stringValue=@"查询失败"; self.status.stringValue=failure ?: @"无法读取额度"; self.menuDetail.title=self.status.stringValue; }
            else {
                self.account.stringValue=[NSString stringWithFormat:@"%@ · %@",result[@"email"] ?: @"", result[@"plan"] ?: @""];
                if (result[@"balance"]) {
                    [self clearQuota];
                    double amount=[result[@"balance"] doubleValue]; NSString *formatted = amount>999 ? @"充足" : amount < -999 ? @"欠费" : fabs(amount)>=100 ? [NSString stringWithFormat:@"%.0f",amount] : fabs(amount)>=10 ? [NSString stringWithFormat:@"%.1f",amount] : [NSString stringWithFormat:@"%.2f",amount];
                    self.value.stringValue=formatted; self.detail.stringValue=[NSString stringWithFormat:@"%@ 余额",result[@"unit"]]; self.item.button.title=[@"◉ " stringByAppendingString:formatted]; self.menuDetail.title=[NSString stringWithFormat:@"余额 %.6g %@",amount,result[@"unit"]];
                } else {
                    self.quotaWindows = result[@"windows"];
                    [self displayQuota];
                }
                self.status.stringValue=[@"更新于 " stringByAppendingString:[NSDateFormatter localizedStringFromDate:NSDate.date dateStyle:NSDateFormatterNoStyle timeStyle:NSDateFormatterMediumStyle]];
            }
            self.busy=NO;
            [self refreshAccounts:result];
        });
    });
}
@end
int main(void) {
    umask(0077);
    @autoreleasepool {
        NSApplication *app=NSApplication.sharedApplication;
        [app setActivationPolicy:NSApplicationActivationPolicyAccessory];
        Monitor *delegate=[Monitor new]; app.delegate=delegate; [app run];
    }
    return 0;
}
