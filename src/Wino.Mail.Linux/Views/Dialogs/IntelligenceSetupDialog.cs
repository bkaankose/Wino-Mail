using System.ComponentModel;
using System.Globalization;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Controls.Linux.Calendar;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.Linux.Views.Settings.Intelligence;
using Wino.Mail.ViewModels.Intelligence;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Dialogs;

/// <summary>
/// Sets a mail account up for Wino Intelligence (Windows <c>IntelligenceSetupDialog</c>) over the shared
/// <see cref="IntelligenceSetupWizard"/>: step 1 ticks Smart labels and Briefing per folder, step 2 picks where to start
/// and shows the quota estimate. Change folders shows step 1 only. The header carries Cancel or Back and the primary
/// button (Next, Start or Save); Escape cancels.
/// </summary>
internal sealed class IntelligenceSetupDialog
{
    private const int SmartLabelsColumnWidth = 96;

    private readonly IntelligenceSetupWizard _wizard;
    private readonly Adw.Dialog _dialog = Adw.Dialog.New();
    private readonly Gtk.Stack _steps = Gtk.Stack.New();
    private readonly Gtk.Button _primary = Gtk.Button.New();
    private readonly Gtk.Button _secondary = Gtk.Button.New();
    private readonly Adw.Spinner _spinner = Adw.Spinner.New();
    private readonly WinoInfoBar _missing = new(WinoInfoBarSeverity.Warning, null, Translator.IntelligenceSetup_MissingInboxSent);
    private readonly List<Gtk.CheckButton> _startOptions = [];
    private readonly Gtk.Button _customDate = Gtk.Button.New();
    private readonly WinoDatePickerPopover _datePicker;
    private readonly Gtk.Label _estimateHeadline = Text(string.Empty, "heading");
    private readonly Gtk.LevelBar _estimateBar = IntelligenceViews.Bar(0, false, -1);
    private readonly Gtk.Label _estimateDetail = Text(string.Empty, "caption");
    private readonly List<IDisposable> _owned = [];
    private readonly TaskCompletionSource<IntelligenceSetupDialogResult?> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IntelligenceSetupDialogResult? _result;
    private bool _confirming;
    private bool _applying;

    private IntelligenceSetupDialog(IIntelligenceSetupService setupService, IntelligenceSetupDialogRequest request)
    {
        _wizard = new IntelligenceSetupWizard(setupService, request);
        _datePicker = new WinoDatePickerPopover(_customDate);
        _dialog.SetTitle(_wizard.Title);
        _dialog.SetContentWidth(540);
        _dialog.SetFollowsContentSize(true);
        WinoA11y.Label(_dialog, _wizard.Title);

        var header = Adw.HeaderBar.New();
        header.SetShowStartTitleButtons(false);
        header.SetShowEndTitleButtons(false);
        _primary.AddCssClass("suggested-action");
        _spinner.SetVisible(false);
        header.PackStart(_secondary);
        header.PackEnd(_primary);
        header.PackEnd(_spinner);

        _steps.SetTransitionType(Gtk.StackTransitionType.SlideLeftRight);
        _steps.SetVhomogeneous(false);
        _steps.SetInterpolateSize(true);
        _steps.AddNamed(FoldersStep(), "folders");
        if (!_wizard.IsFoldersOnly) _steps.AddNamed(StartStep(), "start");

        var scroll = Gtk.ScrolledWindow.New();
        scroll.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        scroll.SetPropagateNaturalHeight(true);
        scroll.SetMaxContentHeight(560);
        scroll.SetChild(_steps);

        var view = Adw.ToolbarView.New();
        view.AddTopBar(header);
        view.SetContent(scroll);
        _dialog.SetChild(view);
        _dialog.SetDefaultWidget(_primary);

        _owned.Add(_missing);
        _owned.Add(_datePicker);
        _owned.Add(GtkSignals.OnClicked(_primary, () => _ = PrimaryAsync()));
        _owned.Add(GtkSignals.OnClicked(_secondary, Secondary));
        _owned.Add(GtkSignals.Connect<Adw.Dialog>(h => _dialog.OnClosed += h, h => _dialog.OnClosed -= h, (_, _) => Closed()));
        PropertyChangedEventHandler changed = (_, args) => MainLoop.Post(() => Sync(args.PropertyName));
        _wizard.PropertyChanged += changed;
        _owned.Add(new ActionDisposable(() => _wizard.PropertyChanged -= changed));
        Sync(null);
    }

