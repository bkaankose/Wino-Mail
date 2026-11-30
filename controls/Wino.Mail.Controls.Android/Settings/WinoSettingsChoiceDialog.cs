using Android.Content;
using Google.Android.Material.Dialog;
using Wino.Core.Domain;

namespace Wino.Mail.Controls.Android.Settings;

/// <summary>
/// A settings choice of two to seven short options (design ChoiceRow, Android): a Material alert dialog titled with the
/// row's title, one radio button per option, and Cancel. Choosing an option applies it at once and closes the dialog.
/// </summary>
public static class WinoSettingsChoiceDialog
{
    public static void Show(Context context, string? title, IReadOnlyList<string> items, int selected, Action<int> chosen)
    {
        if (items.Count == 0) return;
        AndroidX.AppCompat.App.AlertDialog? dialog = null;
        var builder = new MaterialAlertDialogBuilder(context)
            .SetTitle(title ?? string.Empty)
            .SetSingleChoiceItems(items.ToArray(), selected, (_, args) =>
            {
                dialog?.Dismiss();
                chosen(args.Which);
            })
            .SetNegativeButton(Translator.Buttons_Cancel, (_, _) => { });
        dialog = builder.Show();
    }
}
