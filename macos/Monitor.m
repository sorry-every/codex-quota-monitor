#import <Cocoa/Cocoa.h>
#import <Security/Security.h>

@interface Monitor : NSObject <NSApplicationDelegate, NSWindowDelegate>
@property NSStatusItem *item;
@property NSWindow *window;
@property NSWindow *settings;
@property NSWindow *feishuSettings;
@property NSTextField *account, *value, *detail, *status, *base, *endpoint, *path, *unit, *userID, *feishuStatus, *deviceName;
@property NSSecureTextField *secret;
@property NSSecureTextField *webhook;
@property NSPopUpButton *mode, *period;
@property NSButton *enabled;
@property NSMenuItem *menuDetail;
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
    self.item = [[NSStatusBar systemStatusBar] statusItemWithLength:NSVariableStatusItemLength]; self.item.button.title = @"◉ --";
    NSMenu *menu = [NSMenu new];
    NSMenuItem *open = [[NSMenuItem alloc] initWithTitle:@"打开主窗口" action:@selector(show:) keyEquivalent:@""]; open.target = self; [menu addItem:open];
    self.menuDetail = [[NSMenuItem alloc] initWithTitle:@"正在读取…" action:nil keyEquivalent:@""]; [menu addItem:self.menuDetail]; [menu addItem:[NSMenuItem separatorItem]];
    NSMenuItem *refresh = [[NSMenuItem alloc] initWithTitle:@"立即刷新" action:@selector(refresh:) keyEquivalent:@"r"]; refresh.target=self; [menu addItem:refresh];
    NSMenuItem *settings = [[NSMenuItem alloc] initWithTitle:@"中转余额设置" action:@selector(showSettings:) keyEquivalent:@""]; settings.target=self; [menu addItem:settings];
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
    [view addSubview:[self button:@"立即刷新" action:@selector(refresh:) frame:NSMakeRect(20,75,82,32)]];
    [view addSubview:[self button:@"中转余额" action:@selector(showSettings:) frame:NSMakeRect(110,75,86,32)]];
    [view addSubview:[self button:@"飞书通知" action:@selector(showFeishuSettings:) frame:NSMakeRect(204,75,82,32)]];
    self.period=[[NSPopUpButton alloc] initWithFrame:NSMakeRect(294,75,128,32) pullsDown:NO]; [self.period addItemsWithTitles:@[@"自动选择额度",@"5 小时额度",@"每周额度"]]; self.period.target=self; self.period.action=@selector(periodChanged:); [self.period selectItemAtIndex:[[NSUserDefaults standardUserDefaults] integerForKey:@"period"]]; [view addSubview:self.period];
    [view addSubview:[self label:@"每 60 秒自动刷新 · 关闭窗口后继续在菜单栏运行" frame:NSMakeRect(25,25,390,22) size:12]];
}
- (BOOL)windowShouldClose:(NSWindow *)sender { [sender orderOut:nil]; return NO; }
- (void)show:(id)sender { [NSApp activateIgnoringOtherApps:YES]; [self.window makeKeyAndOrderFront:nil]; }
- (void)periodChanged:(id)sender { [[NSUserDefaults standardUserDefaults] setInteger:self.period.indexOfSelectedItem forKey:@"period"]; [self refresh:nil]; }
- (NSString *)storedSecret {
    NSDictionary *query=@{(__bridge id)kSecClass:(__bridge id)kSecClassGenericPassword, (__bridge id)kSecAttrService:@"com.sorry-every.codex-quota-monitor", (__bridge id)kSecAttrAccount:@"relay", (__bridge id)kSecUseAuthenticationUI:(__bridge id)kSecUseAuthenticationUIFail, (__bridge id)kSecReturnData:@YES};
    CFTypeRef result=NULL; if (SecItemCopyMatching((__bridge CFDictionaryRef)query,&result)!=errSecSuccess) return @"";
    NSData *data=CFBridgingRelease(result); return [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding] ?: @"";
}
- (void)saveSecret:(NSString *)secret {
    NSDictionary *query=@{(__bridge id)kSecClass:(__bridge id)kSecClassGenericPassword, (__bridge id)kSecAttrService:@"com.sorry-every.codex-quota-monitor", (__bridge id)kSecAttrAccount:@"relay"};
    NSData *data=[secret dataUsingEncoding:NSUTF8StringEncoding];
    OSStatus status=SecItemUpdate((__bridge CFDictionaryRef)query, (__bridge CFDictionaryRef)@{(__bridge id)kSecValueData:data});
    if (status==errSecItemNotFound && secret.length) { NSMutableDictionary *item=[query mutableCopy]; item[(__bridge id)kSecValueData]=data; SecItemAdd((__bridge CFDictionaryRef)item,NULL); }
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
    [view addSubview:[self button:@"保存并刷新" action:@selector(saveSettings:) frame:NSMakeRect(315,28,140,32)]];
    [NSApp activateIgnoringOtherApps:YES]; [self.settings makeKeyAndOrderFront:nil];
}
- (void)saveSettings:(id)sender {
    NSUserDefaults *d=NSUserDefaults.standardUserDefaults; [d setBool:self.enabled.state==NSControlStateValueOn forKey:@"enabled"]; [d setInteger:self.mode.indexOfSelectedItem forKey:@"mode"];
    [d setObject:self.base.stringValue forKey:@"base"]; [d setObject:self.userID.stringValue forKey:@"userID"]; [d setObject:self.endpoint.stringValue forKey:@"endpoint"]; [d setObject:self.path.stringValue forKey:@"path"]; [d setObject:self.unit.stringValue forKey:@"unit"]; [self saveSecret:self.secret.stringValue]; [self.settings close]; [self refresh:nil];
}
- (NSString *)feishuWebhook {
    NSDictionary *query=@{(__bridge id)kSecClass:(__bridge id)kSecClassGenericPassword, (__bridge id)kSecAttrService:@"com.sorry-every.codex-quota-monitor.feishu", (__bridge id)kSecAttrAccount:@"webhook", (__bridge id)kSecUseAuthenticationUI:(__bridge id)kSecUseAuthenticationUIFail, (__bridge id)kSecReturnData:@YES};
    CFTypeRef result=NULL; if (SecItemCopyMatching((__bridge CFDictionaryRef)query,&result)!=errSecSuccess) return @"";
    NSData *data=CFBridgingRelease(result); return [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding] ?: @"";
}
- (void)saveFeishuWebhook:(NSString *)webhook {
    NSDictionary *query=@{(__bridge id)kSecClass:(__bridge id)kSecClassGenericPassword, (__bridge id)kSecAttrService:@"com.sorry-every.codex-quota-monitor.feishu", (__bridge id)kSecAttrAccount:@"webhook"};
    NSData *data=[webhook dataUsingEncoding:NSUTF8StringEncoding];
    OSStatus status=SecItemUpdate((__bridge CFDictionaryRef)query, (__bridge CFDictionaryRef)@{(__bridge id)kSecValueData:data});
    if (status==errSecItemNotFound && webhook.length) { NSMutableDictionary *item=[query mutableCopy]; item[(__bridge id)kSecValueData]=data; SecItemAdd((__bridge CFDictionaryRef)item,NULL); }
}
- (void)showFeishuSettings:(id)sender {
    if (self.feishuSettings) { [NSApp activateIgnoringOtherApps:YES]; [self.feishuSettings makeKeyAndOrderFront:nil]; return; }
    self.feishuSettings=[[NSWindow alloc] initWithContentRect:NSMakeRect(0,0,470,260) styleMask:NSWindowStyleMaskTitled|NSWindowStyleMaskClosable backing:NSBackingStoreBuffered defer:NO];
    self.feishuSettings.releasedWhenClosed=NO; self.feishuSettings.title=@"飞书任务通知"; [self.feishuSettings center]; NSView *view=self.feishuSettings.contentView;
    [view addSubview:[self label:@"Codex 任务完成或失败后发送飞书通知" frame:NSMakeRect(22,214,425,24) size:14]];
    [view addSubview:[self label:@"飞书消息设备名" frame:NSMakeRect(22,176,125,24) size:13]];
    self.deviceName=[[NSTextField alloc] initWithFrame:NSMakeRect(150,174,295,28)]; self.deviceName.placeholderString=@"例如：工作 MacBook"; self.deviceName.stringValue=[[NSUserDefaults standardUserDefaults] stringForKey:@"feishuDeviceName"] ?: @""; self.deviceName.menu=[self textEditingMenu]; [view addSubview:self.deviceName];
    [view addSubview:[self label:@"机器人 Webhook" frame:NSMakeRect(22,136,125,24) size:13]];
    self.webhook=[[NSSecureTextField alloc] initWithFrame:NSMakeRect(150,134,295,28)]; self.webhook.placeholderString=@"https://open.feishu.cn/open-apis/bot/v2/hook/…"; self.webhook.stringValue=[self feishuWebhook]; self.webhook.menu=[self textEditingMenu]; [view addSubview:self.webhook];
    self.feishuStatus=[self label:@"通知正文格式为【设备名】+【最后回复内容】。Webhook 由 macOS 钥匙串保存。" frame:NSMakeRect(22,84,425,32) size:11]; self.feishuStatus.lineBreakMode=NSLineBreakByWordWrapping; self.feishuStatus.maximumNumberOfLines=2; [view addSubview:self.feishuStatus];
    [view addSubview:[self button:@"保存并启用" action:@selector(saveFeishuSettings:) frame:NSMakeRect(180,28,120,32)]];
    [view addSubview:[self button:@"发送测试" action:@selector(testFeishu:) frame:NSMakeRect(315,28,130,32)]];
    [NSApp activateIgnoringOtherApps:YES]; [self.feishuSettings makeKeyAndOrderFront:nil];
}
- (NSString *)hookScriptPath { return [NSBundle.mainBundle pathForResource:@"codex_quota_monitor" ofType:@"py"]; }
- (BOOL)runHookCommand:(NSArray *)arguments testMode:(BOOL)test error:(NSString **)errorText {
    NSTask *task=[NSTask new]; task.executableURL=[NSURL fileURLWithPath:@"/usr/bin/python3"]; task.arguments=[@[[self hookScriptPath]] arrayByAddingObjectsFromArray:arguments];
    NSMutableDictionary *environment=[NSProcessInfo.processInfo.environment mutableCopy];
    if (test) { NSDictionary *event=@{@"type":@"agent-turn-complete",@"turn-id":@"codex-quota-monitor-test",@"input-messages":@[@"Codex Quota Monitor 通知链路测试"],@"last-assistant-message":@"飞书任务通知测试成功。"}; NSData *eventData=[NSJSONSerialization dataWithJSONObject:event options:NSJSONWritingFragmentsAllowed error:nil]; environment[@"CODEX_QUOTA_TEST_MODE"]=@"1"; environment[@"CODEX_QUOTA_TEST_EVENT"]=[[NSString alloc] initWithData:eventData encoding:NSUTF8StringEncoding]; environment[@"CODEX_QUOTA_TEST_WEBHOOK"]=[self.webhook.stringValue stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet]; environment[@"CODEX_QUOTA_DEVICE_NAME"]=[self.deviceName.stringValue stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet]; }
    task.environment=environment; NSPipe *output=[NSPipe pipe]; task.standardOutput=output; task.standardError=output; NSError *launchError=nil;
    if (![task launchAndReturnError:&launchError]) { if (errorText) *errorText=launchError.localizedDescription; return NO; }
    NSData *data=[[output fileHandleForReading] readDataToEndOfFile]; [task waitUntilExit];
    if (task.terminationStatus!=0) { if (errorText) *errorText=[[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding] ?: @"通知脚本运行失败"; return NO; }
    return YES;
}
- (void)saveFeishuSettings:(id)sender {
    NSString *webhook=[self.webhook.stringValue stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    if (![webhook hasPrefix:@"https://"] || ![webhook containsString:@"/open-apis/bot/"]) { self.feishuStatus.stringValue=@"请填写有效的飞书自定义机器人 HTTPS Webhook。"; return; }
    NSString *device=[self.deviceName.stringValue stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    [[NSUserDefaults standardUserDefaults] setObject:device forKey:@"feishuDeviceName"];
    NSArray *supportPaths=NSSearchPathForDirectoriesInDomains(NSApplicationSupportDirectory,NSUserDomainMask,YES); NSString *support=[[supportPaths firstObject] stringByAppendingPathComponent:@"CodexQuotaMonitor"];
    [[NSFileManager defaultManager] createDirectoryAtPath:support withIntermediateDirectories:YES attributes:@{NSFilePosixPermissions:@0700} error:nil];
    NSData *settingsData=[NSJSONSerialization dataWithJSONObject:@{@"device_name":device} options:NSJSONWritingPrettyPrinted error:nil];
    [settingsData writeToFile:[support stringByAppendingPathComponent:@"feishu-settings.json"] options:NSDataWritingAtomic error:nil];
    [self saveFeishuWebhook:webhook]; NSString *error=nil;
    if (![self runHookCommand:@[@"--install-hook"] testMode:NO error:&error]) { self.feishuStatus.stringValue=[@"启用失败：" stringByAppendingString:error ?: @"未知错误"]; return; }
    self.feishuStatus.stringValue=@"已启用。Codex 任务完成或失败时会发送通知。配置备份已保存在 config.toml.bak-*。";
    NSAlert *alert=[NSAlert new]; alert.messageText=@"飞书通知已启用"; alert.informativeText=@"Codex notify 已更新。新任务完成或失败后会发送到配置的飞书机器人。"; [alert addButtonWithTitle:@"好"]; [alert runModal];
}
- (void)testFeishu:(id)sender {
    NSString *webhook=[self.webhook.stringValue stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    if (![webhook hasPrefix:@"https://"] || ![webhook containsString:@"/open-apis/bot/"]) { self.feishuStatus.stringValue=@"请先填写有效的飞书机器人 Webhook。"; return; }
    [self saveFeishuWebhook:webhook]; NSString *error=nil;
    if (![self runHookCommand:@[@"--hook"] testMode:YES error:&error]) { self.feishuStatus.stringValue=[@"测试失败：" stringByAppendingString:error ?: @"未知错误"]; return; }
    self.feishuStatus.stringValue=@"测试消息已发送，请检查飞书群。";
}
- (void)refresh:(id)sender {
    if (self.busy) return; self.busy=YES; self.status.stringValue=@"正在刷新…";
    NSUserDefaults *d=NSUserDefaults.standardUserDefaults; NSArray *modes=@[@"auto",@"token",@"sub2api",@"newapi",@"custom"]; NSArray *periods=@[@"auto",@"fiveHour",@"weekly"];
    NSMutableDictionary *env=[NSProcessInfo.processInfo.environment mutableCopy];
    env[@"QUOTA_RELAY_ENABLED"]=([d objectForKey:@"enabled"] && ![d boolForKey:@"enabled"]) ? @"0" : @"1";
    NSInteger mode=[d integerForKey:@"mode"], period=[d integerForKey:@"period"]; env[@"QUOTA_MODE"]=modes[MAX(0,MIN(4,mode))]; env[@"QUOTA_WINDOW"]=periods[MAX(0,MIN(2,period))];
    env[@"QUOTA_BASE_URL"]=[d stringForKey:@"base"] ?: @""; env[@"QUOTA_SECRET"]=[self storedSecret]; env[@"QUOTA_USER_ID"]=[d stringForKey:@"userID"] ?: @""; env[@"QUOTA_ENDPOINT"]=[d stringForKey:@"endpoint"] ?: @""; env[@"QUOTA_JSON_PATH"]=[d stringForKey:@"path"] ?: @""; env[@"QUOTA_UNIT"]=[d stringForKey:@"unit"] ?: @"";
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_UTILITY,0), ^{
        NSTask *task=[NSTask new]; task.executableURL=[NSURL fileURLWithPath:@"/usr/bin/python3"]; task.arguments=@[[NSBundle.mainBundle pathForResource:@"codex_quota_monitor" ofType:@"py"]]; task.environment=env;
        NSPipe *pipe=[NSPipe pipe]; task.standardOutput=pipe; task.standardError=[NSPipe pipe]; NSError *error=nil; NSDictionary *result=nil;
        if ([task launchAndReturnError:&error]) { NSData *data=[[pipe fileHandleForReading] readDataToEndOfFile]; [task waitUntilExit]; result=[NSJSONSerialization JSONObjectWithData:data options:0 error:&error]; }
        dispatch_async(dispatch_get_main_queue(), ^{
            NSString *failure=result[@"error"] ?: error.localizedDescription;
            if (failure || !result) { self.item.button.title=@"◉ !"; self.value.stringValue=@"--"; self.detail.stringValue=@"查询失败"; self.status.stringValue=failure ?: @"无法读取额度"; self.menuDetail.title=self.status.stringValue; }
            else {
                self.account.stringValue=[NSString stringWithFormat:@"%@ · %@",result[@"email"] ?: @"", result[@"plan"] ?: @""];
                if (result[@"balance"]) {
                    double amount=[result[@"balance"] doubleValue]; NSString *formatted = amount>999 ? @"充足" : amount < -999 ? @"欠费" : fabs(amount)>=100 ? [NSString stringWithFormat:@"%.0f",amount] : fabs(amount)>=10 ? [NSString stringWithFormat:@"%.1f",amount] : [NSString stringWithFormat:@"%.2f",amount];
                    self.value.stringValue=formatted; self.detail.stringValue=[NSString stringWithFormat:@"%@ 余额",result[@"unit"]]; self.item.button.title=[@"◉ " stringByAppendingString:formatted]; self.menuDetail.title=[NSString stringWithFormat:@"余额 %.6g %@",amount,result[@"unit"]];
                } else { self.value.stringValue=[NSString stringWithFormat:@"%@%%",result[@"remaining"]]; self.detail.stringValue=[NSString stringWithFormat:@"%@额度 · 重置 %@",result[@"window"],result[@"reset"]]; self.item.button.title=[@"◉ " stringByAppendingString:self.value.stringValue]; self.menuDetail.title=self.detail.stringValue; }
                self.status.stringValue=[@"更新于 " stringByAppendingString:[NSDateFormatter localizedStringFromDate:NSDate.date dateStyle:NSDateFormatterNoStyle timeStyle:NSDateFormatterMediumStyle]];
            }
            self.busy=NO;
        });
    });
}
@end
int main(int argc, const char *argv[]) { @autoreleasepool { if (argc > 1 && strcmp(argv[1], "--read-feishu") == 0) { Monitor *reader=[Monitor new]; NSString *webhook=[reader feishuWebhook]; if (webhook.length) { printf("%s", webhook.UTF8String); return 0; } return 1; } NSApplication *app=NSApplication.sharedApplication; [app setActivationPolicy:NSApplicationActivationPolicyAccessory]; Monitor *delegate=[Monitor new]; app.delegate=delegate; [app run]; } return 0; }
