#import <UIKit/UIKit.h>

void RunLocalCommand(NSString *command, void (^completion)(NSDictionary *));

@interface ReceiptScanner : UIViewController
- (instancetype)initWithOwnerID:(NSString *)ownerID name:(NSString *)name;
@end
