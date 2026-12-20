using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.MimeBackfill;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;
using Wino.Presentation.Bindings;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Storage (Windows StoragePage): the overall download and search state, one expander per account (icon, name,
/// address, state line, state pill, a bar while mail is not all downloaded, and the user's deletion of downloaded
/// mail), then the search index with its rebuild. States only: no counts or sizes.
/// </summary>
public sealed class StoragePageViewController(StoragePageViewModel viewModel, IPictureStorageService pictures, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<StoragePageViewModel>(viewModel, dispatcher, logger)
{
    private readonly WinoSettingsGroup _accounts = new();
    private BindingScope? _rowScope;

    protected override void BuildPage()
    {
        var vm = ViewModel;

        if (vm.IsSyncHealthAvailable)
        {
            var health = new WinoSettingsCard(vm.HealthTitle, vm.HealthDescription);
            Bind.Bind(vm, nameof(vm.HealthState), s => s.HealthState, state =>
            {
                health.Header = vm.HealthTitle;
                health.Description = vm.HealthDescription;
                health.LeadingView = HealthIcon(state);
            });
            AddGroup(null, health);
            _accounts.Title = Translator.SettingsStorage_AccountsHeader;
        }

        Add(_accounts);
        Bind.Collection(vm.AccountStorageItems, RebuildAccounts);

        if (!vm.IsSearchIndexAvailable) return;

        var pill = new StatusPill();
        Bind.Bind(vm, nameof(vm.IndexPillText), s => s.IndexPillText, text => pill.Apply(text, vm.IndexTone));
        var rebuild = Bind.Button(Translator.SettingsStorage_SearchIndex_Rebuild, vm.RebuildIndexCommand);
        var index = new WinoSettingsCard(Translator.SettingsStorage_SearchIndex_Title, Translator.SettingsStorage_SearchIndex_Description, WinoIconGlyph.Find, Row(pill.View, rebuild));
        var bar = ProgressBar();
        index.BottomContent = bar;
        Bind.Bind(vm, nameof(vm.IsIndexProgressVisible), s => s.IsIndexProgressVisible, visible => ShowBar(bar, visible, animated: true));
        AddGroup(Translator.SettingsStorage_SearchHeader, index);
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
        => ViewModel.InitializeNavigationAsync(mode, parameter!);

    private void RebuildAccounts()
    {
        _rowScope?.Dispose();
        _rowScope = Bindings.Own(new BindingScope());
        var rows = Bind.Child(_rowScope);
        _accounts.Clear();
        var showsHealth = ViewModel.IsSyncHealthAvailable;

        foreach (var item in ViewModel.AccountStorageItems.ToList())
        {
            var expander = new WinoSettingsExpander(item.AccountName, showsHealth ? item.AccountAddress : item.SizeDescription);
            var icon = new WinoAccountIconView(28) { Account = MailAccountIconInfoFactory.Create(item.Account, pictures) };
            expander.HeaderCard.LeadingView = icon;

            if (showsHealth)
            {
                var pill = new StatusPill();
                var trailing = Row(pill.View);
                if (item.SignInCommand is { } signIn)
                {
                    var signInButton = rows.Visible(rows.Button(Translator.SettingsStorage_SignIn, signIn, () => item, primary: true),
                        item, nameof(item.IsSignInVisible), i => i.IsSignInVisible);
                    trailing.InsertView(signInButton, 0, NSStackViewGravity.Leading);
                }
                expander.HeaderCard.Content = trailing;

                var bar = ProgressBar();
                expander.HeaderCard.BottomContent = bar;
                rows.Bind(item, nameof(item.DownloadStatus), i => i.DownloadStatus, _ =>
                {
                    expander.HeaderCard.Description = item.HasStatus ? $"{item.AccountAddress}\n{item.StatusText}" : item.AccountAddress;
                    pill.View.Hidden = !item.HasStatus;
                    pill.Apply(item.PillText, item.Tone);
                    // A paused download keeps its bar, still, so the account still reads as not complete.
                    ShowBar(bar, item.IsProgressVisible, animated: !item.IsPaused);
                });
            }
            else
            {
                rows.Bind(item, nameof(item.SizeDescription), i => i.SizeDescription, text => expander.HeaderCard.Description = text);
            }

            var deleteAll = rows.Button(Translator.SettingsStorage_DeleteAll_Button, item.DeleteAllCommand, () => item);
            expander.Add(rows.Enabled(new WinoSettingsCard(Translator.SettingsStorage_DeleteAll_Title, Translator.SettingsStorage_DeleteAll_Description, WinoIconGlyph.None, deleteAll),
                item, nameof(item.IsBusy), i => !i.IsBusy));

            var older = Row(
                rows.Button(Translator.SettingsStorage_DeleteOld_1Month, item.DeleteOneMonthCommand, () => item),
                rows.Button(Translator.SettingsStorage_DeleteOld_3Months, item.DeleteThreeMonthsCommand, () => item),
                rows.Button(Translator.SettingsStorage_DeleteOld_6Months, item.DeleteSixMonthsCommand, () => item),
                rows.Button(Translator.SettingsStorage_DeleteOld_1Year, item.DeleteYearCommand, () => item));
            expander.Add(rows.Enabled(new WinoSettingsCard(Translator.SettingsStorage_DeleteOld_Title, Translator.SettingsStorage_DeleteOld_Description, WinoIconGlyph.None, older),
                item, nameof(item.IsBusy), i => !i.IsBusy));
            _accounts.Add(expander);
        }
        _accounts.Hidden = _accounts.RowCount == 0;
    }

    private static NSView HealthIcon(StorageHealthState state)
    {
        if (state is StorageHealthState.Working or StorageHealthState.Rebuilding)
        {
            var spinner = new NSProgressIndicator { Style = NSProgressIndicatorStyle.Spinning, ControlSize = NSControlSize.Regular, Indeterminate = true };
            spinner.StartAnimation(null);
            return spinner;
        }

        var (symbol, color) = state switch
        {
            StorageHealthState.NeedsAttention => ("exclamationmark.circle.fill", NSColor.SystemRed),
            StorageHealthState.Paused => ("pause.circle.fill", NSColor.SystemYellow),
            _ => ("checkmark.circle.fill", NSColor.SystemGreen)
        };
        var image = NSImage.GetSystemSymbol(symbol, null);
        var view = NSImageView.FromImage(image ?? new NSImage());
        view.SymbolConfiguration = NSImageSymbolConfiguration.Create(24, NSFontWeight.Regular);
        view.ContentTintColor = color;
        return view;
    }

    private static NSProgressIndicator ProgressBar()
    {
        var bar = new NSProgressIndicator { Style = NSProgressIndicatorStyle.Bar, ControlSize = NSControlSize.Small, Indeterminate = true, Hidden = true };
        bar.WidthAnchor.ConstraintLessThanOrEqualTo(320).Active = true;
        return bar;
    }

    private static void ShowBar(NSProgressIndicator bar, bool visible, bool animated)
    {
        bar.Hidden = !visible;
        if (visible && animated) bar.StartAnimation(null);
        else bar.StopAnimation(null);
    }

    /// <summary>A tinted rounded label in the tone's system color; the text carries the state, not the color alone.</summary>
    private sealed class StatusPill
    {
        private readonly WinoSurfaceView _surface = new() { CornerRadius = 9, TranslatesAutoresizingMaskIntoConstraints = false };
        private readonly NSTextField _text = WinoStyle.Label(string.Empty, NSFont.SystemFontOfSize(11, NSFontWeight.Medium), WinoStyle.SecondaryText);

        public StatusPill()
        {
            WinoLayout.Fill(_text, _surface, 2, 8, 2, 8);
            _surface.HeightAnchor.ConstraintEqualTo(18).Active = true;
            _text.CenterYAnchor.ConstraintEqualTo(_surface.CenterYAnchor).Active = true;
        }

        public NSView View => _surface;

        public void Apply(string text, StorageStatusTone tone)
        {
            var color = tone switch
            {
                StorageStatusTone.Accent => NSColor.ControlAccent,
                StorageStatusTone.Caution => NSColor.SystemOrange,
                StorageStatusTone.Critical => NSColor.SystemRed,
                StorageStatusTone.Success => NSColor.SystemGreen,
                _ => NSColor.SecondaryLabel
            };
            _text.StringValue = text;
            _text.TextColor = color;
            _surface.Fill = color.ColorWithAlphaComponent(0.15f);
            _surface.AccessibilityLabel = text;
        }
    }
}
