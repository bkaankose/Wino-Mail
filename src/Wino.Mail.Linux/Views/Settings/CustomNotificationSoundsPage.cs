using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// Notifications › New mail › Custom notifications (Windows CustomNotificationSoundsPage): Add rule, then the rules in the
/// order they are tried. Rows reorder by drag, Alt+Up / Alt+Down and Move up / Move down, and offer Edit and Delete.
/// </summary>
internal sealed class CustomNotificationSoundsPage(CustomNotificationSoundsPageViewModel viewModel, WinoViewServices services)
    : SettingsPageView<CustomNotificationSoundsPageViewModel>(viewModel, services)
{
    private readonly Dictionary<CustomNotificationSoundRuleViewModel, (BindingScope Scope, WinoDragRow Row)> _rows = new(ReferenceEqualityComparer.Instance);
    private WinoDragList? _list;

#if DEBUG
    internal static CustomNotificationSoundsPage? DebugCurrent { get; private set; }
#endif

    protected override void BuildPage()
    {
        var vm = ViewModel;
        var add = WinoSettingsRows.Action(Translator.NotificationSettings_Mail_Custom_Add, null, WinoIconGlyph.Add);
        WinoSettingsRows.Suffix(add, Settings.Button(Translator.NotificationSettings_Mail_Custom_Add, vm.AddRuleCommand, suggested: true)).SetValign(Gtk.Align.Center);
        AddGroup(null, add);

        var list = _list = new WinoDragList(null, Translator.NotificationSettings_Mail_Custom_Title) { ShowsMoveButtons = true, Tag = "custom-notification-sounds" };
        list.Group.Dropped = (_, from, _, to) =>
        {
            if (from < 0 || from >= vm.Rules.Count) return;
            vm.Rules.Move(from, Math.Clamp(to, 0, vm.Rules.Count - 1));
            Observe(vm.SaveOrderAsync());
        };
        var rules = Page.AddGroup(null, null);
        rules.HidesWhenEmpty = false;
        rules.Root.Add(list.Root);
        var empty = Page.AddGroup(null, null, WinoSettingsRows.Custom(WinoSettingsRows.Caption(Translator.NotificationSettings_Mail_Custom_Empty)));
        Settings.Bind(vm, nameof(vm.IsEmpty), static s => s.IsEmpty, isEmpty =>
        {
            empty.Root.SetVisible(isEmpty);
            rules.Root.SetVisible(!isEmpty);
        });
        Settings.Collection(vm.Rules, Rebuild);
#if DEBUG
        DebugCurrent = this;
#endif
    }

    protected override Task DeactivateAsync()
    {
#if DEBUG
        if (ReferenceEquals(DebugCurrent, this)) DebugCurrent = null;
#endif
        foreach (var (scope, _) in _rows.Values) scope.Dispose();
        _rows.Clear();
        _list?.Dispose();
        return base.DeactivateAsync();
    }

    private void Rebuild()
    {
        if (IsReleased || _list is null) return;
        var items = ViewModel.Rules.ToList();
        var rows = new List<WinoDragRow>(items.Count);
        foreach (var item in items)
        {
            if (!_rows.TryGetValue(item, out var entry)) _rows[item] = entry = BuildRow(item);
            rows.Add(entry.Row);
        }
        _list.SetRows(rows);
        foreach (var stale in _rows.Keys.Except(items).ToList())
        {
            _rows[stale].Scope.Dispose();
            _rows.Remove(stale);
        }
    }

    private (BindingScope, WinoDragRow) BuildRow(CustomNotificationSoundRuleViewModel item)
    {
        var rows = Settings.Child();
        var row = WinoSettingsRows.Action(item.ConditionText, item.SoundText);
        row.SetTitleLines(1);
        row.SetSubtitleLines(1);

        var edit = WinoSettingsRows.Suffix(row, WinoSettingsRows.GlyphButton(WinoIconGlyph.Edit, item.EditAutomationName));
        edit.SetTooltipText(Translator.Buttons_Edit);
        rows.Own(GtkSignals.OnClicked(edit, () => Observe(ViewModel.EditRuleAsync(item))));
        var delete = WinoSettingsRows.Suffix(row, WinoSettingsRows.GlyphButton(WinoIconGlyph.Delete, item.DeleteAutomationName));
        delete.SetTooltipText(Translator.Buttons_Delete);
        rows.Own(GtkSignals.OnClicked(delete, () => Observe(ViewModel.DeleteRuleAsync(item))));
        WinoA11y.Rename(row, item.AutomationName);
        return (rows.Scope, new WinoDragRow(row, item.ConditionText));
    }

#if DEBUG
    internal string DebugDescribe() => $"empty={ViewModel.IsEmpty} " + string.Join(" | ", ViewModel.Rules.Select(static item => item.AutomationName));

    internal void DebugAdd() => ViewModel.AddRuleCommand.Execute(null);

    internal void DebugEdit(int index) => Observe(ViewModel.EditRuleAsync(ViewModel.Rules[index]));

    internal void DebugDelete(int index) => Observe(ViewModel.DeleteRuleAsync(ViewModel.Rules[index]));

    internal bool DebugMove(int index, int offset) => _list?.Move(index, index + offset) == true;
#endif
}
