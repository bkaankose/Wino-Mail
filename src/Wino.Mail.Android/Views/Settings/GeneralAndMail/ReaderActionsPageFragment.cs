using Android.Views;
using Android.Widget;
using AndroidX.Activity;
using Google.Android.Material.Dialog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Android.Views.Settings.Accounts;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;
using ActionDisposable = Wino.Mail.Android.Infrastructure.ActionDisposable;

namespace Wino.Mail.Android.Views.Settings.GeneralAndMail;

/// <summary>
/// Reader actions (Windows ReaderActionsPage, iOS ReaderActionsPageViewController): the order and visibility of the
/// actions above an open message and the action labels switch. A row's reorder menu moves it up or down (the folder
/// customization pattern); changes stay in the ViewModel's working copy until Apply.
/// </summary>
public sealed class ReaderActionsPageFragment : SettingsPageFragment<ReaderActionsPageViewModel>, ISettingsPageBarSource
{
    public string? BarActionTitle => Translator.Buttons_Save;

    public WinoIconGlyph BarActionGlyph => WinoIconGlyph.None;

    public void InvokeBarAction()
    {
        if (VM.ApplyCommand.CanExecute(null)) VM.ApplyCommand.Execute(null);
    }

    private WinoSettingsGroup? _toolbar;
    private BindingScope _rowScope = new();
    private DiscardBackCallback? _back;

    protected override void BuildPage()
    {
        var vm = VM;

        _back = new DiscardBackCallback(ConfirmDiscardThenBack);
        RequireActivity().OnBackPressedDispatcher.AddCallback(ViewLifecycleOwner, _back);
        Bind.Bind(vm, nameof(vm.IsDirty), s => s.IsDirty, dirty => { if (_back is not null) _back.Enabled = dirty; });
        Bindings.Own(new ActionDisposable(() => _back?.Remove()));

        AddGroup(null,
            Card(Translator.Mobile_ReaderActions_ShowLabels, null, WinoIconGlyph.None,
                Bind.Switch(vm, nameof(vm.ShowActionLabels), s => s.ShowActionLabels, (s, v) => s.ShowActionLabels = v, Translator.Mobile_ReaderActions_ShowLabels)));

        _toolbar = AddGroup(Translator.Mobile_ReaderActions_Toolbar);
        _toolbar.Footer = Translator.Mobile_ReaderActions_Footer;
        Bindings.Own(new ActionDisposable(() => _rowScope.Dispose()));
        Bind.Collection(vm.Items, RebuildRows);

        var unsaved = Caption(Translator.ReaderActions_UnsavedChanges);
        Bind.Visible(unsaved, vm, nameof(vm.IsDirty), s => s.IsDirty);
        AddGroup(null,
            ActionCard(Translator.Buttons_Discard, vm.DiscardCommand),
            ActionCard(Translator.ReaderActions_ResetToDefault, vm.ResetToDefaultCommand));
        Add(unsaved);
    }

    /// <summary>Back with unsaved changes asks first; Discard drops them and then leaves the page.</summary>
    private void ConfirmDiscardThenBack()
    {
        new MaterialAlertDialogBuilder(Ctx)
            .SetTitle(Translator.Mobile_ReaderActions_DiscardTitle)
            .SetMessage(Translator.Mobile_ReaderActions_DiscardMessage)
            .SetNegativeButton(Translator.Buttons_Cancel, (_, _) => { })
            .SetPositiveButton(Translator.Buttons_Discard, (_, _) =>
            {
                if (VM.DiscardCommand.CanExecute(null)) VM.DiscardCommand.Execute(null);
                if (_back is not null) _back.Enabled = false;
                RequireActivity().OnBackPressedDispatcher.OnBackPressed();
            })
            .Show();
    }

    private sealed class DiscardBackCallback(Action handle) : OnBackPressedCallback(false)
    {
        public override void HandleOnBackPressed() => handle();
    }

    /// <summary>Rows bind to their items; a changed collection rebuilds them under a fresh scope.</summary>
    private void RebuildRows()
    {
        if (_toolbar is null) return;
        _rowScope.Dispose();
        _rowScope = new BindingScope();
        var rows = Bind.Child(_rowScope);
        _toolbar.Clear();
        var items = VM.Items;
        for (int index = 0; index < items.Count; index++)
            _toolbar.Add(ActionRow(rows, items[index], index, items.Count));
    }

    /// <summary>One action row: the glyph (both for a toggle), the title, the "show in bar" switch and the reorder menu.</summary>
    private View ActionRow(SettingsBinder rows, ReaderCommandLayoutItemViewModel item, int index, int count)
    {
        var row = AccountSettingsParts.HRow(Ctx);
        row.SetMinimumHeight(WinoTokens.Px(Ctx, Resource.Dimension.wino_size_touch_large));

        var icons = AccountSettingsParts.HRow(Ctx);
        icons.AddView(AccountSettingsParts.Glyph(Ctx, item.Icon, Resource.Dimension.wino_glyph_m));
        if (item.HasSecondIcon)
            icons.AddView(AccountSettingsParts.Glyph(Ctx, item.SecondIcon, Resource.Dimension.wino_glyph_m), AccountSettingsParts.RowItem(Ctx, marginStart: Resource.Dimension.wino_space_xs));
        row.AddView(icons);

        var title = AccountSettingsParts.Label(Ctx, item.Title, WinoTextStyle.Body, maxLines: 2);
        title.TextAlignment = global::Android.Views.TextAlignment.ViewStart;
        var titleLayout = AccountSettingsParts.RowItem(Ctx, weight: 1, marginStart: Resource.Dimension.wino_space_m);
        titleLayout.MarginEnd = WinoTokens.Px(Ctx, Resource.Dimension.wino_space_m);
        row.AddView(title, titleLayout);

        row.AddView(rows.Switch(item, nameof(item.IsVisible), s => s.IsVisible, (s, v) => s.IsVisible = v, item.VisibilityAutomationName));
        rows.Bind(item, nameof(item.IsVisible), s => s.IsVisible, visible =>
        {
            icons.Alpha = visible ? 1f : 0.55f;
            title.Alpha = visible ? 1f : 0.55f;
        });

        var reorder = AccountSettingsParts.GlyphButton(Ctx, WinoIconGlyph.ArrowSort, $"{Translator.SettingsReorderAccounts_Title}, {item.Title}");
        reorder.Enabled = count > 1;
        rows.Views.Click(reorder, () =>
        {
            var entries = new List<SettingsMenuEntry>();
            if (index > 0) entries.Add(new(Translator.MailFilters_MoveUp, () => VM.MoveItem(item, -1)));
            if (index < count - 1) entries.Add(new(Translator.MailFilters_MoveDown, () => VM.MoveItem(item, 1)));
            if (entries.Count > 0) AccountSettingsParts.ShowMenu(Ctx, reorder, entries, ReportError);
        });
        row.AddView(reorder);

        return row;
    }
}
