#import "ReceiptScanner.h"
#import <AVFoundation/AVFoundation.h>

@interface ReceiptScanner () <AVCaptureMetadataOutputObjectsDelegate>
@property(nonatomic, copy) NSString *ownerID;
@property(nonatomic, strong) AVCaptureSession *session;
@property(nonatomic, strong) AVCaptureVideoPreviewLayer *preview;
@property(nonatomic, strong) dispatch_queue_t cameraQueue;
@property(nonatomic, strong) UILabel *status;
@property(nonatomic, strong) UIStackView *banner;
@property(nonatomic, strong) UIView *scoreboard;
@property(nonatomic, strong) UILabel *pendingValue;
@property(nonatomic, strong) UILabel *addedValue;
@property(nonatomic) NSUInteger scannedCount;
@property(nonatomic) NSUInteger pendingCount;
@property(nonatomic) NSUInteger addedCount;
@property(nonatomic) NSUInteger bannerRevision;
@property(nonatomic, strong) NSMutableSet<NSString *> *seen;
@property(nonatomic) BOOL visible;
@end

@implementation ReceiptScanner

- (instancetype)initWithOwnerID:(NSString *)ownerID name:(NSString *)name
{
    self = [super init];
    if (self) {
        _ownerID = [ownerID copy];
        self.title = name;
        _cameraQueue = dispatch_queue_create("org.castar.camera", DISPATCH_QUEUE_SERIAL);
        _seen = [NSMutableSet set];
    }
    return self;
}

- (void)viewDidLoad
{
    [super viewDidLoad];
    self.view.backgroundColor = UIColor.blackColor;
    UIView *scoreboard = [self makeScoreboard];
    self.scoreboard = scoreboard;
    [self.view addSubview:scoreboard];
    [self updateCounts];
    self.status = [UILabel new];
    self.status.font = [UIFont preferredFontForTextStyle:UIFontTextStyleSubheadline];
    self.status.adjustsFontForContentSizeCategory = YES;
    self.status.textColor = UIColor.whiteColor;
    self.status.textAlignment = NSTextAlignmentCenter;
    self.status.numberOfLines = 0;
    self.status.text = @"Наведите камеру на QR-код чека";
    UIStackView *panel = [[UIStackView alloc] initWithArrangedSubviews:@[self.status]];
    self.banner = panel;
    panel.backgroundColor = [UIColor.blackColor colorWithAlphaComponent:0.78];
    panel.layer.cornerRadius = 14;
    panel.layoutMarginsRelativeArrangement = YES;
    panel.directionalLayoutMargins = NSDirectionalEdgeInsetsMake(9, 12, 9, 12);
    panel.translatesAutoresizingMaskIntoConstraints = NO;
    [self.view addSubview:panel];
    UILayoutGuide *safe = self.view.safeAreaLayoutGuide;
    [NSLayoutConstraint activateConstraints:@[
        [scoreboard.leadingAnchor constraintEqualToAnchor:safe.leadingAnchor constant:16],
        [scoreboard.trailingAnchor constraintEqualToAnchor:safe.trailingAnchor constant:-16],
        [scoreboard.topAnchor constraintEqualToAnchor:safe.topAnchor constant:12],
        [panel.centerXAnchor constraintEqualToAnchor:safe.centerXAnchor],
        [panel.widthAnchor constraintLessThanOrEqualToAnchor:scoreboard.widthAnchor],
        [panel.topAnchor constraintEqualToAnchor:scoreboard.bottomAnchor constant:8]
    ]];
    NSNotificationCenter *center = NSNotificationCenter.defaultCenter;
    [center addObserver:self selector:@selector(applicationChanged:) name:UIApplicationDidBecomeActiveNotification object:nil];
    [center addObserver:self selector:@selector(applicationChanged:) name:UIApplicationDidEnterBackgroundNotification object:nil];
}

- (UIView *)makeScoreboard
{
    self.pendingValue = [UILabel new];
    self.addedValue = [UILabel new];
    self.pendingValue.textColor = [UIColor colorWithRed:1 green:0.82 blue:0.4 alpha:1];
    self.addedValue.textColor = [UIColor colorWithRed:0.39 green:0.90 blue:0.65 alpha:1];
    UIStackView *board = [[UIStackView alloc] initWithArrangedSubviews:@[
        [self columnWithTitle:@"В очереди" value:self.pendingValue],
        [self columnWithTitle:@"Добавлено" value:self.addedValue]
    ]];
    board.translatesAutoresizingMaskIntoConstraints = NO;
    board.distribution = UIStackViewDistributionFillEqually;
    board.layer.cornerRadius = 16;
    board.layer.cornerCurve = kCACornerCurveContinuous;
    board.layoutMarginsRelativeArrangement = YES;
    board.directionalLayoutMargins = NSDirectionalEdgeInsetsMake(10, 8, 10, 8);
    board.spacing = 12;

    UIView *divider = [UIView new];
    divider.translatesAutoresizingMaskIntoConstraints = NO;
    divider.backgroundColor = [UIColor.whiteColor colorWithAlphaComponent:0.2];
    [board addSubview:divider];
    [NSLayoutConstraint activateConstraints:@[
        [divider.centerXAnchor constraintEqualToAnchor:board.centerXAnchor],
        [divider.centerYAnchor constraintEqualToAnchor:board.centerYAnchor],
        [divider.widthAnchor constraintEqualToConstant:1 / UIScreen.mainScreen.scale],
        [divider.heightAnchor constraintEqualToAnchor:board.heightAnchor multiplier:0.5]
    ]];
    return board;
}

