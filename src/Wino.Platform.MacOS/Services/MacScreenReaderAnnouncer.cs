using AppKit;
using Foundation;
using Wino.Core.Domain.Interfaces;

namespace Wino.Platform.MacOS.Services;

public sealed class MacScreenReaderAnnouncer : IScreenReaderAnnouncer
{
    public void Announce(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            var application = NSApplication.SharedApplication;
            // VoiceOver reads announcements posted on a window; the application object is the fallback before one exists.
            NSObject element = application.KeyWindow ?? application.MainWindow ?? (NSObject)application;
            using var userInfo = NSDictionary.FromObjectsAndKeys(
                [new NSString(message), NSNumber.FromNInt((nint)(long)NSAccessibilityPriorityLevel.High)],
                [NSAccessibilityNotificationUserInfoKeys.AnnouncementKey, NSAccessibilityNotificationUserInfoKeys.PriorityKey]);
            NSAccessibility.PostNotification(element, NSApplication.AnnouncementRequestedNotification, userInfo);
        });
    }
}
