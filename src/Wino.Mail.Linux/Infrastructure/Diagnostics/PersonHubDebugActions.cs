#if DEBUG
using System.Text;
using Wino.Mail.Linux.Views.Contacts;
using Wino.Mail.Linux.Views.PersonHub;
using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-person-hub</c> <c>as</c> on the person hub popover that showed last:
/// <c>['state', path]</c> (the popover's state and its rows), <c>['shot', png]</c> (a PNG of the popover),
/// <c>['close']</c> (as Escape or a click outside), <c>['tab', 'overview'|'messages'|'files']</c>,
/// <c>['context', label]</c> (opens the context menu of the widget with that accessible label, as the Menu key does;
/// then <c>debug-menu-invoke</c> runs an item), <c>['context-class', css class, n]</c> (the same for the n-th mapped widget with
/// that CSS class, such as a composer chip), <c>['contacts-state', path]</c> (the hub embedded in the contact detail).
/// </summary>
internal static class PersonHubDebugActions
{
    public static void Register(Adw.Application application)
    {
        var action = Gio.SimpleAction.New("debug-person-hub", GLib.VariantType.New("as"));
        action.OnActivate += (_, args) =>
        {
            var arguments = args.Parameter?.GetStrv(out var _) ?? [];
            try { Run(arguments); }
            catch (Exception exception) { Serilog.Log.Error(exception, "Debug action debug-person-hub failed."); }
        };
        application.AddAction(action);
    }

    private static void Run(string[] arguments)
    {
        var verb = arguments.Length > 0 ? arguments[0] : string.Empty;
        var value = arguments.Length > 1 ? arguments[1] : string.Empty;
        switch (verb)
        {
            case "state":
            {
                var hub = Last();
                DebugActions.WriteText(value, hub.Describe() + Environment.NewLine + (hub.View is { } view ? Rows(view.ViewModel) : string.Empty));
                break;
            }
            case "shot":
            {
                var popover = Last().DebugPopover ?? throw new InvalidOperationException("The person hub is not shown.");
                PopoverDebug.Capture(popover, value);
                break;
            }
            case "close": Last().Close(); break;
            case "tab":
                if (Last().View is not { } tabView) throw new InvalidOperationException("The person hub has no view.");
                tabView.ViewModel.SelectedTab = value switch
                {
                    "messages" => PersonHubTab.Messages,
                    "files" => PersonHubTab.Files,
                    _ => PersonHubTab.Overview,
                };
                break;
            case "context":
            {
                var widget = DebugActions.FindWidget(value) ?? throw new InvalidOperationException($"No widget is labelled '{value}'.");
                if (!widget.ActivateAction(ContextMenu.PopupAction, null)) throw new InvalidOperationException($"'{value}' has no context menu.");
                break;
            }
            case "context-class":
            {
                var index = arguments.Length > 2 ? int.Parse(arguments[2], System.Globalization.CultureInfo.InvariantCulture) : 0;
                var found = new List<Gtk.Widget>();
                var windows = Gtk.Window.GetToplevels();
                for (uint position = 0; position < windows.GetNItems(); position++)
                {
                    if (windows.GetObject(position) is Gtk.Window window) Collect(window, value, found);
                }
                if (found.Count <= index) throw new InvalidOperationException($"No mapped widget #{index} has the class '{value}'.");
                if (!found[index].ActivateAction(ContextMenu.PopupAction, null)) throw new InvalidOperationException($"'{value}' #{index} has no context menu.");
                break;
            }
            case "contacts-state":
            {
                var page = ContactsPageView.DebugCurrent is { } reference && reference.TryGetTarget(out var current) ? current : throw new InvalidOperationException("No contacts page.");
                var embedded = page.DebugDetailHub;
                DebugActions.WriteText(value, embedded is null ? "hub=none" : $"visible={embedded.Root.GetMapped()} {embedded.Describe()}{Environment.NewLine}{Rows(embedded.ViewModel)}");
                break;
            }
            default: throw new ArgumentException($"Unknown verb '{verb}'.");
        }
        Serilog.Log.Information("Debug action debug-person-hub {Verb} done.", verb);
    }

    private static void Collect(Gtk.Widget widget, string cssClass, List<Gtk.Widget> found)
    {
        if (widget.GetMapped() && widget.HasCssClass(cssClass)) found.Add(widget);
        for (var child = widget.GetFirstChild(); child is not null; child = child.GetNextSibling()) Collect(child, cssClass, found);
    }

    private static PersonHubPopover Last()
        => PersonHubPopover.DebugLast is { } reference && reference.TryGetTarget(out var hub) ? hub : throw new InvalidOperationException("No person hub was shown.");

    private static string Rows(PersonHubViewModel hub)
    {
        var text = new StringBuilder();
        foreach (var line in hub.ContactLines) text.AppendLine($"line {line.Kind} '{line.Value}' copy='{line.CopyActionText}'");
        foreach (var message in hub.Messages) text.AppendLine($"message '{message.SenderName}' '{message.Subject}' {message.DateText} fromPerson={message.IsFromPerson} attachments={message.HasAttachments} account='{message.AccountName}'");
        foreach (var file in hub.Files) text.AppendLine($"file '{file.FileName}' {file.ReadableSize} '{file.MailSubject}' ext={file.FileExtensionLabel} busy={file.IsBusy}");
        foreach (var meeting in hub.UpcomingMeetings) text.AppendLine($"upcoming '{meeting.Title}' {meeting.WhenText} organizer={meeting.IsPersonOrganizer}");
        foreach (var meeting in hub.PastMeetings) text.AppendLine($"past '{meeting.Title}' {meeting.WhenText} organizer={meeting.IsPersonOrganizer}");
        text.AppendLine($"recentMessages={hub.RecentMessages.Count} recentFiles={hub.RecentFiles.Count} pending={hub.PendingCount} processed={hub.ProcessedCount} tab={hub.SelectedTab}");
        return text.ToString();
    }
}
#endif
