using System.Windows.Input;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.Linux.Views.Common;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// Signature and encryption (Windows SignatureAndEncryptionPage): the S/MIME certificates and the OpenPGP keys, each
/// kind as one expander with its commands in the first row and one expander per certificate or key below it.
/// </summary>
internal sealed class SignatureAndEncryptionPage(SignatureAndEncryptionPageViewModel viewModel, WinoViewServices services)
    : SettingsPageView<SignatureAndEncryptionPageViewModel>(viewModel, services)
{
#if DEBUG
    internal static SignatureAndEncryptionPage? DebugCurrent { get; private set; }

    internal string DebugState() => string.Join(" || ", ((SecurityItemGroupViewModel[])[ViewModel.PersonalCertificates, ViewModel.RecipientCertificates, ViewModel.OwnKeys, ViewModel.PublicKeys])
        .Select(static group => $"{group.Id}: selecting={group.IsSelecting} selected={group.SelectedCount} "
            + string.Join(" | ", group.Items.Select(static item => $"{item.Name} <{item.Address}> {item.StatusText} {item.Summary} {item.Identifier}"))));

    /// <summary>Toggles the check box with this label or tooltip: GTK gives check buttons no AT-SPI action.</summary>
    internal bool DebugToggleCheck(string name)
    {
        if (Find(Root) is not { } check) return false;
        check.SetActive(!check.GetActive());
        return true;

        Gtk.CheckButton? Find(Gtk.Widget widget)
        {
            if (widget is Gtk.CheckButton button && button.GetMapped() && (button.GetLabel() == name || button.GetTooltipText() == name)) return button;
            for (var child = widget.GetFirstChild(); child is not null; child = child.GetNextSibling())
            {
                if (Find(child) is { } found) return found;
            }
            return null;
        }
    }
#endif

    protected override void BuildPage()
    {
        var vm = ViewModel;
#if DEBUG
        DebugCurrent = this;
        Settings.Own(new ActionDisposable(() =>
        {
            if (ReferenceEquals(DebugCurrent, this)) DebugCurrent = null;
        }));
#endif
        if (vm.IsSmimeAvailable)
        {
            AddGroup("S/MIME", ItemGroup(vm.PersonalCertificates, WinoIconGlyph.Certificate), ItemGroup(vm.RecipientCertificates, WinoIconGlyph.People));
        }

        var create = Settings.Button(Translator.SecurityItems_CreateKey, vm.CreateOpenPgpKeyCommand, suggested: true, icon: WinoIconGlyph.Add);
        Settings.Visible(create, vm, nameof(vm.CanCreateOpenPgpKey), static s => s.CanCreateOpenPgpKey);
        AddGroup("OpenPGP", ItemGroup(vm.OwnKeys, WinoIconGlyph.Key, create), ItemGroup(vm.PublicKeys, WinoIconGlyph.PeopleLink));
    }

    private Adw.ExpanderRow ItemGroup(SecurityItemGroupViewModel group, WinoIconGlyph icon, Gtk.Button? create = null)
    {
        var root = WinoSettingsRows.Expander(group.Title, group.Description, icon, group.IsExpanded);
        BindExpanded(Settings, root, group, nameof(group.IsExpanded), static g => g.IsExpanded, static (g, value) => g.IsExpanded = value);

        root.AddRow(Settings.Visible(WinoSettingsRows.Custom(GroupCommands(group, create)), group, nameof(group.IsSelecting), static g => !g.IsSelecting));
        root.AddRow(Settings.Visible(WinoSettingsRows.Custom(SelectionCommands(group)), group, nameof(group.IsSelecting), static g => g.IsSelecting));
        root.AddRow(Settings.Visible(WinoSettingsRows.Custom(WinoSettingsRows.Caption(group.EmptyText)), group, nameof(group.IsEmpty), static g => g.IsEmpty));

        var rows = new List<Adw.ExpanderRow>();
        SettingsBinder? items = null;
        Settings.Collection(group.Items, () =>
        {
            items?.Scope.Dispose();
            foreach (var row in rows) root.Remove(row);
            rows.Clear();
            var binder = items = Settings.Child();
            foreach (var item in group.Items.ToList())
            {
                var row = ItemRow(binder, item);
                rows.Add(row);
                root.AddRow(row);
            }
        });
        return root;
    }

    private Adw.WrapBox GroupCommands(SecurityItemGroupViewModel group, Gtk.Button? create)
    {
        var commands = Commands();
        if (create is not null) commands.Append(create);
        var import = Settings.Button(Translator.Buttons_Import, group.ImportCommand, icon: WinoIconGlyph.ArrowDownload);
        WinoA11y.Rename(import, group.ImportName);
        commands.Append(import);
        var select = Settings.Button(Translator.SecurityItems_Select, group.StartSelectionCommand, icon: WinoIconGlyph.MultiSelect);
        WinoA11y.Rename(select, group.SelectName);
        commands.Append(Settings.Visible(select, group, nameof(group.CanSelect), static g => g.CanSelect));
        return commands;
    }

    private Adw.WrapBox SelectionCommands(SecurityItemGroupViewModel group)
    {
        var all = Gtk.CheckButton.NewWithLabel(Translator.SecurityItems_SelectAll);
        var isApplying = false;
        void ShowState()
        {
            isApplying = true;
            all.SetInconsistent(group.AreAllSelected is null);
            all.SetActive(group.AreAllSelected == true);
            isApplying = false;
        }
        Settings.Bind(group, nameof(group.AreAllSelected), static g => g.AreAllSelected, _ => ShowState());
        Settings.Own(GtkSignals.OnToggled(all, () =>
        {
            if (isApplying) return;
            group.ToggleSelectAllCommand.Execute(null);
            ShowState();
        }));

        var count = Gtk.Label.New(string.Empty);
        count.AddCssClass("dim-label");
        Settings.Bind(group, nameof(group.SelectedText), static g => g.SelectedText, count.SetText);

        var commands = Commands();
        commands.Append(all);
        commands.Append(count);
        commands.Append(Settings.Button(Translator.Buttons_Export, group.ExportSelectedCommand, icon: WinoIconGlyph.ArrowUpload));
        commands.Append(Settings.Button(Translator.Buttons_Remove, group.RemoveSelectedCommand, destructive: true, icon: WinoIconGlyph.Delete));
        commands.Append(Settings.Button(Translator.Buttons_Cancel, group.CancelSelectionCommand));
        return commands;
    }

    private static Adw.ExpanderRow ItemRow(SettingsBinder binder, SecurityItemViewModel item)
    {
        var group = item.Group;
        var row = WinoSettingsRows.Expander(item.Name, item.HasAddress ? $"{item.Address}\n{item.Summary}" : item.Summary,
            WinoIconGlyph.None, item.IsExpanded, WinoSettingsRows.Custom(Details(binder, item)));
        WinoA11y.Rename(row, item.AutomationName);
        BindExpanded(binder, row, item, nameof(item.IsExpanded), static i => i.IsExpanded, static (i, value) => i.IsExpanded = value);

        var check = Gtk.CheckButton.New();
        check.SetValign(Gtk.Align.Center);
        check.SetTooltipText(item.Name);
        WinoA11y.Label(check, item.AutomationName);
        binder.Bind(item, nameof(item.IsSelected), static i => i.IsSelected, check.SetActive);
        binder.Own(GtkSignals.OnToggled(check, () => item.IsSelected = check.GetActive()));
        binder.Visible(check, group, nameof(group.IsSelecting), static g => g.IsSelecting);
        row.AddPrefix(check);
        WinoSettingsRows.SetGlyph(row, item.IsCertificate ? WinoIconGlyph.Certificate : WinoIconGlyph.Key);

        // An expander row lays its suffixes out from the end, so they are added in reverse reading order.
        var more = WinoSettingsRows.Suffix(row, WinoSettingsRows.GlyphButton(WinoIconGlyph.More, item.MoreActionsName));
        more.SetTooltipText(Translator.SecurityItems_MoreActions);
        WinoA11y.HasPopup(more);
        binder.Own(GtkSignals.OnClicked(more, () => ShowMenu(more, item)));
        binder.Visible(more, group, nameof(group.IsSelecting), static g => !g.IsSelecting);
        WinoSettingsRows.Suffix(row, new StatusLabel(item.StatusText, item.Tone).Root);
        return row;
    }

    private static void ShowMenu(Gtk.Widget anchor, SecurityItemViewModel item)
    {
        var menu = WinoMenus.Create().Item(item.ExportText, () => Execute(item.ExportCommand, item), icon: WinoIconGlyph.ArrowUpload);
        if (item.CanBackUp) menu.Item(Translator.SecurityItems_BackUpPrivateKey, () => Execute(item.BackUpCommand, item), icon: WinoIconGlyph.Save);
        menu.Item(item.CopyText, () => Execute(item.CopyCommand, item), icon: WinoIconGlyph.Copy)
            .Separator()
            .Item(Translator.Buttons_Remove, () => Execute(item.RemoveCommand, item), icon: WinoIconGlyph.Delete, destructive: true);
        ContextMenu.Show(anchor, menu.Build());
    }

    private static void Execute(ICommand command, SecurityItemViewModel item)
    {
        if (command.CanExecute(item)) command.Execute(item);
    }

    private static Gtk.Box Details(SettingsBinder binder, SecurityItemViewModel item)
    {
        var values = Gtk.Grid.New();
        values.SetColumnSpacing(18);
        values.SetRowSpacing(6);
        var line = 0;
        void Add(string label, string text, bool isIdentifier = false)
        {
            var name = Gtk.Label.New(label);
            name.AddCssClass("dim-label");
            name.SetXalign(0);
            name.SetValign(Gtk.Align.Start);
            var value = Gtk.Label.New(text);
            value.SetSelectable(true);
            value.SetXalign(0);
            value.SetHexpand(true);
            value.SetWrap(true);
            value.SetWrapMode(Pango.WrapMode.WordChar);
            if (isIdentifier) value.AddCssClass("monospace");
            WinoA11y.Description(value, label);
            values.Attach(name, 0, line, 1, 1);
            values.Attach(value, 1, line++, 1, 1);
        }

        if (item.HasAddress) Add(Translator.SecurityItems_Address, item.Address);
        if (item.HasIssuer) Add(Translator.SecurityItems_IssuedBy, item.Issuer);
        Add(item.StartLabel, item.StartText);
        Add(Translator.SecurityItems_Expires, item.ExpiresText);
        Add(item.IdentifierLabel, item.DisplayIdentifier, isIdentifier: true);

        var commands = Commands();
        commands.Append(binder.Button(item.ExportText, item.ExportCommand, () => item, icon: WinoIconGlyph.ArrowUpload));
        if (item.CanBackUp) commands.Append(binder.Button(Translator.SecurityItems_BackUpPrivateKey, item.BackUpCommand, () => item, icon: WinoIconGlyph.Save));
        commands.Append(binder.Button(item.CopyText, item.CopyCommand, () => item, icon: WinoIconGlyph.Copy));
        commands.Append(binder.Button(Translator.Buttons_Remove, item.RemoveCommand, () => item, destructive: true, icon: WinoIconGlyph.Delete));

        var content = Gtk.Box.New(Gtk.Orientation.Vertical, 12);
        content.Append(values);
        content.Append(commands);
        return content;
    }

    private static Adw.WrapBox Commands()
    {
        var box = Adw.WrapBox.New();
        box.SetChildSpacing(8);
        box.SetLineSpacing(8);
        return box;
    }

    private static void BindExpanded<T>(SettingsBinder binder, Adw.ExpanderRow row, T source, string property, Func<T, bool> read, Action<T, bool> write)
        where T : System.ComponentModel.INotifyPropertyChanged
    {
        binder.Bind(source, property, read, row.SetExpanded);
        binder.Own(GtkSignals.OnNotify(row, "expanded", () => write(source, row.GetExpanded())));
    }
}
