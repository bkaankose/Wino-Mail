using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// The shared mailboxes of one Outlook account (Settings › account › Mail › Sending › Shared mailboxes; Windows
/// SharedMailboxesPage, macOS SharedMailboxesPageViewController): the explanation bar, the add form (address, optional
/// name, Add with a checking spinner and the add error), then one row per mailbox with Rename and Remove, or the empty
/// state. The navigation parameter is the account id.
/// </summary>
internal sealed class SharedMailboxesPage(SharedMailboxesPageViewModel viewModel, WinoViewServices services)
    : SettingsPageView<SharedMailboxesPageViewModel>(viewModel, services), ISettingsPageTitleSource
{
    private WinoSettingsGroup? _mailboxes;
    private SettingsBinder? _rows;
    private Adw.EntryRow? _address;

#if DEBUG
    internal static SharedMailboxesPage? DebugCurrent { get; private set; }
#endif

    public string? PageTitle => Translator.SharedMailboxes_Title;

    public string? PageDescription => Translator.SharedMailboxes_Description;

    event EventHandler? ISettingsPageTitleSource.PageTitleChanged { add { } remove { } }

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
        var info = new WinoInfoBar(WinoInfoBarSeverity.Informational, Translator.SharedMailboxes_Info_Title, Translator.SharedMailboxes_Info_Message) { IsClosable = true };
        Settings.Own(info);
        var bars = Page.AddGroup();
        bars.HidesWhenEmpty = false;
        bars.Root.Add(info.Root);

        var address = _address = Settings.Text(vm, Translator.SharedMailboxes_AddressHeader, nameof(vm.Address), static s => s.Address, static (s, v) => s.Address = v);
        WinoSettingsRows.SetGlyph(address, WinoIconGlyph.Mail);
        address.SetInputPurpose(Gtk.InputPurpose.Email);
        Settings.Enabled(address, vm, nameof(vm.IsFormEnabled), static s => s.IsFormEnabled);
        var name = Settings.Text(vm, Translator.SharedMailboxes_NameHeader, nameof(vm.DisplayName), static s => s.DisplayName, static (s, v) => s.DisplayName = v);
        WinoSettingsRows.SetGlyph(name, WinoIconGlyph.Person);
        Settings.Enabled(name, vm, nameof(vm.IsFormEnabled), static s => s.IsFormEnabled);
        Settings.Own(GtkSignals.Connect<Adw.EntryRow>(h => address.OnEntryActivated += h, h => address.OnEntryActivated -= h, (_, _) => Add()));
        Settings.Own(GtkSignals.Connect<Adw.EntryRow>(h => name.OnEntryActivated += h, h => name.OnEntryActivated -= h, (_, _) => Add()));

        var add = Settings.Button(Translator.Buttons_Add, vm.AddCommand, suggested: true, icon: WinoIconGlyph.Add);
        var checking = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        checking.Append(Adw.Spinner.New());
        var checkingText = Gtk.Label.New(Translator.SharedMailboxes_Checking);
        checkingText.AddCssClass("dim-label");
        checking.Append(checkingText);
        Settings.Visible(checking, vm, nameof(vm.IsAdding), static s => s.IsAdding);
        var actions = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        actions.SetHalign(Gtk.Align.Start);
        actions.Append(add);
        actions.Append(checking);

        var error = WinoSettingsRows.Caption(string.Empty);
        error.AddCssClass("error");
        error.RemoveCssClass("dim-label");
        Settings.Bind(vm, nameof(vm.AddError), static s => s.AddError, text => error.SetText(text ?? string.Empty));
        Settings.Visible(error, vm, nameof(vm.HasAddError), static s => s.HasAddError);
        var footer = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        footer.Append(actions);
        footer.Append(error);

        var form = Page.AddGroup(Translator.SharedMailboxes_AddHeader);
        form.Add(address);
        form.Add(name);
        form.Add(WinoSettingsRows.Custom(footer, Translator.SharedMailboxes_AddHeader));

        var loading = WinoSettingsRows.Action(Translator.SharedMailboxes_Loading);
        loading.AddPrefix(Adw.Spinner.New());
        var empty = Adw.StatusPage.New();
        empty.SetTitle(Translator.SharedMailboxes_Empty_Title);
        empty.SetDescription(Translator.SharedMailboxes_Empty_Description);
        empty.AddCssClass("compact");
        var states = Page.AddGroup(null, null, Settings.Visible(loading, vm, nameof(vm.IsLoading), static s => s.IsLoading),
            Settings.Visible(WinoSettingsRows.Custom(empty, Translator.SharedMailboxes_Empty_Title), vm, nameof(vm.IsEmptyStateVisible), static s => s.IsEmptyStateVisible));
        Settings.Bind(vm, nameof(vm.IsEmptyStateVisible), static s => s.IsLoading || s.IsEmptyStateVisible, states.Root.SetVisible);

        _mailboxes = Page.AddGroup(Translator.SharedMailboxes_ListHeader);
        Settings.Collection(vm.Mailboxes, Rebuild);

        EventHandler focus = (_, _) => _ = Dispatcher.ExecuteOnUIThread(FocusAddress);
        vm.AddressFocusRequested += focus;
        Settings.Own(new ActionDisposable(() => vm.AddressFocusRequested -= focus));
    }

    private void Add()
    {
        var command = ViewModel.AddCommand;
        if (command.CanExecute(null)) Observe(command.ExecuteAsync(null));
    }

    private void FocusAddress()
    {
        if (!IsReleased) _address?.GrabFocus();
    }

    private void Rebuild()
    {
        if (_mailboxes is null || IsReleased) return;
        _rows?.Scope.Dispose();
        var rows = _rows = Settings.Child();
        _mailboxes.Clear();

        foreach (var item in ViewModel.Mailboxes.ToList())
        {
            var row = WinoSettingsRows.Action(item.DisplayName, item.HasSeparateName ? item.Address : null, WinoIconGlyph.People);
            var rename = WinoSettingsRows.Suffix(row, WinoSettingsRows.GlyphButton(WinoIconGlyph.Rename, item.RenameAutomationName));
            rename.AddCssClass("flat");
            rename.SetTooltipText(Translator.FolderOperation_Rename);
            rows.Own(GtkSignals.OnClicked(rename, () => Run(ViewModel.RenameCommand, item)));
            var remove = WinoSettingsRows.Suffix(row, rows.Button(Translator.Buttons_Remove, ViewModel.RemoveCommand, () => item));
            WinoA11y.Rename(remove, item.RemoveAutomationName);
            WinoA11y.Rename(row, item.RowAutomationName);
            _mailboxes.Add(row);
        }
    }

    private void Run(CommunityToolkit.Mvvm.Input.IAsyncRelayCommand<SharedMailboxItem?> command, SharedMailboxItem item)
    {
        if (command.CanExecute(item)) Observe(command.ExecuteAsync(item));
    }

