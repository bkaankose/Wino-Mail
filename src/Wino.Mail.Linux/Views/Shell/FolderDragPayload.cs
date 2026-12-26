using Wino.Core.Domain;
using Wino.Mail.Linux.Views.Mail;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Mail.ViewModels.Shell.Contracts;

namespace Wino.Mail.Linux.Views.Shell;

/// <summary>
/// The folder drag in progress (Windows <c>FolderDragStarting</c>): the content provider carries a one-time token, the
/// dragged sidebar item stays in the process. Main thread only.
/// </summary>
internal static class FolderDragPayload
{
    public const string Prefix = "app.winomail.folder:";

    private static string? _token;
    private static MailDragCard? _card;
    private static string? _caption;
    private static bool _refused;

    public static IBaseFolderMenuItem? Current { get; private set; }

    public static string Begin(IBaseFolderMenuItem folder)
    {
        End();
        Current = folder;
        _token = Prefix + Guid.NewGuid().ToString("N");
        return _token;
    }

    public static IBaseFolderMenuItem? Resolve(string? text)
        => text is not null && _token is not null && string.Equals(text, _token, StringComparison.Ordinal) ? Current : null;

    /// <summary>Idempotent: a drop target ends the drag too, because the source may never report its end.</summary>
    public static void End()
    {
        Current = null;
        _token = null;
        _card = null;
        _caption = null;
        _refused = false;
    }

    public static void SetCard(MailDragCard? card)
    {
        _card = card;
        _caption = null;
        _refused = false;
    }

    public static void SetCaption(string? caption, bool refused)
    {
        if (string.Equals(caption, _caption, StringComparison.Ordinal) && refused == _refused) return;
        _caption = caption;
        _refused = refused;
        _card?.SetCaption(caption, refused);
    }
}

/// <summary>
/// Folder rows dropped on folder rows (the folder becomes a subfolder there) or on their account row (top level); the
/// shared rules of <see cref="IMailShellClient"/> decide.
/// </summary>
internal sealed class FolderSidebarDropHandler(Func<IMailShellClient?> mailClient, Action<Exception> error) : ISidebarDropHandler
{
    public bool IsDragActive => FolderDragPayload.Current is not null;

    public SidebarDropVerdict Validate(IMenuItem item, bool isSelected)
    {
        if (FolderDragPayload.Current is not { } dragged || mailClient() is not { } mail) return SidebarDropVerdict.None;
        return item switch
        {
            AccountMenuItem account => mail.CanMoveFolderToTopLevel(dragged, account)
                ? new(Gdk.DragAction.Move, string.Format(Translator.DragMoveToFolderCaption, account.AccountName), false)
                : new(default, Translator.DragCannotMoveHereCaption, true),
            IBaseFolderMenuItem target => mail.CanMoveFolder(dragged, target)
                ? new(Gdk.DragAction.Move, string.Format(Translator.DragMoveToFolderCaption, target.FolderName), false)
                : new(default, Translator.DragCannotMoveHereCaption, true),
            _ => SidebarDropVerdict.None
        };
    }

    public void ShowCaption(SidebarDropVerdict verdict) => FolderDragPayload.SetCaption(verdict.Caption, verdict.Refused);

    public bool Drop(IMenuItem item, bool isSelected, string? text)
    {
        if (FolderDragPayload.Resolve(text) is not { } dragged || mailClient() is not { } mail) return false;
        IBaseFolderMenuItem? target;
        if (item is IAccountMenuItem account)
        {
            if (!mail.CanMoveFolderToTopLevel(dragged, account)) return false;
            target = null;
        }
        else if (item is IBaseFolderMenuItem folder && mail.CanMoveFolder(dragged, folder)) target = folder;
        else return false;
        Serilog.Log.Information("Folder drop: moving a folder {Destination}.", target is null ? "to the top level" : "into another folder");
        _ = MoveAsync(mail, dragged, target);
        FolderDragPayload.End();
        return true;
    }

    private async Task MoveAsync(IMailShellClient mail, IBaseFolderMenuItem dragged, IBaseFolderMenuItem? target)
    {
        try { await mail.MoveFolderAsync(dragged, target); }
        catch (Exception exception) { error(exception); }
    }
}
