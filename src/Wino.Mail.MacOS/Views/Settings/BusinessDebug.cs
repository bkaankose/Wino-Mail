#if DEBUG
using AppKit;
using CoreGraphics;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.MacOS.Views.Account;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>"settings-size WIDTH HEIGHT" resizes the Settings window, so a snapshot shows a long page such as Team and Business whole.</summary>
internal static class BusinessDebug
{
    public static void Register(IServiceProvider services)
    {
        // "business-signin [join]" opens the work email sheet; "business-email ADDRESS" sends the code; "business-code CODE"
        // verifies it; "business-back" returns to the email step; "business-state" prints the sheet's step and messages.
        MacDebugBridge.Register("business-signin", args =>
        {
            _ = services.GetRequiredService<IMailDialogService>().ShowBusinessSignInDialogAsync(args.Length > 0 && args[0] == "join");
            return Task.FromResult("opening");
        });
        MacDebugBridge.Register("business-email", async args =>
        {
            if (BusinessSignInSheet.Current?.ViewModel is not { } vm) return "no sheet";
            vm.Email = args.Length > 0 ? args[0] : string.Empty;
            if (vm.SendCodeCommand.CanExecute(null)) await vm.SendCodeCommand.ExecuteAsync(null);
            return State(vm);
        });
        MacDebugBridge.Register("business-code", async args =>
        {
            if (BusinessSignInSheet.Current?.ViewModel is not { } vm) return "no sheet";
            vm.Code = args.Length > 0 ? args[0] : string.Empty;
            if (vm.VerifyCommand.CanExecute(null)) await vm.VerifyCommand.ExecuteAsync(null);
            return State(vm);
        });
        MacDebugBridge.Register("business-back", _ =>
        {
            if (BusinessSignInSheet.Current?.ViewModel is not { } vm) return Task.FromResult("no sheet");
            vm.BackToEmailCommand.Execute(null);
            return Task.FromResult(State(vm));
        });
        MacDebugBridge.Register("business-state", _ =>
            Task.FromResult(BusinessSignInSheet.Current?.ViewModel is { } vm ? State(vm) : "no sheet"));
        // "settings-scroll Y" scrolls the page (the widest scroll view in the Settings window) to Y points from the top.
        MacDebugBridge.Register("settings-scroll", args =>
        {
            var window = NSApplication.SharedApplication.DangerousWindows.OfType<NSWindow>().FirstOrDefault(static item => item.GetType().Name == "SettingsWindow");
            if (window?.ContentView is not { } content || args.Length < 1) return Task.FromResult("no settings window or usage: settings-scroll Y");
            var scrolls = new List<NSScrollView>();
            Collect(content, scrolls);
            if (scrolls.MaxBy(static view => view.Frame.Width) is not { } page) return Task.FromResult("no scroll view");
            var y = double.Parse(args[0]);
            var flipped = page.DocumentView?.IsFlipped == true;
            var height = page.DocumentView?.Frame.Height ?? 0;
            page.ContentView.ScrollToPoint(new CGPoint(0, flipped ? y : Math.Max(0, height - page.ContentView.Bounds.Height - y)));
            page.ReflectScrolledClipView(page.ContentView);
            return Task.FromResult($"document={height}");
        });
        RegisterSize();
    }

    private static string State(Wino.Mail.ViewModels.BusinessSignInViewModel vm)
        => $"step={vm.Step} busy={vm.IsBusy} error='{vm.ErrorText}' info='{vm.InfoText}' code='{vm.CodeDescription}' replace='{vm.ReplaceMessage}' " +
           $"join='{vm.JoinTitle}' canJoin={vm.CanJoin} pending={vm.IsJoinPending} invites={vm.Invites.Count} nothing={vm.HasNothingToJoin} resend='{vm.ResendText}'";

    private static void Collect(NSView view, List<NSScrollView> found)
    {
        if (view is NSScrollView scroll) found.Add(scroll);
        foreach (var child in view.Subviews) Collect(child, found);
    }

    private static void RegisterSize() => MacDebugBridge.Register("settings-size", args =>
    {
        var window = NSApplication.SharedApplication.DangerousWindows.OfType<NSWindow>().FirstOrDefault(static item => item.GetType().Name == "SettingsWindow");
        if (window is null || args.Length < 2) return Task.FromResult("no settings window or usage: settings-size W H");
        var frame = window.Frame;
        window.SetFrame(new CGRect(frame.X, frame.Y + frame.Height - double.Parse(args[1]), double.Parse(args[0]), double.Parse(args[1])), true);
        return Task.FromResult($"{window.Frame.Width}x{window.Frame.Height}");
    });
}
#endif
