using Android.Views;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels.AccountSettings;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Settings.Accounts;

/// <summary>
/// The To Do app of an account (iOS AccountToDoPageViewController, Windows AccountToDoSettingsPage): the task lists the
/// account provides. The source and the switch sit above, as on every app page.
/// </summary>
public sealed class AccountToDoPageFragment : AccountAppPageFragment<AccountToDoSettingsPageViewModel>
{
    private WinoSettingsGroup? _lists;

    protected override void BuildAppSettings()
    {
        var vm = VM;
        _lists = Group(Translator.Mobile_AccountToDo_TaskLists);
        Add(_lists);
        Bind.Collection(vm.TaskLists, RebuildLists);
    }

    private void RebuildLists()
    {
        if (_lists is null) return;
        _lists.Clear();
        foreach (var list in VM.TaskLists.ToList())
            _lists.Add(new WinoSettingsCard(Ctx, list.Title, list.Detail, WinoIconGlyph.Checkmark));
        _lists.Visibility = _lists.RowCount == 0 ? ViewStates.Gone : ViewStates.Visible;
    }
}
