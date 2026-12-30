// Included by Monitor.m so the bridge follows the menu-bar app's lifetime.
- (void)showBridge:(id)sender {
    if (!self.bridgeWindow) {
        NSDictionary *d=[self readSettings:@"bridge.json"];
        self.bridgeWindow=[[NSWindow alloc] initWithContentRect:NSMakeRect(0,0,548,402)
            styleMask:NSWindowStyleMaskTitled|NSWindowStyleMaskClosable backing:NSBackingStoreBuffered defer:NO];
        self.bridgeWindow.releasedWhenClosed=NO;
        self.bridgeWindow.title=@"飞书私聊";
        [self.bridgeWindow center];
        NSView *view=self.bridgeWindow.contentView;
        NSTextField *title=[self label:@"连接飞书应用机器人" frame:NSMakeRect(24,348,470,28) size:18];
        title.font=[NSFont boldSystemFontOfSize:18]; [view addSubview:title];
        [view addSubview:[self label:@"仅接受已配对账号的私聊。应用密钥保存在本机当前用户目录。" frame:NSMakeRect(24,320,504,22) size:12]];
        self.bridgeID=[self textField:NSMakeRect(130,278,390,26) placeholder:@"cli_…"];
        self.bridgeKey=[[NSSecureTextField alloc] initWithFrame:NSMakeRect(130,240,390,26)];
        self.bridgeKey.placeholderString=@"自建应用的 App Secret";
        self.bridgeProject=[self textField:NSMakeRect(130,202,310,26) placeholder:@"选择 Codex 项目目录"];
        self.bridgeExtraProject=[self textField:NSMakeRect(130,164,310,26) placeholder:@"可选，留空可移除"];
        self.bridgeExtraProject.stringValue=d[@"ExtraProject"] ?: @"";
        self.bridgeID.stringValue=d[@"AppID"] ?: @"";
        self.bridgeKey.stringValue=d[@"Secret"] ?: @"";
        self.bridgeProject.stringValue=d[@"Project"] ?: @"";
        NSArray *labels=@[@"App ID",@"App Secret",@"项目目录",@"附加目录"];
        NSInteger i=0;
        for (NSTextField *f in @[self.bridgeID,self.bridgeKey,self.bridgeProject,self.bridgeExtraProject]) {
            f.menu=[self textEditingMenu];
            f.accessibilityLabel=labels[i];
            [view addSubview:[self label:labels[i++] frame:NSMakeRect(24,f.frame.origin.y,102,23) size:13]];
            [view addSubview:f];
        }
        [view addSubview:[self button:@"选择…" action:@selector(chooseProject:) frame:NSMakeRect(445,199,80,32)]];
        [view addSubview:[self button:@"选择…" action:@selector(chooseExtraProject:) frame:NSMakeRect(445,161,80,32)]];
        self.bridgeWrite=[NSButton checkboxWithTitle:@"允许申请写入及同聊（同聊沿用桌面权限）" target:nil action:NULL];
        self.bridgeWrite.frame=NSMakeRect(130,128,390,25);
        self.bridgeWrite.state=[d[@"AllowWrite"] boolValue]?NSControlStateValueOn:NSControlStateValueOff;
        [view addSubview:self.bridgeWrite];
        self.bridgeStatus=[self label:self.bridgeMessage ?: @"尚未连接。保存后，请在飞书私聊机器人完成配对。" frame:NSMakeRect(24,73,500,42) size:13];
        self.bridgeStatus.maximumNumberOfLines=2; self.bridgeStatus.lineBreakMode=NSLineBreakByWordWrapping;
        self.bridgeStatus.selectable=YES; [view addSubview:self.bridgeStatus];
        [view addSubview:[self button:@"解除配对" action:@selector(unpair:) frame:NSMakeRect(18,22,100,34)]];
        [view addSubview:[self button:@"断开" action:@selector(disconnect:) frame:NSMakeRect(299,22,84,34)]];
        [view addSubview:[self button:@"保存并连接" action:@selector(connect:) frame:NSMakeRect(390,22,138,34)]];
    }
    [NSApp activateIgnoringOtherApps:YES]; [self.bridgeWindow makeKeyAndOrderFront:nil];
}
- (void)chooseProject:(id)sender {
    [self pickProject:self.bridgeProject];
}
- (void)chooseExtraProject:(id)sender {
    [self pickProject:self.bridgeExtraProject];
}
- (void)pickProject:(NSTextField *)field {
    NSOpenPanel *panel=[NSOpenPanel openPanel]; panel.canChooseDirectories=YES; panel.canChooseFiles=NO;
    [panel beginSheetModalForWindow:self.bridgeWindow completionHandler:^(NSModalResponse r){
        if (r==NSModalResponseOK) field.stringValue=panel.URL.path;
    }];
}
- (void)bridgeNote:(NSString *)text {
    self.bridgeMessage=text; self.bridgeStatus.stringValue=text;
}
- (void)stopBridge {
    [self.bridgeInput.fileHandleForWriting closeFile];
    self.bridgeInput=nil; self.bridgeProcess=nil;
}
- (void)applicationWillTerminate:(NSNotification *)note { [self stopBridge]; }
- (void)disconnect:(id)sender {
    [self stopBridge];
    [NSUserDefaults.standardUserDefaults setBool:NO forKey:@"bridgeEnabled"];
    [self bridgeNote:@"已断开。保存并连接后可继续使用。"];
}
- (void)unpair:(id)sender {
    [self disconnect:nil];
    NSString *file=[[self supportDirectory] stringByAppendingPathComponent:@"bridge-state.json"];
    NSFileManager *fm=NSFileManager.defaultManager;
    if ([fm fileExistsAtPath:file] && ![fm removeItemAtPath:file error:NULL]) {
        [self bridgeNote:@"未能清除配对信息。"]; return;
    }
    [self bridgeNote:@"已解除配对。重新连接会生成新配对码。"];
}
- (void)connect:(id)sender {
    NSCharacterSet *ws=NSCharacterSet.whitespaceAndNewlineCharacterSet;
    NSString *extra=[self.bridgeExtraProject.stringValue stringByTrimmingCharactersInSet:ws];
    BOOL extraDir=NO;
    if (extra.length) {
        extra=extra.stringByExpandingTildeInPath.stringByStandardizingPath;
        if (!extra.isAbsolutePath || ![NSFileManager.defaultManager fileExistsAtPath:extra isDirectory:&extraDir] || !extraDir) {
            [self bridgeNote:@"附加目录无效，请重新选择或清空。"]; return;
        }
    }
    NSDictionary *d=@{@"ExtraProject":extra,@"AppID":[self.bridgeID.stringValue stringByTrimmingCharactersInSet:ws],
        @"Secret":[self.bridgeKey.stringValue stringByTrimmingCharactersInSet:ws],
        @"Project":self.bridgeProject.stringValue.stringByExpandingTildeInPath.stringByStandardizingPath,
        @"AllowWrite":(self.bridgeWrite.state==NSControlStateValueOn ? @YES : @NO)};
    BOOL dir=NO;
    if (![d[@"AppID"] hasPrefix:@"cli_"]||![d[@"Secret"] length]||![d[@"Project"] isAbsolutePath]||
        ![NSFileManager.defaultManager fileExistsAtPath:d[@"Project"] isDirectory:&dir]||!dir) {
        [self bridgeNote:@"请填写自建应用凭据并选择有效项目目录。"]; return;
    }
    if (![self writeSettings:d file:@"bridge.json" error:NULL]) { [self bridgeNote:@"保存配置失败。"];return; }
    [NSUserDefaults.standardUserDefaults setBool:YES forKey:@"bridgeEnabled"];
    [self startBridge];
}
- (void)startBridge {
    [self stopBridge];
    NSMutableDictionary *d=[[self readSettings:@"bridge.json"] mutableCopy];
    // v0.1.8 boxed a C comparison as 0/1. The helper requires JSON true/false.
    d[@"AllowWrite"]=[d[@"AllowWrite"] boolValue] ? @YES : @NO;
    d[@"Dir"]=[self supportDirectory];
    d[@"Codex"]=NSProcessInfo.processInfo.environment[@"CODEX_QUOTA_CODEX_PATH"] ?: @"/Applications/ChatGPT.app/Contents/Resources/codex-cli/CodexCLI.app/Contents/MacOS/codex";
    NSMutableData *data=[[NSJSONSerialization dataWithJSONObject:d options:0 error:NULL] mutableCopy];
    [data appendBytes:"\n" length:1];
    NSTask *task=[NSTask new];
    task.executableURL=[NSBundle.mainBundle.bundleURL URLByAppendingPathComponent:@"Contents/MacOS/FeishuBridge"];
    NSPipe *output=[NSPipe pipe], *input=[NSPipe pipe];
    task.standardOutput=output; task.standardError=NSFileHandle.fileHandleWithNullDevice; task.standardInput=input;
    if (![task launchAndReturnError:NULL]) { [self bridgeNote:@"无法启动飞书连接组件。"];return; }
    self.bridgeProcess=task; self.bridgeInput=input;
    [self bridgeNote:@"正在连接飞书…"];
    [input.fileHandleForWriting writeData:data error:NULL];
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_UTILITY,0),^{
        NSData *chunk;
        while ((chunk=output.fileHandleForReading.availableData).length) {
            NSString *msg=[[NSString alloc] initWithData:chunk encoding:NSUTF8StringEncoding];
            msg=[[msg stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet] componentsSeparatedByString:@"\n"].lastObject;
            dispatch_async(dispatch_get_main_queue(),^{ if (self.bridgeProcess==task && msg.length) [self bridgeNote:msg]; });
        }
        dispatch_async(dispatch_get_main_queue(),^{
            if (self.bridgeProcess==task && [self.bridgeMessage hasPrefix:@"已连接"]) [self bridgeNote:@"连接已停止，请重新连接。"];
        });
    });
}
