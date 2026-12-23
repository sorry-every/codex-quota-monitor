#define main monitorApplicationMain
#import "../macos/Monitor.m"
#undef main
#include <assert.h>

@interface BridgeTestMonitor : Monitor
@property NSDictionary *saved;
@end
@implementation BridgeTestMonitor
- (BOOL)writeSettings:(NSDictionary *)values file:(NSString *)name error:(NSError **)error {
    self.saved = values;
    return YES;
}
- (void)startBridge {}
@end

int main(void) {
    @autoreleasepool {
        [NSApplication sharedApplication];
        BridgeTestMonitor *app = [BridgeTestMonitor new];
        app.bridgeID = [NSTextField labelWithString:@"cli_test"];
        app.bridgeKey = [NSSecureTextField new];
        app.bridgeKey.stringValue = @"test";
        app.bridgeProject = [NSTextField labelWithString:NSTemporaryDirectory()];
        app.bridgeWrite = [NSButton checkboxWithTitle:@"test" target:nil action:NULL];
        for (NSNumber *state in @[@0, @1]) {
            app.bridgeWrite.state = state.integerValue;
            [app connect:nil];
            NSData *data = [NSJSONSerialization dataWithJSONObject:app.saved options:0 error:NULL];
            NSDictionary *decoded = [NSJSONSerialization JSONObjectWithData:data options:0 error:NULL];
            assert(decoded[@"AllowWrite"] == (state.boolValue ? @YES : @NO));
        }
    }
    return 0;
}