#if DEBUG
    internal Adw.EntryRow? DebugAddressRow => _address;

    internal string DebugDescribe()
    {
        var vm = ViewModel;
        return $"account={vm.Account?.Address} supported={vm.IsSupported} loading={vm.IsLoading} adding={vm.IsAdding} formEnabled={vm.IsFormEnabled}"
               + $" address='{vm.Address}' name='{vm.DisplayName}' error='{vm.AddError}' count={vm.MailboxCount} empty={vm.IsEmptyStateVisible}"
               + $" focus={(_address is { } row && row.GetRoot() is Gtk.Window window && window.GetFocus() is { } focused && focused.IsAncestor(row) ? "address" : "other")}\n"
               + string.Concat(vm.Mailboxes.Select(static item => $"mailbox|{item.Address}|{item.DisplayName}|{item.RowAutomationName}\n"));
    }

    internal Task DebugAddAsync(string address, string name)
    {
        ViewModel.Address = address;
        ViewModel.DisplayName = name;
        return ViewModel.AddCommand.CanExecute(null) ? ViewModel.AddCommand.ExecuteAsync(null) : Task.CompletedTask;
    }

    internal Task DebugRenameAsync(string address)
        => ViewModel.Mailboxes.FirstOrDefault(item => string.Equals(item.Address, address, StringComparison.OrdinalIgnoreCase)) is { } item
            ? ViewModel.RenameCommand.ExecuteAsync(item)
            : throw new InvalidOperationException("no shared mailbox " + address);

    internal Task DebugRemoveAsync(string address)
        => ViewModel.Mailboxes.FirstOrDefault(item => string.Equals(item.Address, address, StringComparison.OrdinalIgnoreCase)) is { } item
            ? ViewModel.RemoveCommand.ExecuteAsync(item)
            : throw new InvalidOperationException("no shared mailbox " + address);
#endif
}
