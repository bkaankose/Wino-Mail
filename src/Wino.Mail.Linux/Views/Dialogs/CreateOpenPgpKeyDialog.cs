using Wino.Core.Domain;

namespace Wino.Mail.Linux.Views.Dialogs;

/// <summary>Asks for which of the user's addresses an OpenPGP key is created.</summary>
internal static class CreateOpenPgpKeyDialog
{
    /// <summary>The address, or null when the user cancelled. Main thread only.</summary>
    public static async Task<string?> PresentAsync(Gtk.Widget owner, IReadOnlyList<string> addresses)
    {
        if (addresses.Count == 0) return null;

        var form = new FormDialog(Translator.SecurityItems_CreateKey_Title, Translator.SecurityItems_CreateKey_Message, Translator.SecurityItems_CreateKey);
        var address = Adw.ComboRow.New();
        address.SetUseMarkup(false);
        address.SetTitle(Translator.SecurityItems_Address);
        address.SetModel(Gtk.StringList.New([.. addresses]));
        form.AddGroup().Add(address);
        form.SetInitialFocus(address);

        if (!await form.PresentAsync(owner)) return null;
        var index = (int)address.GetSelected();
        return index >= 0 && index < addresses.Count ? addresses[index] : null;
    }
}
