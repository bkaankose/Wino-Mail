using System.Windows.Input;
using AppKit;
using CoreGraphics;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;
using Wino.Presentation.Bindings;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// One list of certificates or keys on the signature and encryption page (Windows SecurityItemGroupView): an expander
/// with Select, Create and Import in its header, one row per item that opens its details, and a selection bar.
/// </summary>
internal sealed class SecurityItemGroupSection
{
    private const double LabelWidth = 112;
    private const double StatusWidth = 104;

    private readonly SecurityItemGroupViewModel _group;
    private readonly SettingsBinder _bind;
    private readonly NSStackView _rows;
    private BindingScope? _rowScope;

    public SecurityItemGroupSection(SecurityItemGroupViewModel group, WinoIconGlyph icon, SettingsBinder bind, NSView? create = null)
    {
        _group = group;
        _bind = bind;
        _rows = new NSStackView
        {
            Orientation = NSUserInterfaceLayoutOrientation.Vertical,
            Alignment = NSLayoutAttribute.Leading,
            Distribution = NSStackViewDistribution.Fill,
            Spacing = 0,
            TranslatesAutoresizingMaskIntoConstraints = false
        };

        var select = bind.Button(Translator.SecurityItems_Select, group.StartSelectionCommand, icon: WinoIconGlyph.MultiSelect);
        WinoAccessibility.Label(select, group.SelectName);
        bind.Visible(select, group, nameof(group.CanSelect), g => g.CanSelect);
        var import = bind.Button(Translator.Buttons_Import, group.ImportCommand, icon: WinoIconGlyph.ArrowDownload);
        WinoAccessibility.Label(import, group.ImportName);
        var buttons = WinoLayout.HStack(8, select);
        if (create is not null) buttons.AddArrangedSubview(create);
        buttons.AddArrangedSubview(import);

        var expander = new WinoSettingsExpander(group.Title, group.Description, icon, buttons, group.IsExpanded);
        expander.Add(_rows, 0, 0, 0, 0);
        expander.IsExpandedChanged += (_, expanded) => group.IsExpanded = expanded;
        bind.Bind(group, nameof(group.IsExpanded), g => g.IsExpanded, expanded => { if (expander.IsExpanded != expanded) expander.IsExpanded = expanded; });
        View = expander;

        bind.Collection(group.Items, Rebuild);
        bind.Bind(group, nameof(group.IsSelecting), g => g.IsSelecting, _ => Rebuild());
    }

    public NSView View { get; }

    private void Rebuild()
    {
        _rowScope?.Dispose();
        _rowScope = _bind.Scope.Own(new BindingScope());
        var rows = _bind.Child(_rowScope);

        foreach (var view in _rows.ArrangedSubviews)
        {
            _rows.RemoveArrangedSubview(view);
            view.RemoveFromSuperview();
        }

        if (_group.IsSelecting) AddRow(SelectionBar(rows));

        foreach (var item in _group.Items)
        {
            if (_rows.ArrangedSubviews.Length > 0) AddRow(new WinoSeparator { Fill = WinoSettingsStyle.CardStroke });
            if (_group.IsSelecting)
            {
                AddRow(SelectableRow(rows, item));
                continue;
            }

            var details = Details(rows, item);
            AddRow(ItemRow(rows, item));
            AddRow(details);
            rows.Visible(details, item, nameof(item.IsExpanded), i => i.IsExpanded);
        }

        if (_group.Items.Count == 0)
        {
            var empty = WinoStyle.Label(_group.EmptyText, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0);
            empty.SetContentCompressionResistancePriority(1, NSLayoutConstraintOrientation.Horizontal);
            AddRow(Inset(empty, 14, WinoSettingsStyle.NestedIndent, 14, WinoSettingsStyle.CardPadding));
        }
    }

    private void AddRow(NSView view)
    {
        view.TranslatesAutoresizingMaskIntoConstraints = false;
        _rows.AddArrangedSubview(view);
        view.WidthAnchor.ConstraintEqualTo(_rows.WidthAnchor).Active = true;
    }

