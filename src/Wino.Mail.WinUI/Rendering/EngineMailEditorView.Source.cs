using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Wino.Core.Domain;

namespace Wino.Mail.WinUI.Rendering;

/// <summary>
/// The HTML source pane: beside the message, or below it where there is no room for two columns. It exists from the
/// first time the user shows it.
/// </summary>
public sealed partial class EngineMailEditorView
{
    private const double SideBySideWidth = 640;

    private readonly Grid _layout = new();
    private TextBox? _sourceBox;

    private bool IsSourceVisible => _sourceBox is { Visibility: Visibility.Visible };

    private void ShowSource(bool isVisible)
    {
        if (isVisible == IsSourceVisible) return;

        if (isVisible && _sourceBox is null)
        {
            _sourceBox = new TextBox
            {
                AcceptsReturn = true,
                CornerRadius = new CornerRadius(0),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 13,
                IsSpellCheckEnabled = false,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            ScrollViewer.SetVerticalScrollBarVisibility(_sourceBox, ScrollBarVisibility.Auto);
            AutomationProperties.SetAutomationId(_sourceBox, "HtmlSourceTextBox");
            AutomationProperties.SetName(_sourceBox, Translator.Composer_HtmlSource);
            _sourceBox.TextChanged += SourceBox_TextChanged;
            _sourceBox.LostFocus += SourceBox_LostFocus;
            _layout.Children.Add(_sourceBox);
        }

        _sourceBox!.Visibility = isVisible ? Visibility.Visible : Visibility.Collapsed;
        ArrangeSource();

        if (isVisible)
        {
            _sourceBox.Text = Session.Source;
            _sourceBox.Focus(FocusState.Programmatic);
        }
    }

    private void ArrangeSource()
    {
        _layout.ColumnDefinitions.Clear();
        _layout.RowDefinitions.Clear();
        if (!IsSourceVisible) return;

        if (_layout.ActualWidth >= SideBySideWidth)
        {
            _layout.ColumnDefinitions.Add(new ColumnDefinition());
            _layout.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(_sourceBox, 1);
            Grid.SetRow(_sourceBox, 0);
            _sourceBox!.BorderThickness = new Thickness(1, 0, 0, 0);
        }
        else
        {
            _layout.RowDefinitions.Add(new RowDefinition());
            _layout.RowDefinitions.Add(new RowDefinition());
            Grid.SetColumn(_sourceBox, 0);
            Grid.SetRow(_sourceBox, 1);
            _sourceBox!.BorderThickness = new Thickness(0, 1, 0, 0);
        }
    }

    private void Layout_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsSourceVisible && e.PreviousSize.Width >= SideBySideWidth != e.NewSize.Width >= SideBySideWidth) ArrangeSource();
    }

    private void Session_SourceChanged(object? sender, EventArgs e)
    {
        if (IsSourceVisible) _sourceBox!.Text = Session.Source;
    }

    private void SourceBox_TextChanged(object sender, TextChangedEventArgs e) => Session.EditSource(_sourceBox!.Text);

    private void SourceBox_LostFocus(object sender, RoutedEventArgs e) => Session.EndSourceEdit();
}
