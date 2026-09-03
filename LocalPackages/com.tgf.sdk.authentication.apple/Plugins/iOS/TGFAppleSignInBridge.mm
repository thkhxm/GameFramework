#import <AuthenticationServices/AuthenticationServices.h>
#import <UIKit/UIKit.h>
#import <Foundation/Foundation.h>
#import <dispatch/dispatch.h>
#import <string.h>
#import <stdlib.h>

typedef void (*TGFAppleSignInCompletion)(const char *utf8Json, int32_t utf8Length);

typedef NS_ENUM(int32_t, TGFAppleSignInStartResult) {
    TGFAppleSignInStartResultStarted = 0,
    TGFAppleSignInStartResultInvalidArgument = 1,
    TGFAppleSignInStartResultUnsupported = 2,
    TGFAppleSignInStartResultInvalidRequest = 3,
    TGFAppleSignInStartResultBusy = 4,
    TGFAppleSignInStartResultNativeFailure = 5,
};

typedef NS_ENUM(NSInteger, TGFAppleSignInFailureCode) {
    TGFAppleSignInFailureCodeNone = 0,
    TGFAppleSignInFailureCodeUnsupported = 1,
    TGFAppleSignInFailureCodeNotInteractive = 2,
    TGFAppleSignInFailureCodeInvalidResponse = 3,
    TGFAppleSignInFailureCodeNotHandled = 4,
    TGFAppleSignInFailureCodeCredentialUnavailable = 5,
    TGFAppleSignInFailureCodeStateMismatch = 6,
    TGFAppleSignInFailureCodeCancelledByBridge = 7,
    TGFAppleSignInFailureCodeInvalidRequest = 8,
    TGFAppleSignInFailureCodeBusy = 9,
    TGFAppleSignInFailureCodeUnknown = 10,
};

static const NSUInteger TGFMaximumRequestBytes = 8192;
static const NSUInteger TGFMaximumResponseBytes = 98304;
static const NSUInteger TGFMaximumOpaqueValueLength = 2048;
static const NSUInteger TGFMaximumSubjectLength = 512;
static const NSUInteger TGFMaximumTokenBytes = 32768;
static const NSTimeInterval TGFCancellationGraceSeconds = 5.0;

@interface TGFAppleSignInTransaction : NSObject <ASAuthorizationControllerDelegate, ASAuthorizationControllerPresentationContextProviding>
@property(nonatomic, copy) NSString *requestId;
@property(nonatomic, copy) NSString *nonce;
@property(nonatomic, copy) NSString *state;
@property(nonatomic, assign) BOOL requestEmail;
@property(nonatomic, assign) BOOL requestFullName;
@property(nonatomic, assign) BOOL completed;
@property(nonatomic, assign) BOOL cancellationRequested;
@property(nonatomic, assign) TGFAppleSignInCompletion completion;
@property(nonatomic, strong) ASAuthorizationController *controller;
@property(nonatomic, strong) ASPresentationAnchor presentationAnchor;
@end

static NSMutableDictionary<NSString *, TGFAppleSignInTransaction *> *TGFTransactions;

static void TGFEnsureTransactionStore(void) {
    static dispatch_once_t onceToken;
    dispatch_once(&onceToken, ^{
        TGFTransactions = [[NSMutableDictionary alloc] init];
    });
}

static BOOL TGFIsLowerHexRequestId(NSString *value) {
    if (value.length != 32) {
        return NO;
    }

    for (NSUInteger index = 0; index < value.length; index++) {
        unichar character = [value characterAtIndex:index];
        BOOL isDigit = character >= '0' && character <= '9';
        BOOL isHex = character >= 'a' && character <= 'f';
        if (!isDigit && !isHex) {
            return NO;
        }
    }

    return YES;
}

static BOOL TGFIsBoundedText(NSString *value, NSUInteger maximumLength, BOOL requireNonEmpty) {
    if (![value isKindOfClass:[NSString class]]) {
        return NO;
    }

    if ((requireNonEmpty && value.length == 0) || value.length > maximumLength) {
        return NO;
    }

    if ([value rangeOfCharacterFromSet:[NSCharacterSet controlCharacterSet]].location != NSNotFound) {
        return NO;
    }

    return YES;
}

static BOOL TGFIsBoundedUtf8Text(NSString *value, NSUInteger maximumBytes, BOOL requireNonEmpty) {
    if (!TGFIsBoundedText(value, maximumBytes, requireNonEmpty)) {
        return NO;
    }

    return [value lengthOfBytesUsingEncoding:NSUTF8StringEncoding] <= maximumBytes;
}

