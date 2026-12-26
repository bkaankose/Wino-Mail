using System.Globalization;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Dialogs;

/// <summary>
/// Disconnect {address} from Wino Intelligence (Windows <c>IntelligenceDisconnectDialog</c>): the message and a check row
/// that deletes the account's Intelligence data too. Cancel is the default, as on Windows.
/// </summary>
internal static class IntelligenceDisconnectDialog
{
    private const string Cancel = "cancel";
    private const string Disconnect = "disconnect";

    /// <summary>Main thread.</summary>
    public static async Task<IntelligenceDisconnectChoice> PresentAsync(Gtk.Widget owner, string accountAddress)
    {
        var check = Gtk.CheckButton.New();
        check.SetValign(Gtk.Align.Center);
        WinoA11y.Label(check, Translator.IntelligenceSetup_DisconnectDeleteData);
        var row = Adw.ActionRow.New();
        row.SetUseMarkup(false);
        row.SetTitle(Translator.IntelligenceSetup_DisconnectDeleteData);
        row.AddPrefix(check);
        row.SetActivatableWidget(check);
        var list = Gtk.ListBox.New();
        list.SetSelectionMode(Gtk.SelectionMode.None);
        list.AddCssClass("boxed-list");
        list.Append(row);

        var body = string.Format(CultureInfo.CurrentCulture, Translator.IntelligenceSetup_DisconnectMessage, accountAddress);
        var response = await AlertPresenter.PresentAsync(owner, new AlertRequest(Translator.IntelligenceSetup_DisconnectTitle, body,
            [
                new AlertResponse(Cancel, Translator.Buttons_Cancel),
                new AlertResponse(Disconnect, Translator.IntelligenceSetup_DisconnectButton, Adw.ResponseAppearance.Destructive),
            ])
        {
            CloseResponse = Cancel,
            DefaultResponse = Cancel,
            ExtraChild = list,
        });
        var confirmed = response == Disconnect;
        return new IntelligenceDisconnectChoice(confirmed, confirmed && check.GetActive());
    }
}