    private static NSView Inset(NSView view, double top, double leading, double bottom, double trailing)
    {
        var host = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        view.TranslatesAutoresizingMaskIntoConstraints = false;
        WinoLayout.Fill(view, host, top, leading, bottom, trailing);
        return host;
    }

    private static string Description(SecurityItemViewModel item)
        => item.HasAddress ? $"{item.Address}  ·  {item.Summary}" : item.Summary;

    private static StatusLabelView Status(SecurityItemViewModel item)
    {
        var status = new StatusLabelView(item.StatusText, item.Tone);
        status.WidthAnchor.ConstraintGreaterThanOrEqualTo((nfloat)StatusWidth).Active = true;
        return status;
    }

    private static WinoSettingsCard ItemRow(SettingsBinder rows, SecurityItemViewModel item)
    {
        var more = new SettingsGlyphButton(WinoIconGlyph.More, item.MoreActionsName) { ToolTip = Translator.SecurityItems_MoreActions };
        rows.OnActivated(more, () => ShowMenu(more, item));
        var card = new WinoSettingsCard(item.Name, Description(item), item.IsCertificate ? WinoIconGlyph.Certificate : WinoIconGlyph.Key,
            WinoLayout.HStack(8, Status(item), more))
        {
            IsNested = true,
            IsClickable = true,
            IsExpanderHeader = true
        };
        card.AccessibilityLabel = item.AutomationName;
        EventHandler toggle = (_, _) => item.IsExpanded = !item.IsExpanded;
        card.Activated += toggle;
        rows.Scope.Own(new SettingsDisposable(() => card.Activated -= toggle));
        rows.Bind(item, nameof(item.IsExpanded), i => i.IsExpanded, expanded => card.IsExpanded = expanded);
        return card;
    }

    private static WinoSettingsCard SelectableRow(SettingsBinder rows, SecurityItemViewModel item)
    {
        var box = rows.Checkbox(item, string.Empty, nameof(item.IsSelected), i => i.IsSelected, (i, value) => i.IsSelected = value);
        WinoAccessibility.Label(box, item.AutomationName);
        var slot = WinoLayout.Size(new NSView(), WinoSettingsStyle.IconSize, WinoSettingsStyle.IconSize);
        slot.AddSubview(box);
        box.CenterXAnchor.ConstraintEqualTo(slot.CenterXAnchor).Active = true;
        box.CenterYAnchor.ConstraintEqualTo(slot.CenterYAnchor).Active = true;
        var card = new WinoSettingsCard(item.Name, Description(item), WinoIconGlyph.None, Status(item))
        {
            LeadingView = slot,
            IsNested = true,
            IsClickable = true,
            ShowsChevron = false
        };
        card.AccessibilityLabel = item.AutomationName;
        EventHandler toggle = (_, _) => item.IsSelected = !item.IsSelected;
        card.Activated += toggle;
        rows.Scope.Own(new SettingsDisposable(() => card.Activated -= toggle));
        return card;
    }