static NSString *TGFReadBoundedUtf8CString(const char *value, NSUInteger maximumBytes) {
    if (value == NULL) {
        return nil;
    }

    size_t length = strnlen(value, maximumBytes + 1);
    if (length == 0 || length > maximumBytes) {
        return nil;
    }

    NSData *data = [NSData dataWithBytes:value length:length];
    return [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
}

static BOOL TGFReadBoolean(NSDictionary *payload, NSString *key, BOOL *value) {
    id candidate = payload[key];
    if (candidate == nil || CFGetTypeID((__bridge CFTypeRef)candidate) != CFBooleanGetTypeID()) {
        return NO;
    }

    *value = [candidate boolValue];
    return YES;
}

static BOOL TGFHasOnlyRequestKeys(NSDictionary *payload) {
    if (payload.count != 6) {
        return NO;
    }

    NSSet<NSString *> *allowedKeys = [NSSet setWithArray:@[
        @"schemaVersion",
        @"requestId",
        @"nonce",
        @"state",
        @"requestEmail",
        @"requestFullName",
    ]];
    for (id key in payload) {
        if (![key isKindOfClass:[NSString class]] || ![allowedKeys containsObject:key]) {
            return NO;
        }
    }

    return YES;
}

static TGFAppleSignInTransaction *TGFCreateTransaction(
    const char *requestJson,
    TGFAppleSignInCompletion completion) {
    if (requestJson == NULL || completion == NULL) {
        return nil;
    }

    size_t requestLength = strnlen(requestJson, TGFMaximumRequestBytes + 1);
    if (requestLength == 0 || requestLength > TGFMaximumRequestBytes) {
        return nil;
    }

    NSError *jsonError = nil;
    NSData *requestData = [NSData dataWithBytes:requestJson length:requestLength];
    id parsed = [NSJSONSerialization JSONObjectWithData:requestData options:0 error:&jsonError];
    if (jsonError != nil || ![parsed isKindOfClass:[NSDictionary class]]) {
        return nil;
    }

    NSDictionary *payload = (NSDictionary *)parsed;
    if (!TGFHasOnlyRequestKeys(payload)
        || ![payload[@"schemaVersion"] isKindOfClass:[NSNumber class]]
        || [payload[@"schemaVersion"] integerValue] != 1) {
        return nil;
    }

    NSString *requestId = payload[@"requestId"];
    NSString *nonce = payload[@"nonce"];
    NSString *state = payload[@"state"];
    BOOL requestEmail = NO;
    BOOL requestFullName = NO;
    if (!TGFIsLowerHexRequestId(requestId)
        || !TGFIsBoundedText(nonce, TGFMaximumOpaqueValueLength, YES)
        || !TGFIsBoundedText(state, TGFMaximumOpaqueValueLength, YES)
        || !TGFReadBoolean(payload, @"requestEmail", &requestEmail)
        || !TGFReadBoolean(payload, @"requestFullName", &requestFullName)) {
        return nil;
    }

    TGFAppleSignInTransaction *transaction = [[TGFAppleSignInTransaction alloc] init];
    transaction.requestId = requestId;
    transaction.nonce = nonce;
    transaction.state = state;
    transaction.requestEmail = requestEmail;
    transaction.requestFullName = requestFullName;
    transaction.completion = completion;
    return transaction;
}

static NSDictionary *TGFBasePayload(TGFAppleSignInTransaction *transaction, NSString *status) {
    return @{
        @"schemaVersion": @1,
        @"requestId": transaction.requestId,
        @"status": status,
    };
}

static void TGFReleaseNativeReferences(TGFAppleSignInTransaction *transaction) {
    transaction.controller.delegate = nil;
    transaction.controller.presentationContextProvider = nil;
    transaction.controller = nil;
    transaction.presentationAnchor = nil;
}

static NSData *TGFFallbackFailurePayload(NSString *requestId) {
    // requestId 已在入口按 32 位小写十六进制校验，可安全嵌入这个无敏感字段的最后兜底 JSON。
    NSString *payload = [NSString stringWithFormat:
        @"{\"schemaVersion\":1,\"requestId\":\"%@\",\"status\":\"failed\",\"failureCode\":10}",
        requestId];
    return [payload dataUsingEncoding:NSUTF8StringEncoding];
}

static void TGFCompleteWithPayload(
    TGFAppleSignInTransaction *transaction,
    NSDictionary *payload) {
    if (transaction == nil || transaction.completed) {
        return;
    }

    if (![NSThread isMainThread]) {
        dispatch_async(dispatch_get_main_queue(), ^{
            TGFCompleteWithPayload(transaction, payload);
        });
        return;
    }

    transaction.completed = YES;
    TGFEnsureTransactionStore();
    [TGFTransactions removeObjectForKey:transaction.requestId];

    NSError *jsonError = nil;
    NSData *jsonData = [NSJSONSerialization dataWithJSONObject:payload options:0 error:&jsonError];
    if (jsonError != nil || jsonData.length == 0 || jsonData.length > TGFMaximumResponseBytes) {
        jsonData = TGFFallbackFailurePayload(transaction.requestId);
    }

    TGFAppleSignInCompletion completion = transaction.completion;
    transaction.completion = NULL;
    TGFReleaseNativeReferences(transaction);
    if (completion == NULL || jsonData.length == 0 || jsonData.length > TGFMaximumResponseBytes) {
        return;
    }

    char *buffer = (char *)malloc(jsonData.length);
    if (buffer == NULL) {
        return;
    }

    memcpy(buffer, jsonData.bytes, jsonData.length);
    completion(buffer, (int32_t)jsonData.length);
}

static void TGFCompleteFailure(
    TGFAppleSignInTransaction *transaction,
    TGFAppleSignInFailureCode failureCode) {
    NSMutableDictionary *payload = [TGFBasePayload(transaction, @"failed") mutableCopy];
    payload[@"failureCode"] = @(failureCode);
    TGFCompleteWithPayload(transaction, payload);
}

static void TGFCompleteCancelled(TGFAppleSignInTransaction *transaction) {
    TGFCompleteWithPayload(transaction, TGFBasePayload(transaction, @"cancelled"));
}

static ASPresentationAnchor TGFActivePresentationAnchor(void) {
    if (@available(iOS 13.0, *)) {
        for (UIScene *scene in UIApplication.sharedApplication.connectedScenes) {
            if (![scene isKindOfClass:[UIWindowScene class]]
                || scene.activationState != UISceneActivationStateForegroundActive) {
                continue;
            }

            UIWindowScene *windowScene = (UIWindowScene *)scene;
            for (UIWindow *window in windowScene.windows) {
                if (window.isKeyWindow && !window.isHidden && window.alpha > 0.0) {
                    return window;
                }
            }

            for (UIWindow *window in windowScene.windows) {
                if (!window.isHidden && window.alpha > 0.0 && window.rootViewController != nil) {
                    return window;
                }
            }
        }
    }

    return nil;
}

static void TGFBeginOnMainThread(TGFAppleSignInTransaction *transaction) {
    if (transaction == nil || transaction.completed) {
        return;
    }

    if (@available(iOS 13.0, *)) {
        TGFEnsureTransactionStore();
        if (TGFTransactions[transaction.requestId] != nil) {
            TGFCompleteFailure(transaction, TGFAppleSignInFailureCodeBusy);
            return;
        }

        ASPresentationAnchor anchor = TGFActivePresentationAnchor();
        if (anchor == nil || UIApplication.sharedApplication.applicationState != UIApplicationStateActive) {
            TGFCompleteFailure(transaction, TGFAppleSignInFailureCodeNotInteractive);
            return;
        }

        ASAuthorizationAppleIDProvider *provider = [[ASAuthorizationAppleIDProvider alloc] init];
        ASAuthorizationAppleIDRequest *request = [provider createRequest];
        request.nonce = transaction.nonce;
        request.state = transaction.state;

        NSMutableArray<NSString *> *scopes = [[NSMutableArray alloc] init];
        if (transaction.requestEmail) {
            [scopes addObject:ASAuthorizationScopeEmail];
        }

        if (transaction.requestFullName) {
            [scopes addObject:ASAuthorizationScopeFullName];
        }

        request.requestedScopes = scopes;
        ASAuthorizationController *controller = [[ASAuthorizationController alloc] initWithAuthorizationRequests:@[request]];
        transaction.controller = controller;
        transaction.presentationAnchor = anchor;
        controller.delegate = transaction;
        controller.presentationContextProvider = transaction;
        TGFTransactions[transaction.requestId] = transaction;
        [controller performRequests];
        return;
    }

    TGFCompleteFailure(transaction, TGFAppleSignInFailureCodeUnsupported);
}

static void TGFRequestCancellationOnMainThread(NSString *requestId) {
    TGFEnsureTransactionStore();
    TGFAppleSignInTransaction *transaction = TGFTransactions[requestId];
    if (transaction == nil || transaction.completed) {
        return;
    }

    transaction.cancellationRequested = YES;
    [transaction.controller cancel];
    dispatch_after(
        dispatch_time(DISPATCH_TIME_NOW, (int64_t)(TGFCancellationGraceSeconds * NSEC_PER_SEC)),
        dispatch_get_main_queue(),
        ^{
            if (!transaction.completed) {
                TGFCompleteCancelled(transaction);
            }
        });
}

@implementation TGFAppleSignInTransaction

- (ASPresentationAnchor)presentationAnchorForAuthorizationController:(ASAuthorizationController *)controller {
    return self.presentationAnchor;
}

- (void)authorizationController:(ASAuthorizationController *)controller
        didCompleteWithAuthorization:(ASAuthorization *)authorization {
    dispatch_async(dispatch_get_main_queue(), ^{
        if (self.completed || ![authorization.credential isKindOfClass:[ASAuthorizationAppleIDCredential class]]) {
            TGFCompleteFailure(self, TGFAppleSignInFailureCodeInvalidResponse);
            return;
        }

        ASAuthorizationAppleIDCredential *credential =
            (ASAuthorizationAppleIDCredential *)authorization.credential;
        NSString *identityToken = [[NSString alloc] initWithData:credential.identityToken encoding:NSUTF8StringEncoding];
        NSString *authorizationCode = [[NSString alloc] initWithData:credential.authorizationCode encoding:NSUTF8StringEncoding];
        if (!TGFIsBoundedText(credential.user, TGFMaximumSubjectLength, YES)
            || !TGFIsBoundedUtf8Text(identityToken, TGFMaximumTokenBytes, YES)
            || !TGFIsBoundedUtf8Text(authorizationCode, TGFMaximumTokenBytes, YES)) {
            TGFCompleteFailure(self, TGFAppleSignInFailureCodeCredentialUnavailable);
            return;
        }

        if (credential.state == nil || ![credential.state isEqualToString:self.state]) {
            TGFCompleteFailure(self, TGFAppleSignInFailureCodeStateMismatch);
            return;
        }

        NSDictionary *payload = @{
            @"schemaVersion": @1,
            @"requestId": self.requestId,
            @"status": @"succeeded",
            @"subjectId": credential.user,
            @"identityToken": identityToken,
            @"authorizationCode": authorizationCode,
            @"state": self.state,
        };
        TGFCompleteWithPayload(self, payload);
    });
}

- (void)authorizationController:(ASAuthorizationController *)controller
        didCompleteWithError:(NSError *)error {
    dispatch_async(dispatch_get_main_queue(), ^{
        if (self.completed) {
            return;
        }

        if (error.code == ASAuthorizationErrorCanceled) {
            TGFCompleteCancelled(self);
            return;
        }

        TGFAppleSignInFailureCode failureCode = TGFAppleSignInFailureCodeUnknown;
        switch (error.code) {
            case ASAuthorizationErrorNotInteractive:
                failureCode = TGFAppleSignInFailureCodeNotInteractive;
                break;
            case ASAuthorizationErrorInvalidResponse:
                failureCode = TGFAppleSignInFailureCodeInvalidResponse;
                break;
            case ASAuthorizationErrorNotHandled:
                failureCode = TGFAppleSignInFailureCodeNotHandled;
                break;
            default:
                failureCode = TGFAppleSignInFailureCodeUnknown;
                break;
        }

        TGFCompleteFailure(self, failureCode);
    });
}

@end

extern "C" {

int TGFAppleSignIn_IsSupported(void) {
    if (@available(iOS 13.0, *)) {
        return 1;
    }

    return 0;
}

int TGFAppleSignIn_Begin(const char *requestJson, TGFAppleSignInCompletion completion) {
    TGFAppleSignInTransaction *transaction = TGFCreateTransaction(requestJson, completion);
    if (transaction == nil) {
        return TGFAppleSignInStartResultInvalidRequest;
    }

    if (!TGFAppleSignIn_IsSupported()) {
        return TGFAppleSignInStartResultUnsupported;
    }

    dispatch_async(dispatch_get_main_queue(), ^{
        TGFBeginOnMainThread(transaction);
    });
    return TGFAppleSignInStartResultStarted;
}

int TGFAppleSignIn_Cancel(const char *requestId) {
    NSString *value = TGFReadBoundedUtf8CString(requestId, 128);
    if (!TGFIsLowerHexRequestId(value)) {
        return TGFAppleSignInStartResultInvalidArgument;
    }

    dispatch_async(dispatch_get_main_queue(), ^{
        TGFRequestCancellationOnMainThread(value);
    });
    return TGFAppleSignInStartResultStarted;
}

void TGFAppleSignIn_Free(const char *utf8Json) {
    free((void *)utf8Json);
}

}
