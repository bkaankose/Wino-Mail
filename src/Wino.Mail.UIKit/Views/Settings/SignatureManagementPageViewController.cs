using System.Windows.Input;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Signatures of one account (Mac SignatureManagementPageViewController, Windows SignatureManagementPage): the
/// Signature switch, the two default menus (the ViewModel's synthetic "None" first), then the Signatures group with
/// one row per signature. The default for new messages shows under its name; a tap edits it and a long press offers
/// Edit and Delete. With no signatures an empty intro with the Empty illustration takes the list's place. Navigation
/// parameter: the account id.
/// </summary>
public sealed partial class SignatureManagementPageViewController(SignatureManagementPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<SignatureManagementPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private WinoSettingsGroup? _listGroup;
    private WinoSettingsPageIntro? _emptyIntro;
    private bool _rebuildQueued;

    public string? PageTitle => Translator.SettingsSignature_Title;
    /// <summary>The title is fixed.</summary>
    public event EventHandler? PageTitleChanged { add { } remove { } }

    public override bool HasPendingWork => base.HasPendingWork || ViewModel.HasPendingPreferenceWrites;

    protected override void BuildPage()
    {
        var vm = ViewModel;
        BarButton(WinoIconGlyph.Add, Translator.SettingsSignature_AddCustomSignature_Button, vm.OpenSignatureEditorCreateCommand);

        // The organization's company signature as the default for every account locks the switch and the defaults.
        ManagedBanner(vm, s => new[] { s.SignatureManagedText }, nameof(vm.SignatureManagedText));
        var enabled = Bind.SwitchRow(vm, Translator.SettingsSignature_Title, nameof(vm.IsSignatureEnabled), s => s.IsSignatureEnabled, (s, v) => s.IsSignatureEnabled = v);
        Bind.Enabled(enabled, vm, nameof(vm.CanToggleSignature), s => s.CanToggleSignature);
        AddSection(null, null, enabled);

        var forNew = Bind.ChoiceRow<SignatureManagementPageViewModel, AccountSignature>(vm, Translator.Mobile_Signature_NewMessages,
            s => s.Signatures.ToList(), signature => signature.Name ?? string.Empty,
            nameof(vm.SelectedSignatureForNewMessages), s => s.SelectedSignatureForNewMessages, (s, v) => s.SelectedSignatureForNewMessages = v,
            itemsProperty: nameof(vm.Signatures));
        var forFollowing = Bind.ChoiceRow<SignatureManagementPageViewModel, AccountSignature>(vm, Translator.Mobile_Signature_Replies,
            s => s.Signatures.ToList(), signature => signature.Name ?? string.Empty,
            nameof(vm.SelectedSignatureForFollowingMessages), s => s.SelectedSignatureForFollowingMessages, (s, v) => s.SelectedSignatureForFollowingMessages = v,
            itemsProperty: nameof(vm.Signatures));
        var defaults = AddSection(Translator.Mobile_Signature_Use, Translator.Mobile_Signature_UseFooter, forNew, forFollowing);
        Bind.Enabled(defaults, vm, nameof(vm.CanChangeSignatureDefaults), s => s.CanChangeSignatureDefaults);

        _emptyIntro = Intro(Translator.SettingsSignature_EmptyTitle, Translator.SettingsSignature_EmptyDescription, WinoSettingsIllustration.Empty);
        _listGroup = AddSection(Translator.SettingsSignature_Signatures, null);
        Bind.Collection(vm.Signatures, QueueRebuild);
        Bind.Bind(vm, nameof(vm.SelectedSignatureForNewMessages), s => s.SelectedSignatureForNewMessages?.Id, _ => QueueRebuild());
    }

    protected override async Task InitializeAsync(NavigationMode mode, object? parameter)
        => await ViewModel.InitializeAsync(mode, parameter);

    protected override async Task DeactivateAsync()
    {
        await base.DeactivateAsync();
        await ViewModel.DrainPreferenceWritesAsync();
    }

    private void QueueRebuild()
    {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        BeginInvokeOnMainThread(() =>
        {
            _rebuildQueued = false;
            if (!Bindings.IsDisposed) Rebuild();
        });
    }

    private void Rebuild()
    {
        if (_listGroup is null || _emptyIntro is null) return;
        _listGroup.Clear();
        var defaultId = ViewModel.SelectedSignatureForNewMessages?.Id;
        var signatures = ViewModel.Signatures.Where(signature => signature.Id != ViewModel.EmptyGuid).ToList();
        foreach (var signature in signatures) _listGroup.Add(SignatureRow(signature, signature.Id == defaultId));
        _listGroup.Hidden = signatures.Count == 0;
        _emptyIntro.Hidden = signatures.Count > 0;
    }

    /// <summary>One signature: its name, Default under it when it is the new-message default; a tap edits it, a long press deletes it.</summary>
    private WinoSettingsRow SignatureRow(AccountSignature signature, bool isDefault)
    {
        var row = new WinoSettingsRow(signature.Name ?? string.Empty)
        {
            Subtitle = isDefault ? Translator.SettingsSignature_DefaultBadge : null,
            Accessory = WinoSettingsAccessory.Chevron,
            Activates = true,
        };
        row.Activated += (_, _) => Execute(ViewModel.OpenSignatureEditorEditCommand, signature);
        row.AddInteraction(new UIContextMenuInteraction(new SignatureMenuDelegate(
            () => Execute(ViewModel.OpenSignatureEditorEditCommand, signature),
            () => Execute(ViewModel.DeleteSignatureCommand, signature))));
        return row;
    }

    /// <summary>A long press on a signature: Edit and Delete.</summary>
    private sealed class SignatureMenuDelegate(Action edit, Action delete) : UIContextMenuInteractionDelegate
    {
        public override UIContextMenuConfiguration? GetConfigurationForMenu(UIContextMenuInteraction interaction, CGPoint location)
            => UIContextMenuConfiguration.Create(null, null, _ =>
            {
                var editAction = UIAction.Create(Translator.Buttons_Edit, WinoIcons.Image(WinoIconGlyph.Edit, 17), null, _ => edit());
                var deleteAction = UIAction.Create(Translator.Buttons_Delete, WinoIcons.Image(WinoIconGlyph.Delete, 17, WinoStyle.Critical), null, _ => delete());
                deleteAction.Attributes = UIMenuElementAttributes.Destructive;
                return UIMenu.Create([editAction, deleteAction]);
            });
    }

    private void Execute(ICommand command, object? parameter)
    {
        try
        {
            if (command.CanExecute(parameter)) command.Execute(parameter);
        }
        catch (Exception exception) { ReportError(exception); }
    }
}