    private NSView SelectionBar(SettingsBinder rows)
    {
        var all = WinoCheckbox.Create(_group.SelectedText);
        all.AllowsMixedState = true;
        WinoAccessibility.Label(all, Translator.SecurityItems_SelectAll);
        // AppKit moves the box to its next state by itself, so the state of the list is always put back.
        void Refresh() => all.State = _group.AreAllSelected switch { true => NSCellStateValue.On, false => NSCellStateValue.Off, _ => NSCellStateValue.Mixed };
        rows.OnActivated(all, () => { _group.ToggleSelectAllCommand.Execute(null); Refresh(); });
        rows.Bind(_group, nameof(_group.AreAllSelected), g => g.AreAllSelected, _ => Refresh());
        rows.Bind(_group, nameof(_group.SelectedText), g => g.SelectedText, text => all.Title = text);

        var bar = WinoLayout.HStack(8, all, WinoLayout.Spacer(),
            rows.Button(Translator.Buttons_Export, _group.ExportSelectedCommand),
            rows.Button(Translator.Buttons_Remove, _group.RemoveSelectedCommand),
            rows.Button(Translator.Buttons_Cancel, _group.CancelSelectionCommand));
        var surface = new WinoSurfaceView { Fill = WinoSettingsStyle.SubtleFill, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(bar, surface, 8, 22, 8, WinoSettingsStyle.CardPadding);
        return surface;
    }

    private static NSView Details(SettingsBinder rows, SecurityItemViewModel item)
    {
        var fields = WinoLayout.VStack(4);
        void AddField(string label, string value, bool isCode = false)
        {
            var name = WinoStyle.Label(label, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0);
            name.WidthAnchor.ConstraintEqualTo((nfloat)LabelWidth).Active = true;
            var text = WinoStyle.Label(value, isCode ? NSFont.MonospacedSystemFont(12, NSFontWeight.Regular) : WinoSettingsStyle.CardDescription, WinoStyle.PrimaryText, 0);
            text.Selectable = true;
            text.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
            text.SetContentCompressionResistancePriority(1, NSLayoutConstraintOrientation.Horizontal);
            WinoAccessibility.Label(text, $"{label}, {value}");
            var row = WinoLayout.HStack(12, name, text);
            row.Alignment = NSLayoutAttribute.FirstBaseline;
            fields.AddArrangedSubview(row);
            row.WidthAnchor.ConstraintEqualTo(fields.WidthAnchor).Active = true;
        }

        if (item.HasAddress) AddField(Translator.SecurityItems_Address, item.Address);
        if (item.HasIssuer) AddField(Translator.SecurityItems_IssuedBy, item.Issuer);
        AddField(item.StartLabel, item.StartText);
        AddField(Translator.SecurityItems_Expires, item.ExpiresText);
        AddField(item.IdentifierLabel, item.DisplayIdentifier, isCode: true);

        var buttons = WinoLayout.HStack(8, rows.Button(item.ExportText, item.ExportCommand, () => item));
        if (item.CanBackUp) buttons.AddArrangedSubview(rows.Button(Translator.SecurityItems_BackUpPrivateKey, item.BackUpCommand, () => item));
        buttons.AddArrangedSubview(rows.Button(item.CopyText, item.CopyCommand, () => item));
        buttons.AddArrangedSubview(rows.Button(Translator.Buttons_Remove, item.RemoveCommand, () => item));

        var content = WinoLayout.VStack(12, fields, buttons);
        fields.WidthAnchor.ConstraintEqualTo(content.WidthAnchor).Active = true;
        return Inset(content, 4, WinoSettingsStyle.NestedIndent, 14, WinoSettingsStyle.CardPadding);
    }

    private static void ShowMenu(NSButton button, SecurityItemViewModel item)
    {
        var menu = new NSMenu { AutoEnablesItems = false };
        void Add(string title, WinoIconGlyph glyph, ICommand command)
            => menu.AddItem(new NSMenuItem(title, (_, _) => { if (command.CanExecute(item)) command.Execute(item); }) { Image = WinoIcons.Image(glyph, 14) });

        Add(item.ExportText, WinoIconGlyph.ArrowUpload, item.ExportCommand);
        if (item.CanBackUp) Add(Translator.SecurityItems_BackUpPrivateKey, WinoIconGlyph.Save, item.BackUpCommand);
        Add(item.CopyText, WinoIconGlyph.Copy, item.CopyCommand);
        menu.AddItem(NSMenuItem.SeparatorItem);
        Add(Translator.Buttons_Remove, WinoIconGlyph.Delete, item.RemoveCommand);
        menu.PopUpMenu(null, new CGPoint(0, button.IsFlipped ? button.Bounds.Height + 4 : -4), button);
    }
}
