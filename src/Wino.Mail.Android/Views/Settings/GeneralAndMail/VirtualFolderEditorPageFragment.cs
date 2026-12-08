using Android.Views;
using Android.Widget;
using Google.Android.Material.Dialog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Android.Views.Settings.Accounts;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;
using ActionDisposable = Wino.Mail.Android.Infrastructure.ActionDisposable;

namespace Wino.Mail.Android.Views.Settings.GeneralAndMail;

/// <summary>
/// The virtual folder editor (Windows VirtualFolderEditorPage, design boards 4 and 5; modelled on the mail filter editor):
/// "Start from" presets for a new folder, the name, the icon and colors preview with Change, Sources (All accounts or the
/// chosen accounts, the folders choice with "Folders named" and its "?" hint, or the picked folders, and Include Junk,
/// Deleted and Drafts), Conditions (Match and the condition rows), the summary sentence, and Delete for an existing
/// folder. Save is the bar action. Navigation parameter: <see cref="VirtualFolderEditorNavigationParameter"/>. Condition
/// and source rows are in VirtualFolderEditorPageFragment.Rows.cs.
/// </summary>
public sealed partial class VirtualFolderEditorPageFragment : SettingsPageFragment<VirtualFolderEditorPageViewModel>, ISettingsPageTitleSource, ISettingsPageBarSource
{
    private const string TitleKey = "VirtualFolderEditor.Title";

    public string? PageTitle => Entry?.Parameter is VirtualFolderEditorNavigationParameter { VirtualFolderId: not null }
        ? Entry.State.TryGetValue(TitleKey, out var title) ? title as string : null
        : Translator.VirtualFolderEditor_NewTitle;

    public string? BarActionTitle => Translator.Buttons_Save;

    public WinoIconGlyph BarActionGlyph => WinoIconGlyph.None;

    public void InvokeBarAction() => AccountSettingsParts.Run(VM.SaveAsync(), ReportError);

    protected override void BuildPage()
    {
        var vm = VM;
        Bindings.Own(new ActionDisposable(() =>
        {
            _conditionScope?.Dispose();
            _accountScope?.Dispose();
            _pickedScope?.Dispose();
        }));

        // The title names the folder being edited as it was loaded.
        Bind.Bind(vm, nameof(vm.Name), s => s.Name, name =>
        {
            if (Entry is { } entry && entry.Parameter is VirtualFolderEditorNavigationParameter { VirtualFolderId: not null }
                && vm.IsEditing && !entry.State.ContainsKey(TitleKey) && !string.IsNullOrWhiteSpace(name))
            {
                entry.State[TitleKey] = name;
                UpdateTitle();
            }
        });

        var presets = Add(PresetsGroup());
        Bind.Visible(presets, vm, nameof(vm.IsNew), s => s.IsNew);

        var name = Bind.TextField(vm, nameof(vm.Name), s => s.Name, (s, v) => s.Name = v, Translator.VirtualFolderEditor_FolderNamePlaceholder);
        name.ContentDescription = Translator.VirtualFolderEditor_FolderName;
        var nameCard = StackedCard(Translator.VirtualFolderEditor_FolderName, null, WinoIconGlyph.Tag, name);
        AddGroup(null, nameCard, AppearanceCard());

        Add(SourcesGroup());
        Add(ConditionsGroup());
        Add(SummaryStrip());

        var delete = ActionCard(Translator.VirtualFolderEditor_Delete, () => AccountSettingsParts.Run(vm.DeleteAsync(), ReportError), destructive: true);
        var deleteGroup = AddGroup(null, delete);
        Bind.Visible(deleteGroup, vm, nameof(vm.IsExisting), s => s.IsExisting);
        AddGroup(null, ActionCard(Translator.Buttons_Cancel, vm.Cancel));
    }