- (UIView *)columnWithTitle:(NSString *)title value:(UILabel *)value
{
    UILabel *caption = [UILabel new];
    caption.text = title;
    caption.textColor = UIColor.whiteColor;
    caption.textAlignment = NSTextAlignmentCenter;
    caption.numberOfLines = 0;
    caption.font = [[UIFontMetrics metricsForTextStyle:UIFontTextStyleFootnote]
        scaledFontForFont:[UIFont systemFontOfSize:13 weight:UIFontWeightMedium]];
    caption.adjustsFontForContentSizeCategory = YES;
    caption.isAccessibilityElement = NO;
    value.accessibilityLabel = title;
    value.textAlignment = NSTextAlignmentCenter;
    value.font = [[UIFontMetrics metricsForTextStyle:UIFontTextStyleTitle1]
        scaledFontForFont:[UIFont monospacedDigitSystemFontOfSize:28 weight:UIFontWeightSemibold]];
    value.adjustsFontForContentSizeCategory = YES;
    value.adjustsFontSizeToFitWidth = YES;
    value.minimumScaleFactor = 0.6;
    UIStackView *column = [[UIStackView alloc] initWithArrangedSubviews:@[caption, value]];
    column.axis = UILayoutConstraintAxisVertical;
    column.spacing = 3;
    return column;
}

- (void)updateCounts
{
    BOOL allAdded = self.scannedCount > 0 && self.scannedCount == self.addedCount;
    self.scoreboard.backgroundColor = allAdded
        ? [UIColor colorWithRed:0.04 green:0.30 blue:0.20 alpha:0.96]
        : [UIColor.blackColor colorWithAlphaComponent:0.82];
    self.pendingValue.text = @(self.pendingCount).stringValue;
    self.addedValue.text = @(self.addedCount).stringValue;
    self.pendingValue.accessibilityValue = self.pendingValue.text;
    self.addedValue.accessibilityValue = self.addedValue.text;
}

- (void)applicationChanged:(NSNotification *)notification
{
    if ([notification.name isEqualToString:UIApplicationDidBecomeActiveNotification]) {
        [self resumeCamera];
    } else {
        [self pauseCamera];
    }
}

- (void)viewDidLayoutSubviews
{
    [super viewDidLayoutSubviews];
    self.preview.frame = self.view.bounds;
}

- (void)viewDidAppear:(BOOL)animated
{
    [super viewDidAppear:animated];
    self.visible = YES;
    [self resumeCamera];
}

- (void)viewWillDisappear:(BOOL)animated
{
    [super viewWillDisappear:animated];
    self.visible = NO;
    [self pauseCamera];
}

- (void)pauseCamera
{
    AVCaptureSession *session = self.session;
    dispatch_async(self.cameraQueue, ^{
        [session stopRunning];
    });
}

- (void)resumeCamera
{
    if (!self.visible || UIApplication.sharedApplication.applicationState != UIApplicationStateActive) {
        return;
    }
    AVAuthorizationStatus permission = [AVCaptureDevice authorizationStatusForMediaType:AVMediaTypeVideo];
    if (permission == AVAuthorizationStatusNotDetermined) {
        [AVCaptureDevice requestAccessForMediaType:AVMediaTypeVideo completionHandler:^(__unused BOOL granted) {
            dispatch_async(dispatch_get_main_queue(), ^{
                [self resumeCamera];
            });
        }];
        return;
    }
    if (permission != AVAuthorizationStatusAuthorized) {
        self.status.text = @"Разрешите Castar доступ к камере в настройках iPhone.";
        return;
    }
    if (!self.session) {
        self.session = [AVCaptureSession new];
        self.preview = [AVCaptureVideoPreviewLayer layerWithSession:self.session];
        self.preview.videoGravity = AVLayerVideoGravityResizeAspectFill;
        self.preview.frame = self.view.bounds;
        [self.view.layer insertSublayer:self.preview atIndex:0];
    }
    dispatch_async(self.cameraQueue, ^{
        if (self.session.inputs.count == 0 && ![self configureCamera]) {
            dispatch_async(dispatch_get_main_queue(), ^{
                self.status.text = @"Камера недоступна. Закройте сканер и попробуйте снова.";
            });
            return;
        }
        [self.session startRunning];
    });
}