    /// <summary>Main thread. The folder choices and start date, or null when the user cancelled.</summary>
    public static Task<IntelligenceSetupDialogResult?> PresentAsync(Gtk.Widget owner, IIntelligenceSetupService setupService, IntelligenceSetupDialogRequest request)
    {
        var dialog = new IntelligenceSetupDialog(setupService, request);
#if DEBUG
        Current = dialog;
#endif
        dialog._dialog.Present(owner);
        return dialog._completion.Task;
    }

    private Gtk.Widget FoldersStep()
    {
        var step = Page();
        step.Append(Text(Translator.IntelligenceSetup_FoldersTitle, "heading"));
        step.Append(Text(Translator.IntelligenceSetup_FoldersDescription, "dim-label"));

        if (_wizard.HasFolders)
        {
            var columns = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
            columns.SetMarginStart(12);
            columns.SetMarginEnd(12);
            var folderColumn = Text(Translator.IntelligenceSetup_FolderColumn, "caption", "dim-label");
            folderColumn.SetHexpand(true);
            columns.Append(folderColumn);
            columns.Append(ColumnHeader(Translator.IntelligenceSetup_SmartLabelsColumn));
            columns.Append(ColumnHeader(Translator.IntelligenceSetup_BriefingColumn));
            step.Append(columns);

            var list = Gtk.ListBox.New();
            list.SetSelectionMode(Gtk.SelectionMode.None);
            list.AddCssClass("boxed-list");
            WinoA11y.Label(list, Translator.IntelligenceSetup_FoldersTitle);
            foreach (var folder in _wizard.Folders) list.Append(FolderRow(folder));
            step.Append(list);
        }
        else
        {
            step.Append(Text(Translator.IntelligenceSetup_NoFolders, "dim-label"));
        }

        step.Append(_missing.Root);
        if (_wizard.IsFoldersOnly) step.Append(Text(Translator.IntelligenceSetup_ChangeFoldersNote, "caption", "dim-label"));
        return step;
    }

    private Gtk.Widget FolderRow(IntelligenceSetupFolderItem folder)
    {
        var name = Gtk.Label.New(folder.DisplayName);
        name.SetXalign(0);
        name.SetHexpand(true);
        name.SetEllipsize(Pango.EllipsizeMode.End);
        var smartLabels = Check(folder.SmartLabelsName, folder.SmartLabels, on => folder.SmartLabels = on);
        var briefing = Check(folder.BriefingName, folder.Briefing, on => folder.Briefing = on);
        var row = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        row.SetMarginStart(12);
        row.SetMarginEnd(12);
        row.SetMarginTop(8);
        row.SetMarginBottom(8);
        row.Append(name);
        row.Append(smartLabels);
        row.Append(briefing);
        return row;
    }

    private Gtk.Widget Check(string accessibleName, bool active, Action<bool> changed)
    {
        var check = Gtk.CheckButton.New();
        check.SetActive(active);
        check.SetHalign(Gtk.Align.Center);
        WinoA11y.Label(check, accessibleName);
        _owned.Add(GtkSignals.OnToggled(check, () => changed(check.GetActive())));
        // A bin centres the check in a fixed column; a hexpand check would spread to the row and push the columns out of line.
        var cell = Adw.Bin.New();
        cell.SetSizeRequest(SmartLabelsColumnWidth, -1);
        cell.SetChild(check);
        return cell;
    }

