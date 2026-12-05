using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;
using Wino.Presentation.Bindings;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// The shared mailboxes of one Outlook account (Settings › account › Mail › Sending › Shared mailboxes; Windows
/// SharedMailboxesPage): the explanation bar, the add form (address, optional name, Add with a checking indicator and the
/// add error), then one card per mailbox with Rename and Remove, or the empty state.
/// </summary>
public sealed class SharedMailboxesPageViewController(SharedMailboxesPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<SharedMailboxesPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private readonly WinoSettingsGroup _mailboxes = new(Translator.SharedMailboxes_ListHeader);
    private NSTextField? _address;
    private BindingScope? _rowScope;

    public string? PageTitle => Translator.SharedMailboxes_Title;
    public string? PageDescription => Translator.SharedMailboxes_Description;
    public event EventHandler? PageTitleChanged { add { } remove { } }

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var info = InfoBar(WinoInfoBarSeverity.Informational, Translator.SharedMailboxes_Info_Title, Translator.SharedMailboxes_Info_Message);
        info.IsClosable = true;
        Add(info);

        var address = _address = Bind.TextField(vm, nameof(vm.Address), s => s.Address, (s, v) => s.Address = v, Translator.SharedMailboxes_AddressPlaceholder, 260);
        address.Activated += (_, _) => Add();
        Bind.Enabled(address, vm, nameof(vm.IsFormEnabled), s => s.IsFormEnabled);
        WinoAccessibility.Label(address, Translator.SharedMailboxes_AddressHeader);
        var name = Bind.TextField(vm, nameof(vm.DisplayName), s => s.DisplayName, (s, v) => s.DisplayName = v, Translator.SharedMailboxes_NamePlaceholder, 260);
        name.Activated += (_, _) => Add();
        Bind.Enabled(name, vm, nameof(vm.IsFormEnabled), s => s.IsFormEnabled);
        WinoAccessibility.Label(name, Translator.SharedMailboxes_NameHeader);

        var add = Bind.Button(Translator.Buttons_Add, vm.AddCommand, primary: true, icon: WinoIconGlyph.Add);
        var spinner = new NSProgressIndicator
        {
            Style = NSProgressIndicatorStyle.Spinning,
            ControlSize = NSControlSize.Small,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoLayout.Size(spinner, 16, 16);
        var checking = Row(spinner, Caption(Translator.SharedMailboxes_Checking));
        checking.Alignment = NSLayoutAttribute.CenterY;
        Bind.Bind(vm, nameof(vm.IsAdding), s => s.IsAdding, adding =>
        {
            checking.Hidden = !adding;
            if (adding) spinner.StartAnimation(null);
            else spinner.StopAnimation(null);
        });
        var actions = Row(add, checking);
        actions.Alignment = NSLayoutAttribute.CenterY;
        actions.EdgeInsets = new NSEdgeInsets(4, 0, 8, 0);

        AddGroup(Translator.SharedMailboxes_AddHeader,
            Card(Translator.SharedMailboxes_AddressHeader, null, WinoIconGlyph.Mail, address),
            Card(Translator.SharedMailboxes_NameHeader, null, WinoIconGlyph.Person, name));
        Add(actions);

        var error = InfoBar(WinoInfoBarSeverity.Error, Translator.SharedMailboxes_AddErrorTitle, null);
        error.IsClosable = true;
        Bind.Bind(vm, nameof(vm.AddError), s => s.AddError, text => { error.Message = text; error.Hidden = string.IsNullOrEmpty(text); });
        Add(error);

        var loading = Caption(Translator.SharedMailboxes_Loading);
        Bind.Visible(Add(loading), vm, nameof(vm.IsLoading), s => s.IsLoading);

        var empty = Card(Translator.SharedMailboxes_Empty_Title, Translator.SharedMailboxes_Empty_Description, WinoIconGlyph.People);
        Bind.Visible(Add(empty), vm, nameof(vm.IsEmptyStateVisible), s => s.IsEmptyStateVisible);

        Add(_mailboxes);
        Bind.Collection(vm.Mailboxes, Rebuild);
        Rebuild();

        EventHandler focus = (_, _) => _ = Dispatcher.ExecuteOnUIThread(FocusAddress);
        vm.AddressFocusRequested += focus;
        Bindings.Own(new ActionDisposable(() => vm.AddressFocusRequested -= focus));
#if DEBUG
        SharedMailboxesDebug.Track(vm);
#endif
    }

    private void Add()
    {
        if (ViewModel.AddCommand.CanExecute(null)) ViewModel.AddCommand.Execute(null);
    }

    private void FocusAddress()
    {
        if (_address?.Window is { } window) window.MakeFirstResponder(_address);
    }

    private void Rebuild()
    {
        _rowScope?.Dispose();
        _rowScope = Bindings.Own(new BindingScope());
        var rows = Bind.Child(_rowScope);
        _mailboxes.Clear();

        foreach (var item in ViewModel.Mailboxes.ToList())
        {
            var captured = item;
            var rename = rows.Button(string.Empty, ViewModel.RenameCommand, () => captured, icon: WinoIconGlyph.Rename);
            rename.Bordered = false;
            rename.ToolTip = Translator.FolderOperation_Rename;
            WinoAccessibility.Label(rename, item.RenameAutomationName);
            var remove = rows.Button(Translator.Buttons_Remove, ViewModel.RemoveCommand, () => captured);
            WinoAccessibility.Label(remove, item.RemoveAutomationName);
            var card = new WinoSettingsCard(item.DisplayName, item.HasSeparateName ? item.Address : null, WinoIconGlyph.People, Row(rename, remove));
            card.AccessibilityLabel = item.RowAutomationName;
            _mailboxes.Add(card);
        }
        _mailboxes.Hidden = _mailboxes.RowCount == 0;
    }
}
