using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.ViewModels.Calendar.Printing;

namespace Wino.Mail.WinUI.Dialogs;

/// <summary>Asks for the layout, range and contents of a calendar printout, and whether to print it or save it as PDF.</summary>
public sealed partial class CalendarPrintDialog : ContentDialog
{
    private static readonly CalendarPrintRangeKind[] RangeKinds =
    [
        CalendarPrintRangeKind.CurrentView,
        CalendarPrintRangeKind.Today,
        CalendarPrintRangeKind.ThisWeek,
        CalendarPrintRangeKind.ThisMonth,
        CalendarPrintRangeKind.Custom
    ];

    private readonly CalendarPrintRangeContext _context;
    private readonly bool _isReady;

    public CalendarPrintDialog(CalendarPrintOptions defaults, CalendarPrintRangeContext context)
    {
        InitializeComponent();

        _context = context;

        RangeComboBox.Items.Add(Translator.CalendarPrint_RangeCurrentView);
        RangeComboBox.Items.Add(Translator.Today);
        RangeComboBox.Items.Add(Translator.CalendarPrint_RangeThisWeek);
        RangeComboBox.Items.Add(Translator.CalendarPrint_RangeThisMonth);
        RangeComboBox.Items.Add(Translator.CalendarPrint_RangeCustom);

        LayoutRadioButtons.SelectedIndex = defaults.Layout == CalendarPrintLayout.Month ? 1 : 0;
        RangeComboBox.SelectedIndex = Math.Max(0, Array.IndexOf(RangeKinds, defaults.RangeKind));
        FromDatePicker.Date = ToDateTimeOffset(defaults.From);
        ToDatePicker.Date = ToDateTimeOffset(defaults.To);
        LocationCheckBox.IsChecked = defaults.IncludeLocation;
        DescriptionCheckBox.IsChecked = defaults.IncludeDescription;
        DeclinedCheckBox.IsChecked = defaults.IncludeDeclined;
        ColorCheckBox.IsChecked = defaults.PrintInColor;

        _isReady = true;
        Refresh();
    }

    public CalendarPrintDialogResult? Result { get; private set; }

    private CalendarPrintLayout Layout => LayoutRadioButtons.SelectedIndex == 1 ? CalendarPrintLayout.Month : CalendarPrintLayout.Agenda;

    private CalendarPrintRangeKind RangeKind
        => RangeComboBox.SelectedIndex is var index && index >= 0 && index < RangeKinds.Length ? RangeKinds[index] : CalendarPrintRangeKind.CurrentView;

    private CalendarPrintOptions CreateOptions()
        => new(
            Layout,
            RangeKind,
            ToDateOnly(FromDatePicker.Date) ?? _context.CurrentViewStart,
            ToDateOnly(ToDatePicker.Date) ?? _context.CurrentViewEnd,
            LocationCheckBox.IsChecked == true,
            DescriptionCheckBox.IsChecked == true,
            DeclinedCheckBox.IsChecked == true,
            ColorCheckBox.IsChecked == true);

    private void Refresh()
    {
        if (!_isReady) return;

        var options = CreateOptions();
        var (start, end) = CalendarPrintRange.Resolve(options, _context);
        var error = CalendarPrintRange.Validate(options.Layout, start, end);

        CustomRangePanel.Visibility = options.RangeKind == CalendarPrintRangeKind.Custom ? Visibility.Visible : Visibility.Collapsed;
        DescriptionCheckBox.IsEnabled = options.Layout == CalendarPrintLayout.Agenda;

        ResolvedRangeText.Text = error is null ? CalendarPrintRange.Describe(options.Layout, start, end, null) : string.Empty;
        ResolvedRangeText.Visibility = error is null ? Visibility.Visible : Visibility.Collapsed;
        ValidationText.Text = error ?? string.Empty;
        ValidationText.Visibility = error is null ? Visibility.Collapsed : Visibility.Visible;

        IsPrimaryButtonEnabled = error is null;
        IsSecondaryButtonEnabled = error is null;
    }

    private void OptionsChanged(object sender, SelectionChangedEventArgs e) => Refresh();

    private void RangeSelectionChanged(object sender, SelectionChangedEventArgs e) => Refresh();

    private void DateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args) => Refresh();

    private void PrintClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        => Result = new CalendarPrintDialogResult(CreateOptions(), CalendarPrintAction.Print);

    private void SavePdfClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        => Result = new CalendarPrintDialogResult(CreateOptions(), CalendarPrintAction.SaveAsPdf);

    private static DateTimeOffset ToDateTimeOffset(DateOnly date) => new(date.ToDateTime(TimeOnly.MinValue));

    private static DateOnly? ToDateOnly(DateTimeOffset? value) => value is { } date ? DateOnly.FromDateTime(date.Date) : null;
}