    /// <summary>
    /// "Start from": the six starting points of a new virtual folder as tiles (Windows: a 3 x 2 grid): three columns where
    /// each tile gets its minimum width (tablets, landscape), else two.
    /// </summary>
    private WinoSettingsGroup PresetsGroup()
    {
        var vm = VM;
        var group = new WinoSettingsGroup(Ctx, Translator.VirtualFolderEditor_StartFrom);
        var grid = new Wino.Mail.Controls.Android.Common.WinoUniformGrid(Ctx)
        {
            Spacing = WinoTokens.Px(Ctx, Resource.Dimension.wino_space_s),
            MinItemWidth = WinoTokens.Px(Ctx, Resource.Dimension.wino_vf_preset_tile_min_width),
            MaxColumns = 3,
            ContentDescription = Translator.VirtualFolderEditor_StartFrom
        };
        foreach (var preset in vm.Presets)
        {
            var glyph = AccountSettingsParts.Glyph(Ctx, preset.Glyph, Resource.Dimension.wino_glyph_l, WinoColors.AccentText(Ctx), colorful: false);
            var title = Text(preset.Title, WinoTextStyle.BodyStrong, maxLines: 3);
            title.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
            var description = Text(preset.Description, WinoTextStyle.Caption, maxLines: 3);
            description.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
            description.SetTextColor(WinoColors.SecondaryText(Ctx));
            var header = AccountSettingsParts.HRow(Ctx);
            header.AddView(glyph);
            header.AddView(title, AccountSettingsParts.RowItem(Ctx, weight: 1, marginStart: Resource.Dimension.wino_space_s));
            var content = Stack(Resource.Dimension.wino_space_2xs, header, description);
            var tile = new VirtualFolderTile(Ctx, content, checkable: false) { ContentDescription = $"{preset.Title}, {preset.Description}" };
            Bind.Views.Click(tile, () => vm.ApplyPreset(preset));
            grid.AddView(tile, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        group.Add(grid);
        return group;
    }

    /// <summary>
    /// "Icon and colors": the row shows the folder's icon (in its text color) and whether it uses custom colors; a tap
    /// opens the icon and colors dialog.
    /// </summary>
    private View AppearanceCard()
    {
        var vm = VM;
        var card = NavigationCard(Translator.VirtualFolderEditor_IconAndColors, null, vm.Glyph,
            () => AccountSettingsParts.Run(vm.ChooseIconAndColorsAsync(), ReportError));
        card.ShowsChevron = false;
        void Refresh()
        {
            card.HeaderIcon = vm.Glyph;
            card.Value = vm.AppearanceStatusText;
        }
        Bind.Bind(vm, nameof(vm.Glyph), s => s.Glyph, _ => Refresh());
        Bind.Bind(vm, nameof(vm.TextColorHex), s => s.TextColorHex, _ => Refresh());
        Bind.Bind(vm, nameof(vm.AppearanceStatusText), s => s.AppearanceStatusText, _ => Refresh());
        return card;
    }

    /// <summary>The summary sentence under the blocks (Windows SubtleFillColorSecondary strip).</summary>
    private View SummaryStrip()
    {
        var vm = VM;
        var row = AccountSettingsParts.HRow(Ctx);
        row.SetGravity(GravityFlags.Top);
        row.AddView(AccountSettingsParts.Glyph(Ctx, WinoIconGlyph.Info, Resource.Dimension.wino_glyph_s, WinoColors.AccentText(Ctx), colorful: false));
        var text = Bind.Label(vm, nameof(vm.SummaryText), s => s.SummaryText, WinoTextStyle.Description, maximumLines: 0);
        row.AddView(text, AccountSettingsParts.RowItem(Ctx, weight: 1, marginStart: Resource.Dimension.wino_space_sm));
        WinoTokens.Pad(row, Resource.Dimension.wino_space_ml, Resource.Dimension.wino_space_m, Resource.Dimension.wino_space_ml, Resource.Dimension.wino_space_m);
        row.Background = AccountSettingsParts.Surface(Ctx, WinoColors.SubtleFill(Ctx), null);
        if (row.LayoutParameters is LinearLayout.LayoutParams layout) layout.TopMargin = WinoTokens.Px(Ctx, Resource.Dimension.wino_space_s);
        Bind.Visible(row, vm, nameof(vm.SummaryText), s => !string.IsNullOrWhiteSpace(s.SummaryText));
        return row;
    }

    /// <summary>
    /// The "?" hint of "Folders named": the folders the name matches now in the chosen accounts, then the matching rule
    /// (Windows flyout; a dialog on Android).
    /// </summary>
    private async Task ShowMatchingFoldersAsync()
    {
        var vm = VM;
        await vm.LoadMatchingFoldersAsync();
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            if (Bindings.IsDisposed || Activity is null) return;
            var lines = new List<string>();
            if (vm.HasMatchingFolders)
            {
                lines.Add(Translator.VirtualFolderEditor_NamedFoldersFound);
                lines.AddRange(vm.MatchingFolders.Select(folder => $"• {folder.FolderName} · {folder.AccountName}"));
            }
            else
            {
                lines.Add(Translator.VirtualFolderEditor_NamedFoldersNoneFound);
            }
            lines.Add(string.Empty);
            lines.Add(Translator.VirtualFolderEditor_NamedFoldersRule);
            new MaterialAlertDialogBuilder(Activity)
                .SetTitle(Translator.VirtualFolderEditor_NamedFoldersHintButton)!
                .SetMessage(string.Join("\n", lines))!
                .SetPositiveButton(Translator.Buttons_Close, (_, _) => { })!
                .Show();
        });
    }
}