    private Gtk.Widget StartStep()
    {
        var step = Page();
        step.Append(Text(Translator.IntelligenceSetup_StartTitle, "heading"));
        step.Append(Text(Translator.IntelligenceSetup_StartDescription, "dim-label"));

        var options = Gtk.Box.New(Gtk.Orientation.Vertical, 4);
        WinoA11y.Label(options, Translator.IntelligenceSetup_StartTitle);
        Gtk.CheckButton? group = null;
        for (var index = 0; index < _wizard.StartOptions.Count; index++)
        {
            var option = Gtk.CheckButton.NewWithLabel(_wizard.StartOptions[index]);
            if (group is null) group = option;
            else option.SetGroup(group);
            var captured = index;
            _owned.Add(GtkSignals.OnToggled(option, () =>
            {
                if (!_applying && option.GetActive()) _wizard.SelectedStartIndex = captured;
            }));
            _startOptions.Add(option);
            options.Append(option);
        }
        step.Append(options);

        _customDate.SetHalign(Gtk.Align.Start);
        _customDate.SetMarginStart(28);
        WinoA11y.Label(_customDate, Translator.IntelligenceSetup_CustomDateName);
        _owned.Add(GtkSignals.OnClicked(_customDate, () =>
        {
            _datePicker.SelectedDate = _wizard.CustomDate is { } date ? DateOnly.FromDateTime(date.Date) : null;
            _datePicker.Popup();
        }));
        EventHandler<DateOnly> picked = (_, date) =>
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var chosen = date > today ? today : date;
            _wizard.CustomDate = new DateTimeOffset(chosen.ToDateTime(TimeOnly.MinValue));
        };
        _datePicker.DateSelected += picked;
        _owned.Add(new ActionDisposable(() => _datePicker.DateSelected -= picked));
        step.Append(_customDate);

