using Android.Content;
using Android.Views;
using Android.Widget;
using Google.Android.Material.Button;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.ViewModels;

namespace Wino.Mail.Android.Views.Mail;

/// <summary>
/// A virtual folder open in the list (Windows MailListPage, design board 8): nothing above its mail but the "A source
/// folder is missing." bar with Edit virtual folder, and the empty state's summary sentence with Edit and Synchronize and
/// the local-only note.
/// </summary>
public sealed partial class MailListFragment
{
    private WinoInfoBar? _virtualMissingBar;
    private View? _emptyActions;
    private TextView? _emptyNote;

    private void BuildVirtualFolderViews(View view, Context context, MailListPageViewModel viewModel, IDispatcher dispatcher)
    {
        _virtualMissingBar = view.FindViewById<WinoInfoBar>(Resource.Id.mail_virtual_missing_bar);
        _emptyActions = view.FindViewById(Resource.Id.mail_empty_actions);
        _emptyNote = view.FindViewById<TextView>(Resource.Id.mail_empty_note);

        if (_virtualMissingBar is not null)
        {
            _virtualMissingBar.Severity = WinoInfoBarSeverity.Warning;
            _virtualMissingBar.Title = Translator.VirtualFolderList_MissingSourceTitle;
            _virtualMissingBar.ActionTitle = Translator.VirtualFolderList_EditButton;
            _virtualMissingBar.IsClosable = false;
            _virtualMissingBar.ActionInvoked += (_, _) => EditVirtualFolder();
        }
        if (view.FindViewById<MaterialButton>(Resource.Id.mail_empty_edit) is { } emptyEdit)
        {
            emptyEdit.Text = Translator.VirtualFolderList_EditButton;
            emptyEdit.Click += (_, _) => EditVirtualFolder();
        }
        if (view.FindViewById<MaterialButton>(Resource.Id.mail_empty_sync) is { } emptySync)
        {
            emptySync.Text = Translator.VirtualFolderList_Synchronize;
            emptySync.Click += (_, _) => Synchronize();
        }
        if (_emptyNote is not null) _emptyNote.Text = Translator.VirtualFolderList_LocalOnly;

        Bind(viewModel, dispatcher, nameof(MailListPageViewModel.ActiveFolder), vm => vm.ActiveFolder, _ => UpdateVirtualFolderMissingBar());
        Bind(viewModel, dispatcher, nameof(MailListPageViewModel.VirtualFolderDescription), vm => vm.VirtualFolderDescription, _ => UpdateOverlays());
        Bind(viewModel, dispatcher, nameof(MailListPageViewModel.IsVirtualFolderSourceMissing), vm => vm.IsVirtualFolderSourceMissing, _ => UpdateVirtualFolderMissingBar());
        Bind(viewModel, dispatcher, nameof(MailListPageViewModel.VirtualFolderMissingSourceMessage), vm => vm.VirtualFolderMissingSourceMessage, _ => UpdateVirtualFolderMissingBar());
    }

    private void UpdateVirtualFolderMissingBar()
    {
        if (ViewModel is not { } viewModel) return;
        var folder = viewModel.ActiveVirtualFolder;
        if (_virtualMissingBar is not null)
        {
            bool missing = folder is not null && viewModel.IsVirtualFolderSourceMissing;
            _virtualMissingBar.Message = viewModel.VirtualFolderMissingSourceMessage;
            _virtualMissingBar.Visibility = missing ? ViewStates.Visible : ViewStates.Gone;
        }
        UpdateOverlays();
    }

    private void UpdateVirtualFolderEmptyState(bool virtualEmpty)
    {
        if (_emptyActions is not null) _emptyActions.Visibility = virtualEmpty ? ViewStates.Visible : ViewStates.Gone;
        if (_emptyNote is not null) _emptyNote.Visibility = virtualEmpty ? ViewStates.Visible : ViewStates.Gone;
    }

    private void EditVirtualFolder()
    {
        if (ViewModel?.EditVirtualFolderCommand is { } command && command.CanExecute(null)) command.Execute(null);
    }
}
