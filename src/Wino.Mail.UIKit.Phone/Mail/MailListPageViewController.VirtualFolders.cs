using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Phone.Mail;

/// <summary>
/// A virtual folder in the message list (Windows MailListPage virtual folder header, empty panel and missing-source bar):
/// a strip under the bar with the "Virtual" tag, what the folder searches and Edit virtual folder; a warning bar while a
/// source folder is missing; and, when nothing matches, the summary sentence with Edit virtual folder and Synchronize and
/// the note that only synchronized mail is searched. Search stays local here, so the Local/Online scope is hidden.
/// </summary>
public sealed partial class MailListPageViewController
{
    private readonly UIView _virtualHeaderRow = new() { TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };
    private readonly UILabel _virtualTag = WinoStyle.Label(Translator.VirtualFolderList_Tag, WinoStyle.CaptionStrong, WinoStyle.Accent);
    private readonly UILabel _virtualSubtitle = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText, 2);
    private readonly UIButton _virtualEditButton = new(UIButtonType.System) { TranslatesAutoresizingMaskIntoConstraints = false };
    private readonly UIView _missingSourceRow = new() { TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };
    private readonly WinoInfoBar _missingSourceBar = new(WinoInfoBarSeverity.Warning, Translator.VirtualFolderList_MissingSourceTitle, null)
    {
        ActionTitle = Translator.VirtualFolderList_EditButton,
        IsClosable = false
    };
    private UIStackView? _virtualEmptyActions;
    private string[]? _searchScopeTitles;

    /// <summary>The virtual folder strip and bar, placed above the Focused/Other row.</summary>
    private void BuildVirtualFolderViews()
    {
        var tag = new WinoSurfaceView { Fill = WinoStyle.Accent.ColorWithAlpha(0.12f), CornerRadius = 4, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(_virtualTag, tag, 2, 6, 2, 6);
        WinoLayout.Priorities(tag, UILayoutConstraintAxis.Horizontal, 1000, 1000);
        WinoLayout.Priorities(_virtualSubtitle, UILayoutConstraintAxis.Horizontal, 1, 250);

        var configuration = UIButtonConfiguration.PlainButtonConfiguration;
        configuration.Image = WinoIcons.TemplateImage(WinoIconGlyph.Edit, 20);
        configuration.ContentInsets = new NSDirectionalEdgeInsets(10, 10, 10, 10);
        _virtualEditButton.Configuration = configuration;
        WinoAccessibility.Label(_virtualEditButton, Translator.VirtualFolderList_EditButton);
        _virtualEditButton.PrimaryActionTriggered += (_, _) => EditVirtualFolder();
        WinoLayout.Priorities(_virtualEditButton, UILayoutConstraintAxis.Horizontal, 1000, 1000);

        var strip = WinoLayout.Insets(WinoLayout.HStack(8, tag, _virtualSubtitle, _virtualEditButton), 2, 16, 0, 6);
        strip.Alignment = UIStackViewAlignment.Center;
        WinoLayout.Fill(strip, _virtualHeaderRow);

        _missingSourceBar.ActionInvoked += (_, _) => EditVirtualFolder();
        WinoLayout.Fill(_missingSourceBar, _missingSourceRow, 2, 8, 6, 8);

        // The empty state's buttons: Edit virtual folder and Synchronize, shown only for a virtual folder.
        var edit = EmptyStateButton(Translator.VirtualFolderList_EditButton, true, EditVirtualFolder);
        var synchronize = EmptyStateButton(Translator.VirtualFolderList_Synchronize, false, () =>
        {
            if (ViewModel.SyncFolderCommand.CanExecute(null)) ViewModel.SyncFolderCommand.Execute(null);
        });
        _virtualEmptyActions = WinoLayout.HStack(10, edit, synchronize);
        _virtualEmptyActions.Hidden = true;
        _emptyState.Add(_virtualEmptyActions);
    }

    private static UIButton EmptyStateButton(string title, bool primary, Action action)
    {
        var configuration = primary ? UIButtonConfiguration.FilledButtonConfiguration : UIButtonConfiguration.GrayButtonConfiguration;
        configuration.Title = title;
        configuration.CornerStyle = UIButtonConfigurationCornerStyle.Capsule;
        var button = new UIButton(UIButtonType.System) { Configuration = configuration, TranslatesAutoresizingMaskIntoConstraints = false };
        button.PrimaryActionTriggered += (_, _) => action();
        return button;
    }

    private void BindVirtualFolder()
    {
        Bind(nameof(ViewModel.IsVirtualFolderView), vm => vm.IsVirtualFolderView, _ => UpdateVirtualFolder());
        Bind(nameof(ViewModel.VirtualFolderSubtitle), vm => vm.VirtualFolderSubtitle, _ => UpdateVirtualFolder());
        Bind(nameof(ViewModel.IsVirtualFolderSourceMissing), vm => vm.IsVirtualFolderSourceMissing, _ => UpdateVirtualFolder());
        Bind(nameof(ViewModel.VirtualFolderMissingSourceMessage), vm => vm.VirtualFolderMissingSourceMessage, _ => UpdateVirtualFolder());
        Bind(nameof(ViewModel.VirtualFolderDescription), vm => vm.VirtualFolderDescription, _ => UpdateOverlays());
    }

    private void UpdateVirtualFolder()
    {
        bool isVirtual = ViewModel.IsVirtualFolderView;
        _virtualSubtitle.Text = ViewModel.VirtualFolderSubtitle;
        _virtualHeaderRow.Hidden = !isVirtual;
        bool missing = isVirtual && ViewModel.IsVirtualFolderSourceMissing;
        _missingSourceBar.Message = ViewModel.VirtualFolderMissingSourceMessage;
        _missingSourceBar.Hidden = !missing;
        _missingSourceRow.Hidden = !missing;

        // Search in a virtual folder is local only, over its results.
        var bar = _search.SearchBar;
        _searchScopeTitles ??= bar.ScopeButtonTitles;
        bar.ScopeButtonTitles = isVirtual ? [] : _searchScopeTitles ?? [];
        bar.SelectedScopeButtonIndex = 0;
        _scopeButton.Hidden = isVirtual;
        UpdateOverlays();
    }

    /// <summary>The empty state of a virtual folder: the summary sentence, the local-only note and its two buttons.</summary>
    private void ApplyVirtualFolderEmptyState(bool searching)
    {
        bool isVirtual = ViewModel.IsVirtualFolderView && !searching;
        if (_virtualEmptyActions is not null) _virtualEmptyActions.Hidden = !isVirtual;
        if (!isVirtual) return;
        _emptyState.Icon.Icon = ViewModel.ActiveVirtualFolder?.IconGlyph ?? WinoIconGlyph.Folder;
        _emptyState.Caption.Text = string.Join("\n\n", new[] { ViewModel.VirtualFolderDescription, Translator.VirtualFolderList_LocalOnly }
            .Where(static text => !string.IsNullOrWhiteSpace(text)));
        _emptyState.Caption.Hidden = false;
    }

    private void EditVirtualFolder()
    {
        if (ViewModel.EditVirtualFolderCommand.CanExecute(null)) ViewModel.EditVirtualFolderCommand.Execute(null);
    }
}