        var estimate = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        estimate.AddCssClass("card");
        estimate.AddCssClass("wino-intelligence-estimate");
        foreach (var part in (Gtk.Widget[])[_estimateHeadline, _estimateBar, _estimateDetail])
        {
            part.SetMarginStart(16);
            part.SetMarginEnd(16);
            estimate.Append(part);
        }
        _estimateHeadline.SetMarginTop(16);
        _estimateDetail.SetMarginBottom(16);
        _estimateBar.SetHexpand(true);
        step.Append(estimate);
        return step;
    }

    private void Sync(string? property)
    {
        var wizard = _wizard;
        _applying = true;
        try
        {
            _steps.SetVisibleChildName(wizard.IsFoldersStep || wizard.IsFoldersOnly ? "folders" : "start");
            _primary.SetLabel(wizard.PrimaryActionText);
            WinoA11y.Rename(_primary, wizard.PrimaryActionText);
            _primary.SetSensitive(!_confirming && wizard.IsPrimaryActionEnabled);
            var secondary = wizard.IsStartStep && !wizard.IsFoldersOnly ? Translator.Buttons_Back : Translator.Buttons_Cancel;
            _secondary.SetLabel(secondary);
            WinoA11y.Rename(_secondary, secondary);
            _secondary.SetSensitive(!_confirming);
            _missing.IsOpen = wizard.IsMissingInboxOrSent;

            for (var index = 0; index < _startOptions.Count; index++)
            {
                if (index == wizard.SelectedStartIndex && !_startOptions[index].GetActive()) _startOptions[index].SetActive(true);
            }
            _customDate.SetVisible(wizard.IsCustomDateVisible);
            var dateText = wizard.CustomDate is { } date ? date.ToString("D", CultureInfo.CurrentCulture) : Translator.IntelligenceSetup_CustomDateName;
            _customDate.SetLabel(dateText);

            _estimateHeadline.SetText(wizard.EstimateHeadline);
            _estimateHeadline.SetVisible(wizard.EstimateHeadline.Length > 0);
            _estimateBar.SetVisible(wizard.IsQuotaBarVisible);
            IntelligenceViews.SetBar(_estimateBar, wizard.ProjectedQuotaPercentage, wizard.IsOverQuota);
            WinoA11y.Label(_estimateBar, wizard.EstimateDetail);
            _estimateDetail.SetText(wizard.EstimateDetail);
            _estimateDetail.SetVisible(wizard.EstimateDetail.Length > 0);
            if (wizard.IsOverQuota)
            {
                _estimateDetail.AddCssClass("error");
                _estimateDetail.RemoveCssClass("dim-label");
            }
            else
            {
                _estimateDetail.RemoveCssClass("error");
                _estimateDetail.AddCssClass("dim-label");
            }
        }
        finally { _applying = false; }
    }

    private async Task PrimaryAsync()
    {
        var wizard = _wizard;
        if (_confirming || !wizard.IsPrimaryActionEnabled) return;
        if (wizard.IsFoldersOnly)
        {
            if (!wizard.HasAnyChoice) return;
            _result = wizard.BuildResult();
            _dialog.Close();
            return;
        }

        if (wizard.IsFoldersStep)
        {
            wizard.GoToStartStep();
            return;
        }

        SetConfirming(true);
        try
        {
            if (await wizard.ConfirmStartAsync())
            {
                _result = wizard.BuildResult();
                _dialog.Close();
            }
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "Confirming the Wino Intelligence setup failed.");
        }
        finally
        {
            SetConfirming(false);
        }
    }

    private void Secondary()
    {
        if (_wizard.IsStartStep && !_wizard.IsFoldersOnly)
        {
            _wizard.GoToFoldersStep();
            return;
        }
        _dialog.Close();
    }

    private void SetConfirming(bool confirming)
    {
        _confirming = confirming;
        _spinner.SetVisible(confirming);
        _dialog.SetCanClose(!confirming);
        Sync(null);
    }

    private void Closed()
    {
        foreach (var owned in _owned) owned.Dispose();
        _owned.Clear();
#if DEBUG
        if (ReferenceEquals(Current, this)) Current = null;
#endif
        _completion.TrySetResult(_result);
    }

    private static Gtk.Box Page()
    {
        var page = Gtk.Box.New(Gtk.Orientation.Vertical, 12);
        page.SetMarginTop(12);
        page.SetMarginStart(12);
        page.SetMarginEnd(12);
        page.SetMarginBottom(18);
        return page;
    }

    private static Gtk.Label ColumnHeader(string text)
    {
        var label = Text(text, "caption", "dim-label");
        label.SetXalign(0.5f);
        label.SetSizeRequest(SmartLabelsColumnWidth, -1);
        label.SetWrap(false);
        return label;
    }

    private static Gtk.Label Text(string text, params string[] classes)
    {
        var label = Gtk.Label.New(text);
        label.SetXalign(0);
        label.SetWrap(true);
        label.SetWrapMode(Pango.WrapMode.WordChar);
        foreach (var css in classes) label.AddCssClass(css);
        return label;
    }

#if DEBUG
    internal static IntelligenceSetupDialog? Current { get; private set; }

    internal IntelligenceSetupWizard Wizard => _wizard;

    internal void DebugPrimary() => _ = PrimaryAsync();

    internal void DebugSecondary() => Secondary();

    internal void DebugClose() => _dialog.Close();

    internal string Describe()
        => $"step={(_wizard.IsFoldersStep ? "folders" : "start")} foldersOnly={_wizard.IsFoldersOnly} folders={_wizard.Folders.Count} anyChoice={_wizard.HasAnyChoice} "
           + $"missing={_wizard.IsMissingInboxOrSent} primary='{_primary.GetLabel()}' enabled={_primary.GetSensitive()} secondary='{_secondary.GetLabel()}' "
           + $"start={_wizard.SelectedStartIndex} estimate='{_wizard.EstimateHeadline}' detail='{_wizard.EstimateDetail}' bar={_wizard.IsQuotaBarVisible}:{_wizard.ProjectedQuotaPercentage:0} over={_wizard.IsOverQuota}";
#endif
}