- (BOOL)configureCamera
{
    AVCaptureDevice *device = [AVCaptureDevice defaultDeviceWithMediaType:AVMediaTypeVideo];
    if (!device) {
        return NO;
    }
    AVCaptureDeviceInput *input = [AVCaptureDeviceInput deviceInputWithDevice:device error:NULL];
    AVCaptureMetadataOutput *output = [AVCaptureMetadataOutput new];
    if (!input || ![self.session canAddInput:input]) {
        return NO;
    }
    [self.session addInput:input];
    if (![self.session canAddOutput:output]) {
        [self.session removeInput:input];
        return NO;
    }
    [self.session addOutput:output];
    if (![output.availableMetadataObjectTypes containsObject:AVMetadataObjectTypeQRCode]) {
        [self.session removeOutput:output];
        [self.session removeInput:input];
        return NO;
    }
    [output setMetadataObjectsDelegate:self queue:dispatch_get_main_queue()];
    output.metadataObjectTypes = @[AVMetadataObjectTypeQRCode];
    return YES;
}

- (void)captureOutput:(AVCaptureOutput *)output didOutputMetadataObjects:(NSArray<AVMetadataObject *> *)objects
       fromConnection:(AVCaptureConnection *)connection
{
    (void)output;
    (void)connection;
    if (!self.visible || UIApplication.sharedApplication.applicationState != UIApplicationStateActive) {
        return;
    }
    for (AVMetadataMachineReadableCodeObject *code in objects) {
        NSString *source = [code.stringValue stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
        if (!source.length || [self.seen containsObject:source] ||
            [source rangeOfCharacterFromSet:NSCharacterSet.controlCharacterSet].location != NSNotFound ||
            [source lengthOfBytesUsingEncoding:NSUTF8StringEncoding] > 3000) {
            continue;
        }
        [self.seen addObject:source];
        [self submit:source];
    }
}

- (void)showBanner:(NSString *)message
{
    self.status.text = message;
    self.banner.hidden = NO;
    UIAccessibilityPostNotification(UIAccessibilityAnnouncementNotification, message);
    NSUInteger revision = ++self.bannerRevision;
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 3 * NSEC_PER_SEC), dispatch_get_main_queue(), ^{
        if (revision == self.bannerRevision) {
            self.banner.hidden = YES;
        }
    });
}

- (void)submit:(NSString *)source
{
    NSString *command = [NSString stringWithFormat:@"scan %@ %@", self.ownerID, source];
    RunLocalCommand(command, ^(NSDictionary *reply) {
        if ([reply[@"ignored"] boolValue]) {
            return;
        }
        if (reply[@"error"]) {
            [self showBanner:reply[@"error"]];
            dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 5 * NSEC_PER_SEC), dispatch_get_main_queue(), ^{
                [self.seen removeObject:source];
            });
            return;
        }
        if (![reply[@"queued"] boolValue]) {
            [self showBanner:@"Этот чек уже в очереди."];
            return;
        }
        self.scannedCount++;
        self.pendingCount++;
        [self updateCounts];
        [self showBanner:@"Чек просканирован"];
        [[[UINotificationFeedbackGenerator alloc] init] notificationOccurred:UINotificationFeedbackTypeSuccess];
        [self checkResult:reply[@"key"] delay:1];
    });
}

- (void)checkResult:(NSString *)key delay:(NSUInteger)delay
{
    __weak ReceiptScanner *weakSelf = self;
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, delay * NSEC_PER_SEC), dispatch_get_main_queue(), ^{
        if (!weakSelf) {
            return;
        }
        if (!weakSelf.visible || UIApplication.sharedApplication.applicationState != UIApplicationStateActive) {
            [weakSelf checkResult:key delay:2];
            return;
        }
        RunLocalCommand([@"scan-result " stringByAppendingString:key], ^(NSDictionary *reply) {
            ReceiptScanner *scanner = weakSelf;
            if (!scanner) {
                return;
            }
            NSString *result = reply[@"result"];
            if (![result isKindOfClass:NSString.class]) {
                [scanner checkResult:key delay:MIN(delay + 1, 10)];
                return;
            }
            scanner.pendingCount--;
            if (result.length == 0) {
                scanner.addedCount++;
            } else {
                [scanner showBanner:result];
            }
            [scanner updateCounts];
        });
    });
}

@end
