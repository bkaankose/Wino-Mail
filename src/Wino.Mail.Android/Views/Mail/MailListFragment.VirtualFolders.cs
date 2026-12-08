using Android.Content;
using Android.Views;
using Android.Widget;
using Google.Android.Material.Button;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Android.Views.Settings.Accounts;
using Wino.Mail.Android.Views.Settings.GeneralAndMail;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.ViewModels;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Mail;

/// <summary>
/// A virtual folder open in the list (Windows MailListPage, design board 8): the header strip (icon, the name in its
/// colors, the Virtual tag, what it searches and Edit), the "A source folder is missing." bar with Edit virtual folder,
/// and the empty state's summary sentence with Edit and Synchronize and the local-only note.
/// </summary>
public sealed partial class MailListFragment
{
    private View? _virtualHeader;
    private WinoIconView? _virtualGlyph;
    private TextView? _virtualName;
    private TextView? _virtualSubtitle;
    private WinoInfoBar? _virtualMissingBar;
    private View? _emptyActions;
    private TextView? _emptyNote;

    private void BuildVirtualFolderViews(View view, Context context, MailListPageViewModel viewModel, IDispatcher dispatcher)
    {
        _virtualHeader = view.FindViewById(Resource.Id.mail_virtual_header);
        _virtualGlyph = view.FindViewById<WinoIconView>(Resource.Id.mail_virtual_glyph);
        _virtualName = view.FindViewById<TextView>(Resource.Id.mail_virtual_name);
        _virtualSubtitle = view.FindViewById<TextView>(Resource.Id.mail_virtual_subtitle);
        _virtualMissingBar = view.FindViewById<WinoInfoBar>(Resource.Id.mail_virtual_missing_bar);
        _emptyActions = view.FindViewById(Resource.Id.mail_empty_actions);
        _emptyNote = view.FindViewById<TextView>(Resource.Id.mail_empty_note);

        if (_virtualGlyph is not null) _virtualGlyph.GlyphSize = WinoTokens.Dp(context, Resource.Dimension.wino_m3_glyph);
        if (view.FindViewById<TextView>(Resource.Id.mail_virtual_tag) is { } tag)
        {
            var styled = AccountSettingsParts.Tag(context, Translator.VirtualFolderList_Tag);
            tag.Text = styled.Text;
            tag.Background = styled.Background;
            tag.SetTextColor(styled.TextColors);
            tag.SetTextSize(global::Android.Util.ComplexUnitType.Px, styled.TextSize);
            tag.Typeface = styled.Typeface;
            tag.SetPaddingRelative(styled.PaddingStart, styled.PaddingTop, styled.PaddingEnd, styled.PaddingBottom);
        }
        if (view.FindViewById<WinoIconView>(Resource.Id.mail_virtual_edit) is { } edit)
        {
            edit.Icon = WinoIconGlyph.Edit;
            edit.GlyphSize = WinoTokens.Dp(context, Resource.Dimension.wino_m3_glyph);
            edit.ContentDescription = Translator.VirtualFolderList_EditButton;
            AndroidX.Core.View.ViewCompat.SetTooltipText(edit, Translator.VirtualFolderList_EditButton);
            edit.Click += (_, _) => EditVirtualFolder();
        }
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

        Bind(viewModel, dispatcher, nameof(MailListPageViewModel.ActiveFolder), vm => vm.ActiveFolder, _ => UpdateVirtualFolderHeader());
        Bind(viewModel, dispatcher, nameof(MailListPageViewModel.VirtualFolderSubtitle), vm => vm.VirtualFolderSubtitle, _ => UpdateVirtualFolderHeader());
        Bind(viewModel, dispatcher, nameof(MailListPageViewModel.VirtualFolderDescription), vm => vm.VirtualFolderDescription, _ => UpdateOverlays());
        Bind(viewModel, dispatcher, nameof(MailListPageViewModel.IsVirtualFolderSourceMissing), vm => vm.IsVirtualFolderSourceMissing, _ => UpdateVirtualFolderHeader());
        Bind(viewModel, dispatcher, nameof(MailListPageViewModel.VirtualFolderMissingSourceMessage), vm => vm.VirtualFolderMissingSourceMessage, _ => UpdateVirtualFolderHeader());
    }

    private void UpdateVirtualFolderHeader()
    {
        if (ViewModel is not { } viewModel || View?.Context is not { } context) return;
        var folder = viewModel.ActiveVirtualFolder;
        if (_virtualHeader is not null) _virtualHeader.Visibility = folder is null ? ViewStates.Gone : ViewStates.Visible;
        if (folder is not null)
        {
            if (_virtualGlyph is not null) _virtualGlyph.Icon = folder.IconGlyph;
            if (_virtualName is not null)
            {
                _virtualName.Text = folder.FolderName;
                VirtualFolderViews.ApplyChip(context, _virtualName, folder.HasTextColor ? _virtualGlyph : null, folder.TextColorHex, folder.BackgroundColorHex);
                if (!folder.HasTextColor) _virtualGlyph?.SetTextColor(WinoColors.SecondaryText(context));
            }
            if (_virtualSubtitle is not null)
            {
                _virtualSubtitle.Text = viewModel.VirtualFolderSubtitle;
                _virtualSubtitle.Visibility = string.IsNullOrWhiteSpace(viewModel.VirtualFolderSubtitle) ? ViewStates.Gone : ViewStates.Visible;
            }
        }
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
