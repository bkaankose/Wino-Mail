using Android.Views;
using Android.Widget;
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
/// Settings › Mail › Virtual folders (Windows VirtualFoldersPage, design board "Settings list"): the page sentence, then
/// every virtual folder in the one order the Mail pane shows them in. Each card has the icon and the name in the folder's
/// colors, the summary line, and Move up, Move down, Edit and Delete; a tap on the card edits it. New virtual folder is
/// the page's bar action; with no virtual folders the empty illustration offers it.
/// </summary>
public sealed class VirtualFoldersPageFragment : SettingsPageFragment<VirtualFoldersPageViewModel>, ISettingsPageTitleSource, ISettingsPageBarSource
{
    private WinoSettingsGroup? _group;
    private BindingScope? _rowScope;
    private bool _rebuildQueued;

    public string? PageTitle => Translator.VirtualFolders_Title;

    public string? BarActionTitle => Translator.VirtualFolders_New;

    public WinoIconGlyph BarActionGlyph => WinoIconGlyph.Add;

    public void InvokeBarAction() => VM.Create();

    protected override void BuildPage()
    {
        var vm = VM;
        Bindings.Own(new ActionDisposable(() => _rowScope?.Dispose()));

        var intro = AddIntro(Translator.VirtualFolders_PageDescription);
        intro.Visibility = ViewStates.Visible;

        var empty = Add(EmptyState());
        if (empty.LayoutParameters is LinearLayout.LayoutParams emptyLayout) emptyLayout.TopMargin = WinoTokens.Px(Ctx, Resource.Dimension.wino_space_m);

        _group = Add(Group(null));
        _group.Footer = Translator.VirtualFolders_OrderHint;
        Bind.Visible(_group, vm, nameof(vm.IsEmpty), s => !s.IsEmpty);

        Bind.Collection(vm.Folders, QueueRebuild);
    }

    private View EmptyState()
    {
        var vm = VM;
        var title = Text(Translator.VirtualFolders_Empty, WinoTextStyle.BodyLargeStrong);
        title.Gravity = GravityFlags.Center;
        var text = Text(Translator.VirtualFolders_EmptyDescription, WinoTextStyle.Description);
        text.Gravity = GravityFlags.Center;
        var create = Bind.Button(Translator.VirtualFolders_New, vm.Create);

        var stack = AccountSettingsParts.VColumn(Ctx);
        stack.SetGravity(GravityFlags.CenterHorizontal);
        stack.AddView(AccountSettingsParts.Glyph(Ctx, WinoIconGlyph.Folder, Resource.Dimension.wino_glyph_hero, WinoColors.SecondaryText(Ctx)));
        stack.AddView(title, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { TopMargin = WinoTokens.Px(Ctx, Resource.Dimension.wino_space_s) });
        stack.AddView(text, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { TopMargin = WinoTokens.Px(Ctx, Resource.Dimension.wino_space_s) });
        stack.AddView(create, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { TopMargin = WinoTokens.Px(Ctx, Resource.Dimension.wino_space_m) });
        WinoTokens.Pad(stack, Resource.Dimension.wino_space_2xl, Resource.Dimension.wino_space_5xl, Resource.Dimension.wino_space_2xl, Resource.Dimension.wino_space_5xl);
        stack.Background = AccountSettingsParts.Surface(Ctx, WinoColors.CardFill(Ctx), WinoColors.CardStroke(Ctx));
        Bind.Visible(stack, vm, nameof(vm.IsEmpty), s => s.IsEmpty);
        return stack;
    }

    private void QueueRebuild()
    {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        Page.Post(() =>
        {
            _rebuildQueued = false;
            if (!Bindings.IsDisposed) Rebuild();
        });
    }

    private void Rebuild()
    {
        if (_group is null) return;
        _rowScope?.Dispose();
        _rowScope = new BindingScope();
        var rows = Bind.Child(_rowScope);
        _group.Clear();
        foreach (var item in VM.Folders.ToList()) _group.Add(FolderCard(rows, item));
    }

    /// <summary>One virtual folder: icon, name in its colors and the summary, then Move up, Move down, Edit and Delete.</summary>
    private View FolderCard(SettingsBinder rows, VirtualFolderListItemViewModel item)
    {
        var top = AccountSettingsParts.HRow(Ctx);
        var glyph = AccountSettingsParts.Glyph(Ctx, item.Glyph, Resource.Dimension.wino_glyph_l, WinoColors.SecondaryText(Ctx), colorful: false);
        top.AddView(glyph, AccountSettingsParts.RowItem(Ctx));

        var text = AccountSettingsParts.VColumn(Ctx);
        var name = Text(item.Name, WinoTextStyle.BodyLarge, maxLines: 1);
        var nameHost = new LinearLayout(Ctx);
        nameHost.AddView(name, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        text.AddView(nameHost);
        text.AddView(Text(item.Summary, WinoTextStyle.Description, maxLines: 2));
        top.AddView(text, AccountSettingsParts.RowItem(Ctx, weight: 1, marginStart: Resource.Dimension.wino_space_m));
        VirtualFolderViews.ApplyChip(Ctx, name, item.HasColors && !string.IsNullOrWhiteSpace(item.TextColorHex) ? glyph : null, item.TextColorHex, item.BackgroundColorHex);

        var up = IconButton(rows, WinoIconGlyph.ChevronUp, item.MoveUpAutomationName, () => AccountSettingsParts.Run(VM.MoveAsync(item, -1), ReportError));
        rows.Enabled(up, item, nameof(item.CanMoveUp), s => s.CanMoveUp);
        var down = IconButton(rows, WinoIconGlyph.ChevronDown, item.MoveDownAutomationName, () => AccountSettingsParts.Run(VM.MoveAsync(item, 1), ReportError));
        rows.Enabled(down, item, nameof(item.CanMoveDown), s => s.CanMoveDown);
        var edit = IconButton(rows, WinoIconGlyph.Edit, item.EditAutomationName, () => VM.Edit(item));
        var delete = IconButton(rows, WinoIconGlyph.Delete, item.DeleteAutomationName, () => AccountSettingsParts.Run(VM.DeleteAsync(item), ReportError));

        var buttons = AccountSettingsParts.HRow(Ctx);
        buttons.SetGravity(GravityFlags.End | GravityFlags.CenterVertical);
        foreach (var button in new View[] { up, down, edit, delete }) buttons.AddView(button, AccountSettingsParts.RowItem(Ctx, marginStart: Resource.Dimension.wino_space_3xs));

        var card = AccountSettingsParts.VColumn(Ctx);
        card.AddView(top, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        card.AddView(buttons, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = WinoTokens.Px(Ctx, Resource.Dimension.wino_space_2xs) });
        WinoTokens.Pad(card, Resource.Dimension.wino_space_l, Resource.Dimension.wino_space_s, Resource.Dimension.wino_space_s, 0);
        card.Clickable = true;
        card.Focusable = true;
        card.ContentDescription = $"{item.Name}. {item.Summary}";
        rows.Views.Click(card, () => VM.Edit(item));
        return card;
    }

    private View IconButton(SettingsBinder rows, WinoIconGlyph glyph, string label, Action activated)
    {
        var button = AccountSettingsParts.GlyphButton(Ctx, glyph, label);
        rows.Views.Click(button, activated);
        return button;
    }
}
