using System.Globalization;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.MailItem;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Dialogs;

/// <summary>
/// Block {address}? (Windows <c>BlockSenderDialog</c>): where the sender's new mail goes, whether the mail server or Wino
/// runs the block, and a check row that also moves the sender's mail already in the Inbox. Cancel and Block sender, Block
/// sender the default as on Windows.
/// </summary>
internal static class BlockSenderDialog
{
    private const string Cancel = "cancel";
    private const string Block = "block";

    /// <summary>Main thread.</summary>
    public static async Task<BlockSenderConfirmation> PresentAsync(Gtk.Widget owner, string address, string deletedFolderName, bool runsOnServer)
    {
        var scope = Gtk.Label.New(runsOnServer ? Translator.BlockSender_RunsOnServer : Translator.BlockSender_RunsInWino);
        scope.SetWrap(true);
        scope.SetXalign(0);
        scope.AddCssClass("caption");
        scope.AddCssClass("dim-label");

        var moveText = string.Format(CultureInfo.CurrentCulture, Translator.BlockSender_DeleteExisting, deletedFolderName);
        var check = Gtk.CheckButton.New();
        check.SetValign(Gtk.Align.Center);
        WinoA11y.Label(check, moveText);
        var row = Adw.ActionRow.New();
        row.SetUseMarkup(false);
        row.SetTitle(moveText);
        row.AddPrefix(check);
        row.SetActivatableWidget(check);
        var list = Gtk.ListBox.New();
        list.SetSelectionMode(Gtk.SelectionMode.None);
        list.AddCssClass("boxed-list");
        list.Append(row);
        WinoA11y.Label(list, moveText);

        var extra = Gtk.Box.New(Gtk.Orientation.Vertical, 12);
        extra.Append(scope);
        extra.Append(list);

        var title = string.Format(CultureInfo.CurrentCulture, Translator.BlockSender_DialogTitle, address);
        var body = string.Format(CultureInfo.CurrentCulture, Translator.BlockSender_DialogMessage, deletedFolderName);
#if DEBUG
        Adw.AlertDialog? shown = null;
#endif
        var task = AlertPresenter.PresentAsync(owner, new AlertRequest(title, body,
            [
                new AlertResponse(Cancel, Translator.Buttons_Cancel),
                new AlertResponse(Block, Translator.MailOperation_BlockSender, Adw.ResponseAppearance.Suggested),
            ])
        {
            CloseResponse = Cancel,
            DefaultResponse = Block,
            ExtraChild = extra,
#if DEBUG
            Configured = dialog => shown = dialog,
#endif
        });
#if DEBUG
        var debug = Debug = shown is null ? null : new DebugHandle(shown, title, body, scope, check, moveText);
#endif
        string response;
        try { response = await task; }
        finally
        {
#if DEBUG
            if (ReferenceEquals(Debug, debug)) Debug = null;
#endif
        }
        var confirmed = response == Block;
        return new BlockSenderConfirmation(confirmed, confirmed && check.GetActive());
    }

#if DEBUG
    /// <summary>The open Block sender alert, for the Debug action.</summary>
    internal static DebugHandle? Debug { get; private set; }

    internal sealed class DebugHandle(Adw.AlertDialog dialog, string title, string body, Gtk.Label scope, Gtk.CheckButton check, string moveText)
    {
        public string Describe()
            => $"heading={title}\nbody={body}\nscope={scope.GetText()}\ncheck={moveText} active={check.GetActive()}\n"
               + $"default={dialog.GetDefaultResponse()} close={dialog.GetCloseResponse()} block_appearance={dialog.GetResponseAppearance(Block)}";

        public void SetMoveExisting(bool active) => check.SetActive(active);

        /// <summary>Confirm clicks the Block sender response as the pointer does; cancel closes like Escape.</summary>
        public void Respond(bool confirm)
        {
            if (!confirm)
            {
                dialog.Close();
                return;
            }
            var button = Infrastructure.Diagnostics.TriageDebugActions.FindButton(dialog, Translator.MailOperation_BlockSender)
                ?? throw new InvalidOperationException("The alert has no Block sender button.");
            button.Activate();
        }
    }
#endif
}
