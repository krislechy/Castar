#import "ReceiptScanner.h"
#import <AVFoundation/AVFoundation.h>

@interface ReceiptScanner () <AVCaptureMetadataOutputObjectsDelegate>
@property(nonatomic, copy) NSString *ownerID;
@property(nonatomic, strong) AVCaptureSession *session;
@property(nonatomic, strong) AVCaptureVideoPreviewLayer *preview;
@property(nonatomic, strong) dispatch_queue_t cameraQueue;
@property(nonatomic, strong) UILabel *status;
@property(nonatomic, strong) UIStackView *banner;
@property(nonatomic) NSUInteger scanCount;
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
    self.status = [UILabel new];
    self.status.font = [UIFont preferredFontForTextStyle:UIFontTextStyleHeadline];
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
    panel.directionalLayoutMargins = NSDirectionalEdgeInsetsMake(14, 16, 14, 16);
    panel.translatesAutoresizingMaskIntoConstraints = NO;
    [self.view addSubview:panel];
    UILayoutGuide *safe = self.view.safeAreaLayoutGuide;
    [NSLayoutConstraint activateConstraints:@[
        [panel.leadingAnchor constraintEqualToAnchor:safe.leadingAnchor constant:16],
        [panel.trailingAnchor constraintEqualToAnchor:safe.trailingAnchor constant:-16],
        [panel.topAnchor constraintEqualToAnchor:safe.topAnchor constant:16]
    ]];
    NSNotificationCenter *center = NSNotificationCenter.defaultCenter;
    [center addObserver:self selector:@selector(applicationChanged:) name:UIApplicationDidBecomeActiveNotification object:nil];
    [center addObserver:self selector:@selector(applicationChanged:) name:UIApplicationDidEnterBackgroundNotification object:nil];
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
        self.scanCount++;
        [self showBanner:[NSString stringWithFormat:@"Чек просканирован · %lu", (unsigned long)self.scanCount]];
        [[[UINotificationFeedbackGenerator alloc] init] notificationOccurred:UINotificationFeedbackTypeSuccess];
        [self checkResult:reply[@"key"] attempts:24];
    });
}

- (void)checkResult:(NSString *)key attempts:(NSUInteger)attempts
{
    __weak ReceiptScanner *weakSelf = self;
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 2 * NSEC_PER_SEC), dispatch_get_main_queue(), ^{
        if (!weakSelf.visible) {
            return;
        }
        RunLocalCommand([@"scan-result " stringByAppendingString:key], ^(NSDictionary *reply) {
            NSString *result = reply[@"result"];
            if ([result isKindOfClass:NSString.class]) {
                if (result.length > 0) {
                    [weakSelf showBanner:result];
                }
            } else if (attempts > 1) {
                [weakSelf checkResult:key attempts:attempts - 1];
            }
        });
    });
}

@end
