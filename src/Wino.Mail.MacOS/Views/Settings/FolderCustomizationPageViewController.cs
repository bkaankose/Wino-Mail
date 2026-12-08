using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.MacOS.Views.Shell;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Customize folder list (Manage accounts › account › Customize folder list, Windows
/// FolderCustomizationPage): the account line with Reset to defaults, then Pinned, Categories (Gmail
/// only) and More as expanded sections. Each folder row has a drag handle, the special-folder glyph,
/// the name, System and Hidden tags, Rename, the hide toggle and Pin to top / Move to More. Rows reorder by
/// drag inside a section and move between Pinned and More by drag; every change persists at once.
/// </summary>
public sealed class FolderCustomizationPageViewController(FolderCustomizationPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<FolderCustomizationPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private const string PinnedKey = "pinned";
    private const string CategoriesKey = "categories";
    private const string MoreKey = "more";
    private const string VirtualKey = "virtual";
    private const double RowHeight = 38;

    private readonly SettingsDragGroup _group = new();
    private readonly Dictionary<string, (SettingsDragList<FolderCustomizationItemViewModel> List, ObservableCollection<FolderCustomizationItemViewModel> Items, NSTextField Count)> _sections = [];

    public string? PageTitle => Translator.FolderCustomization_Title;
    public event EventHandler? PageTitleChanged;

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var account = Bind.Label(vm, nameof(vm.AccountName), s => s.AccountName, WinoStyle.BodyStrong, WinoStyle.PrimaryText);
        var description = WinoStyle.Label(Translator.FolderCustomization_Description, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0);
        description.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        var text = WinoLayout.VStack(2, account, description);
        text.Alignment = NSLayoutAttribute.Leading;
        text.SetHuggingPriority(1, NSLayoutConstraintOrientation.Horizontal);
        var reset = Bind.Button(Translator.FolderCustomization_Reset, vm.ResetCommand, icon: WinoIconGlyph.ArrowReset);
        var header = WinoLayout.HStack(WinoStyle.Space3, text, reset);
        header.Alignment = NSLayoutAttribute.CenterY;
        // Fill gives the text column the free width, so Reset sits at the trailing edge and the description wraps there.
        header.Distribution = NSStackViewDistribution.Fill;
        reset.SetContentHuggingPriorityForOrientation(751, NSLayoutConstraintOrientation.Horizontal);
        description.WidthAnchor.ConstraintEqualTo(text.WidthAnchor).Active = true;
        header.EdgeInsets = new NSEdgeInsets(0, 1, 8, 0);
        Add(header);

        _group.CanDrop = (source, target) => ReferenceEquals(source, target)
            || (source.Key is PinnedKey or MoreKey && target.Key is PinnedKey or MoreKey);
        _group.Dropped = OnDropped;

        Add(Section(PinnedKey, vm.PinnedFolders, Translator.FolderCustomization_SectionPinned, Translator.FolderCustomization_SectionPinnedMoveDescription, WinoIconGlyph.Pin));
        var categories = Add(Section(CategoriesKey, vm.CategoryFolders, Translator.FolderCustomization_SectionCategories, Translator.FolderCustomization_SectionCategoriesDescription, WinoIconGlyph.Tag));
        Bind.Visible(categories, vm, nameof(vm.IsGmailAccount), s => s.IsGmailAccount);
        var newVirtual = SettingsBinder.CreateButton(Translator.VirtualFolders_New, icon: WinoIconGlyph.Add);
        newVirtual.ControlSize = NSControlSize.Small;
        newVirtual.Activated += (_, _) => vm.NewVirtualFolder();
        Add(Section(VirtualKey, vm.VirtualFolders, Translator.FolderCustomization_SectionVirtual, Translator.FolderCustomization_SectionVirtualDescription, WinoIconGlyph.Folder, newVirtual));
        Add(Section(MoreKey, vm.MoreFolders, Translator.FolderCustomization_SectionMore, Translator.FolderCustomization_SectionMoreDescription, WinoIconGlyph.More));

        var footer = WinoStyle.Label(Translator.FolderCustomization_Footer, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
        var footerHost = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(footer, footerHost, 6, 1, 0, 0);
        Add(footerHost);
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
    {
#if DEBUG
        // "folder-color" lists the folders with their colors; "folder-color N" runs the Nth folder's color button.
        MacDebugBridge.Register("folder-color", args =>
        {
            var folders = ViewModel.PinnedFolders.Concat(ViewModel.MoreFolders).ToList();
            if (args.Length == 0)
                return Task.FromResult(string.Join(Environment.NewLine, folders.Select((item, index) =>
                    $"{index} {item.FolderName} canColor={item.CanChangeColor} background={item.BackgroundColorHex} text={item.TextColorHex}")));
            var item = folders.ElementAtOrDefault(int.Parse(args[0]));
            if (item is null) return Task.FromResult("no folder " + args[0]);
            Run(ViewModel.ChooseFolderColorAsync(item));
            return Task.FromResult("opened " + item.FolderName);
        });
#endif
        return ViewModel.InitializeAsync(mode, parameter);
    }

    private WinoSettingsExpander Section(string key, ObservableCollection<FolderCustomizationItemViewModel> items, string title, string description, WinoIconGlyph icon, NSView? action = null)
    {
        var count = Caption(string.Empty);
        NSView trailing = count;
        if (action is not null)
        {
            var stack = WinoLayout.HStack(WinoStyle.Space2, count, action);
            stack.Alignment = NSLayoutAttribute.CenterY;
            trailing = stack;
        }
        var expander = new WinoSettingsExpander(title, description, icon, trailing, isExpanded: true);
        var list = new SettingsDragList<FolderCustomizationItemViewModel>(key, items, _group, (item, _) => FolderRow(key, item), RowHeight);
        list.SetEmptyView(EmptyZone(), 48);
        expander.Add(list, 0, 0, 0, 0);
        _sections[key] = (list, items, count);
        Bindings.Own(list.Observe(items, Dispatcher, () => UpdateCount(key)));
        Bindings.Own(ObserveFolderNames(key, items));
        return expander;
    }

    /// <summary>
    /// Redraws a row when its name or color changes: a display name saves at once, a server rename lands after synchronization.
    /// </summary>
    private IDisposable ObserveFolderNames(string key, ObservableCollection<FolderCustomizationItemViewModel> items)
    {
        var observed = new HashSet<FolderCustomizationItemViewModel>();
        PropertyChangedEventHandler nameChanged = (sender, args) =>
        {
            if (args.PropertyName is nameof(FolderCustomizationItemViewModel.FolderName) or nameof(FolderCustomizationItemViewModel.BackgroundColorHex)
                    or nameof(FolderCustomizationItemViewModel.CanMoveUp) or nameof(FolderCustomizationItemViewModel.CanMoveDown)
                    or nameof(FolderCustomizationItemViewModel.IsHidden)
                && sender is FolderCustomizationItemViewModel item)
                _ = Dispatcher.ExecuteOnUIThread(() => _sections[key].List.ReloadRow(item));
        };

        void Sync()
        {
            foreach (var item in observed.Where(item => !items.Contains(item)).ToList())
            {
                item.PropertyChanged -= nameChanged;
                observed.Remove(item);
            }

            foreach (var item in items.Where(observed.Add))
                item.PropertyChanged += nameChanged;
        }

        NotifyCollectionChangedEventHandler collectionChanged = (_, _) => Sync();
        items.CollectionChanged += collectionChanged;
        Sync();

        return new ActionDisposable(() =>
        {
            items.CollectionChanged -= collectionChanged;
            foreach (var item in observed) item.PropertyChanged -= nameChanged;
            observed.Clear();
        });
    }

    /// <summary>The empty section: a dashed drop zone inset inside the section body.</summary>
    private static NSView EmptyZone()
    {
        var host = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(new DashedDropZoneView(Translator.FolderCustomization_EmptySection), host, 8, 14, 8, 12);
        return host;
    }

    private void UpdateCount(string key)
    {
        var (_, items, count) = _sections[key];
        var hidden = items.Count(item => item.IsHidden);
        var text = string.Format(Translator.FolderCustomization_FolderCountFormat, items.Count);
        if (hidden > 0) text += " · " + string.Format(Translator.FolderCustomization_HiddenCountFormat, hidden);
        count.StringValue = text;
    }

    /// <summary>
    /// One 38pt folder row: hairline above, drag handle, glyph, name, tags, Rename, hide toggle, then the pin
    /// action (Pinned: Move to More, More: Pin to top, Categories: an empty slot). Hidden rows dim to 55%.
    /// </summary>
    private NSView FolderRow(string key, FolderCustomizationItemViewModel item)
    {
        var row = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        var separator = new WinoSeparator { Fill = WinoSettingsStyle.CardStroke };
        row.AddSubview(separator);

        var handle = new WinoIconView(WinoIconGlyph.ReOrderDotsVertical, 14, WinoStyle.TertiaryText);
        WinoLayout.Size(handle, 14, 14);
        var icon = new WinoIconView(item.Glyph, 16);
        WinoLayout.Size(icon, 16, 16);
        var name = WinoStyle.Label(item.FolderName, WinoStyle.Body, WinoStyle.PrimaryText);
        name.LineBreakMode = NSLineBreakMode.TruncatingTail;
        name.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        name.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);

        if (item.IsVirtual) icon.Tint = WinoStyle.FromHexString(item.TextColorHex) ?? WinoStyle.Accent;
        NSView title = item.HasColor ? ColoredName(item, name) : name;
        if (item.IsVirtual && item.Summary.Length > 0)
        {
            var summary = WinoStyle.Label(item.Summary, WinoStyle.Caption, WinoStyle.SecondaryText);
            summary.LineBreakMode = NSLineBreakMode.TruncatingTail;
            summary.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
            var lines = WinoLayout.VStack(0, title, summary);
            lines.Alignment = NSLayoutAttribute.Leading;
            lines.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
            lines.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
            title = lines;
        }
        var content = WinoLayout.HStack(WinoStyle.Space3, handle, icon, title);
        content.Alignment = NSLayoutAttribute.CenterY;
        if (title is not NSTextField) content.AddArrangedSubview(WinoLayout.Spacer());
        if (item.IsSystemFolder) content.AddArrangedSubview(SettingsRowParts.Tag(Translator.FolderCustomization_SystemTag));
        if (item.IsVirtual) content.AddArrangedSubview(SettingsRowParts.Tag(item.HasStateTag ? item.StateTag : Translator.VirtualFolderList_Tag));
        if (item.IsHidden) content.AddArrangedSubview(SettingsRowParts.Tag(Translator.FolderCustomization_HiddenTag));

        // Move up / Move down on every row (Alt+Up and Alt+Down on Windows).
        var up = new SettingsGlyphButton(WinoIconGlyph.ChevronUp, Translator.MailFilters_MoveUp) { Enabled = item.CanMoveUp };
        WinoAccessibility.Label(up, item.MoveUpAutomationName);
        up.Activated += (_, _) => Run(MoveAsync(item, -1));
        var down = new SettingsGlyphButton(WinoIconGlyph.ChevronDown, Translator.MailFilters_MoveDown) { Enabled = item.CanMoveDown };
        WinoAccessibility.Label(down, item.MoveDownAutomationName);
        down.Activated += (_, _) => Run(MoveAsync(item, 1));
        content.AddArrangedSubview(up);
        content.AddArrangedSubview(down);

        if (key == VirtualKey)
        {
            VirtualRowActions(content, item);
            return FinishRow(row, separator, content, item);
        }

        // A level of a shared tree can only be hidden; empty slots keep the buttons in their columns.
        if (item.CanChangeColor)
        {
            var color = new SettingsGlyphButton(WinoIconGlyph.Color, Translator.FolderCustomization_Color);
            WinoAccessibility.Label(color, item.ColorAutomationName);
            color.Activated += (_, _) => Run(ViewModel.ChooseFolderColorAsync(item));
            content.AddArrangedSubview(color);
        }
        else if (OffersFolderColors)
        {
            content.AddArrangedSubview(SettingsRowParts.Slot());
        }

        if (item.CanPinAndRename)
        {
            var rename = new SettingsGlyphButton(WinoIconGlyph.Rename, Translator.FolderOperation_Rename);
            rename.Activated += (_, _) => Run(ViewModel.RenameFolderAsync(item));
            content.AddArrangedSubview(rename);
        }
        else
        {
            content.AddArrangedSubview(SettingsRowParts.Slot());
        }

        var hide = new SettingsGlyphButton(WinoIconGlyph.EyeOff, item.IsHidden ? Translator.FolderCustomization_Show : Translator.FolderCustomization_Hide)
        {
            IsToggled = item.IsHidden
        };
        hide.Activated += (_, _) => ToggleHidden(key, item);
        content.AddArrangedSubview(hide);

        if (item.IsPlacedRow)
        {
            var back = new SettingsGlyphButton(WinoIconGlyph.UnPin, FolderOperationPresentation.MenuTitle(FolderOperation.MoveVirtualFolderBack));
            back.Activated += (_, _) => Run(ViewModel.MoveBackAsync(item));
            content.AddArrangedSubview(back);
        }
        else if (key == CategoriesKey || !item.CanPin)
        {
            content.AddArrangedSubview(SettingsRowParts.Slot());
        }
        else
        {
            var pinned = key == PinnedKey;
            var pin = new SettingsGlyphButton(pinned ? WinoIconGlyph.UnPin : WinoIconGlyph.Pin,
                pinned ? Translator.FolderCustomization_Unpin : Translator.FolderCustomization_Pin);
            pin.Activated += (_, _) => Run(ViewModel.TogglePinAsync(item));
            content.AddArrangedSubview(pin);
        }

        return FinishRow(row, separator, content, item);
    }

    /// <summary>The Virtual folders section's actions: Edit, Hide in this account and "Show in this account's folder list".</summary>
    private void VirtualRowActions(NSStackView content, FolderCustomizationItemViewModel item)
    {
        var edit = new SettingsGlyphButton(WinoIconGlyph.Edit, Translator.VirtualFolderList_EditButton) { Enabled = item.CanEditVirtualFolder };
        WinoAccessibility.Label(edit, item.EditAutomationName);
        edit.Activated += (_, _) => ViewModel.EditVirtualFolder(item);
        content.AddArrangedSubview(edit);

        var hide = new SettingsGlyphButton(WinoIconGlyph.EyeOff, FolderOperationPresentation.MenuTitle(FolderOperation.HideVirtualFolderInAccount))
        {
            IsToggled = item.IsHidden,
            Enabled = item.HasVirtualBlockActions || item.IsHidden
        };
        hide.Activated += (_, _) => ToggleHidden(VirtualKey, item);
        content.AddArrangedSubview(hide);

        var show = new SettingsGlyphButton(WinoIconGlyph.Pin, FolderOperationPresentation.MenuTitle(FolderOperation.ShowVirtualFolderInAccountList))
        {
            Enabled = item.HasVirtualBlockActions && !item.IsHidden
        };
        show.Activated += (_, _) => Run(ViewModel.ShowInAccountListAsync(item));
        content.AddArrangedSubview(show);
    }

    private NSView FinishRow(NSView row, NSView separator, NSStackView content, FolderCustomizationItemViewModel item)
    {
        row.AddSubview(content);
        content.TranslatesAutoresizingMaskIntoConstraints = false;
        NSLayoutConstraint.ActivateConstraints(
        [
            separator.TopAnchor.ConstraintEqualTo(row.TopAnchor),
            separator.LeadingAnchor.ConstraintEqualTo(row.LeadingAnchor),
            separator.TrailingAnchor.ConstraintEqualTo(row.TrailingAnchor),
            content.LeadingAnchor.ConstraintEqualTo(row.LeadingAnchor, 14),
            content.TrailingAnchor.ConstraintEqualTo(row.TrailingAnchor, -12),
            content.CenterYAnchor.ConstraintEqualTo(row.CenterYAnchor, 0.5f)
        ]);
        content.AlphaValue = item.IsHidden || item.IsDimmed ? 0.55f : 1;
        WinoAccessibility.Label(row, item.IsHidden ? $"{item.FolderName}, {Translator.FolderCustomization_HiddenTag}" : item.FolderName);
        return row;
    }

    private bool OffersFolderColors => ViewModel.PinnedFolders.Concat(ViewModel.MoreFolders).Concat(ViewModel.CategoryFolders).Any(static folder => folder.CanChangeColor);

    /// <summary>The name on the folder's color, as the folder list draws it.</summary>
    private static NSView ColoredName(FolderCustomizationItemViewModel item, NSTextField name)
    {
        name.TextColor = WinoStyle.FromHexString(item.TextColorHex) ?? WinoStyle.PrimaryText;
        var chip = new WinoSurfaceView { CornerRadius = 3, Fill = WinoStyle.FromHexString(item.BackgroundColorHex) };
        WinoLayout.Fill(name, chip, 1, 4, 1, 4);
        chip.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        chip.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        var host = WinoLayout.HStack(0, chip, WinoLayout.Spacer());
        host.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        host.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        return host;
    }

    private void ToggleHidden(string key, FolderCustomizationItemViewModel item)
    {
        // The ViewModel flips IsHidden before it awaits the database write, so the row can redraw now.
        var operation = ViewModel.ToggleHiddenAsync(item);
        var list = _sections[key].List;
        list.ReloadRow(item);
        UpdateCount(key);
        Run(operation);
    }

    /// <summary>Moves a row one place and announces its new position to VoiceOver.</summary>
    private async Task MoveAsync(FolderCustomizationItemViewModel item, int offset)
    {
        var announcement = await ViewModel.MoveItemAsync(item, offset);
        if (announcement is null) return;
        await Dispatcher.ExecuteOnUIThread(() => NSAccessibility.PostNotification(View.Window ?? (Foundation.NSObject)View, new Foundation.NSString("AXAnnouncementRequested"),
            Foundation.NSDictionary.FromObjectAndKey(new Foundation.NSString(announcement), NSAccessibilityNotificationUserInfoKeys.AnnouncementKey)));
    }

    private void OnDropped(ISettingsDragList source, int from, ISettingsDragList target, int to)
    {
        var sourceItems = _sections[source.Key].Items;
        var targetItems = _sections[target.Key].Items;
        if (from < 0 || from >= sourceItems.Count) return;
        // A virtual folder placed in the account's list stays among the pinned folders; Move back returns it.
        if (sourceItems[from].IsVirtual && !ReferenceEquals(sourceItems, targetItems)) return;

        if (ReferenceEquals(sourceItems, targetItems))
        {
            sourceItems.Move(from, Math.Clamp(to, 0, sourceItems.Count - 1));
        }
        else
        {
            var item = sourceItems[from];
            sourceItems.RemoveAt(from);
            targetItems.Insert(Math.Clamp(to, 0, targetItems.Count), item);
        }

        // Same as Windows ListView.DropCompleted: the collections hold the new layout, persist it.
        Run(ViewModel.PersistLayoutAsync());
    }

    private async void Run(Task operation)
    {
        try { await operation; }
        catch (Exception exception) { ReportError(exception); }
    }
}
