using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Wino.Core.Domain.Helpers;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.WinUI;
using Wino.Mail.WinUI.Helpers;
using Wino.Mail.WinUI.Views.Abstract;

namespace Wino.Mail.WinUI.Views.Settings;

public sealed partial class CreateEmailTemplatePage : CreateEmailTemplatePageAbstract
{
    // The flyout takes the focus, so the field that had it last gets the placeholder.
    private bool _isSubjectTarget;

    public CreateEmailTemplatePage()
    {
        InitializeComponent();
        TemplateEditor.IsEditorDarkMode = WinoApplication.Current.UnderlyingThemeService.IsUnderlyingThemeDark();
    }

    protected async override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        ViewModel.TemplateEditor = TemplateEditor.Session;
        var htmlContent = await ViewModel.LoadAsync(e.Parameter);
        var preferences = WinoApplication.Current.Services.GetRequiredService<IPreferencesService>();

        try
        {
            await TemplateEditor.Session.SetDefaultTypographyAsync(preferences.ComposerFont, preferences.ComposerFontSize);
            await TemplateEditor.Session.RenderHtmlAsync(htmlContent ?? string.Empty);
        }
        catch (ObjectDisposedException)
        {
            // The page was left before the editor showed the template.
            return;
        }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "The template editor failed to load the template.");
        }

        if (!ViewModel.IsExistingTemplate)
        {
            TemplateNameTextBox.Focus(FocusState.Programmatic);
        }
    }

    protected override async void OnNavigatingFrom(NavigatingCancelEventArgs e)
    {
        base.OnNavigatingFrom(e);
        ViewModel.TemplateEditor = null;
        await TemplateEditor.Session.DisposeAsync();
    }

    private async void SaveClicked(object sender, RoutedEventArgs e)
    {
        string htmlContent;

        try
        {
            htmlContent = await TemplateEditor.Session.GetHtmlBodyAsync() ?? string.Empty;
        }
        catch (Exception exception) when (exception is ObjectDisposedException or InvalidOperationException)
        {
            // The editor never showed the template, so its content would replace the saved one with nothing.
            return;
        }

        await ViewModel.SaveAsync(htmlContent);
    }

    private async void DeleteClicked(object sender, RoutedEventArgs e)
    {
        await ViewModel.DeleteAsync();
    }

    private void TemplateSubjectGotFocus(object sender, RoutedEventArgs e) => _isSubjectTarget = true;

    private void TemplateEditorGotFocus(object sender, RoutedEventArgs e) => _isSubjectTarget = false;

    [WinRT.DynamicWindowsRuntimeCast(typeof(MenuFlyout))]
    private void PlaceholderFlyoutOpening(object? sender, object e)
    {
        if (sender is not MenuFlyout flyout) return;

        flyout.Items.Clear();
        foreach (var placeholder in _isSubjectTarget ? TemplatePlaceholders.ForSubject : TemplatePlaceholders.ForBody)
        {
            var item = new MenuFlyoutItem { Text = placeholder };
            item.Click += (_, _) => InsertPlaceholder(placeholder);
            flyout.Items.Add(item);
        }
    }

    private async void InsertPlaceholder(string placeholder)
    {
        if (_isSubjectTarget)
        {
            TemplateSubjectTextBox.Focus(FocusState.Programmatic);
            TemplateSubjectTextBox.SelectedText = placeholder;
            TemplateSubjectTextBox.Select(TemplateSubjectTextBox.SelectionStart + placeholder.Length, 0);
            return;
        }

        try { await TemplateEditor.Session.InsertTextAsync(placeholder); }
        catch (ObjectDisposedException)
        {
            // The page was left while the flyout was open.
        }
    }

    private void EditorLinkOpenRequested(object? sender, Uri uri) => EditorLinkLauncher.Open(uri);
}
