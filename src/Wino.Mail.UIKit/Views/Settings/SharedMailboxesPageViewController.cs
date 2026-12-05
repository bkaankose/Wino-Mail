using System.Windows.Input;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Views.Dialogs;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// The shared mailboxes of one Outlook account (Account details › Mail › Shared mailboxes; Windows SharedMailboxesPage):
/// one row per mailbox (its name, the address on the second line when they differ) with Rename and Remove in the row's
/// actions menu, the empty intro, and the explanation as the last footer. Add is the bar's "+": a sheet with the address
/// and the optional name that stays open while the server is asked and shows why an add failed.
/// </summary>
public sealed class SharedMailboxesPageViewController(SharedMailboxesPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<SharedMailboxesPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private readonly WinoSettingsGroup _mailboxes = new(Translator.SharedMailboxes_ListHeader);
    private WinoSettingsPageIntro? _empty;
    private FormSheet? _addSheet;

    public string? PageTitle => Translator.SharedMailboxes_Title;
    /// <summary>The title is fixed.</summary>
    public event EventHandler? PageTitleChanged { add { } remove { } }

    protected override void BuildPage()
    {
        var vm = ViewModel;
        var add = BarButton(WinoIconGlyph.Add, Translator.SharedMailboxes_AddHeader, () => _ = ShowAddSheetAsync());
        Bind.Bind(vm, nameof(vm.IsSupported), s => s.IsSupported, supported => SetBarItemVisible(add, supported));
        Bind.Bind(vm, nameof(vm.IsFormEnabled), s => s.IsFormEnabled, enabled => add.Enabled = enabled);

        var unsupported = Banner(WinoSettingsBannerTone.Warning, null);
        Bind.Bind(vm, nameof(vm.IsSupported), s => s.IsSupported,
            supported => unsupported.Message = supported || vm.Account is null ? null : Translator.SharedMailbox_AddError_NotSupported);

        var loading = AddSection(null, null, new WinoSettingsRow(Translator.SharedMailboxes_Loading));
        Bind.Visible(loading, vm, nameof(vm.IsLoading), s => s.IsLoading);

        _empty = Intro(Translator.SharedMailboxes_Empty_Title, Translator.SharedMailboxes_Empty_Description, WinoSettingsIllustration.Empty);
        Bind.Visible(_empty, vm, nameof(vm.IsEmptyStateVisible), s => s.IsEmptyStateVisible);

        Add(_mailboxes);
        Bind.Collection(vm.Mailboxes, Rebuild);
        Rebuild();

        Add(new WinoSettingsGroup(null, Translator.SharedMailboxes_Info_Message));
    }

    protected override async Task InitializeAsync(NavigationMode mode, object? parameter)
    {
        await base.InitializeAsync(mode, parameter);
#if DEBUG
        SharedMailboxDebug.Page = this;
#endif
    }

    private void Rebuild()
    {
        _mailboxes.Clear();
        foreach (var item in ViewModel.Mailboxes.ToList())
        {
            var row = new WinoSettingsRow(item.DisplayName)
            {
                Subtitle = item.HasSeparateName ? item.Address : null,
                Trailing = ActionsButton(item),
            };
            row.AccessibilityLabel = item.RowAutomationName;
            _mailboxes.Add(row);
        }
        _mailboxes.Hidden = _mailboxes.RowCount == 0;
    }

    /// <summary>A 44pt glyph button whose menu holds Rename and Remove (the Windows row buttons), like the alias rows.</summary>
    private UIButton ActionsButton(SharedMailboxItem item)
    {
        var rename = UIAction.Create($"{Translator.FolderOperation_Rename}…", WinoIcons.Image(WinoIconGlyph.Rename, 17), null,
            _ => Execute(ViewModel.RenameCommand, item));
        var remove = UIAction.Create(Translator.Buttons_Remove, WinoIcons.Image(WinoIconGlyph.Delete, 17, WinoStyle.Critical), null,
            _ => Execute(ViewModel.RemoveCommand, item));
        remove.Attributes = UIMenuElementAttributes.Destructive;

        var button = new UIButton
        {
            ShowsMenuAsPrimaryAction = true,
            Menu = UIMenu.Create([rename, remove]),
            TranslatesAutoresizingMaskIntoConstraints = false,
        };
        button.SetImage(WinoIcons.Image(WinoIconGlyph.More, 20, WinoStyle.SecondaryText), UIControlState.Normal);
        WinoAccessibility.Label(button, $"{Translator.More}, {item.DisplayName}");
        WinoLayout.Size(button, WinoStyle.MinimumHitTarget, WinoStyle.MinimumHitTarget);
        return button;
    }

    /// <summary>
    /// The add sheet (the Windows add form): the address and the optional name, Add disabled until there is an address.
    /// Add runs the ViewModel's check with the sheet busy; a failed add keeps the sheet open with the reason under the
    /// fields, and the typed values stay in the ViewModel for the next try.
    /// </summary>
    private async Task ShowAddSheetAsync()
    {
        if (_addSheet is not null || !ViewModel.IsSupported) return;
        try
        {
            var vm = ViewModel;
            var form = _addSheet = new FormSheet(Translator.SharedMailboxes_AddHeader, Translator.SharedMailboxes_Description, Translator.Buttons_Add);
            var address = form.AddTextField(Translator.SharedMailboxes_AddressHeader, vm.Address, Translator.SharedMailboxes_AddressPlaceholder);
            address.KeyboardType = UIKeyboardType.EmailAddress;
            address.AutocapitalizationType = UITextAutocapitalizationType.None;
            address.AutocorrectionType = UITextAutocorrectionType.No;
            address.SpellCheckingType = UITextSpellCheckingType.No;
            address.TextContentType = UITextContentType.EmailAddress;
            var name = form.AddTextField(Translator.SharedMailboxes_NameHeader, vm.DisplayName, Translator.SharedMailboxes_NamePlaceholder);
            name.AutocapitalizationType = UITextAutocapitalizationType.Words;

            var checking = WinoStyle.Label(Translator.SharedMailboxes_Checking, WinoStyle.Description, WinoStyle.SecondaryText, 0);
            checking.Hidden = true;
            form.AddFullWidth(checking);

            form.CanConfirm = () => !string.IsNullOrWhiteSpace(address.Text);
            form.ConfirmAsync = async () =>
            {
                vm.Address = address.Text ?? string.Empty;
                vm.DisplayName = name.Text ?? string.Empty;
                if (!vm.AddCommand.CanExecute(null)) return vm.HasAddError ? vm.AddError : Translator.SharedMailbox_AddError_Failed;
                checking.Hidden = false;
                UIAccessibility.PostNotification(UIAccessibilityPostNotification.Announcement, new Foundation.NSString(Translator.SharedMailboxes_Checking));
                try { await vm.AddCommand.ExecuteAsync(null); }
                finally { checking.Hidden = true; }
                return vm.HasAddError ? vm.AddError : null;
            };
#if DEBUG
            SharedMailboxDebug.Sheet = form;
            SharedMailboxDebug.SheetFields = (address, name);
#endif
            await form.PresentAsync(this);
        }
        catch (Exception exception) { ReportError(exception); }
        finally
        {
            _addSheet = null;
#if DEBUG
            SharedMailboxDebug.Sheet = null;
            SharedMailboxDebug.SheetFields = null;
#endif
        }
    }

    private void Execute(ICommand command, object? parameter)
    {
        try
        {
            if (command.CanExecute(parameter)) command.Execute(parameter);
        }
        catch (Exception exception) { ReportError(exception); }
    }

#if DEBUG
    internal void DebugShowAddSheet() => _ = ShowAddSheetAsync();

    internal string DebugDescribe()
        => $"supported={ViewModel.IsSupported} loading={ViewModel.IsLoading} empty={ViewModel.IsEmptyStateVisible} adding={ViewModel.IsAdding} error='{ViewModel.AddError}' rows=[{string.Join(", ", ViewModel.Mailboxes.Select(item => item.RowAutomationName))}]";
#endif
}
