using System.Net;
using System.Text.RegularExpressions;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Settings › Mail › Email templates (Windows EmailTemplatesPage): New template as the navigation bar's "+", then
/// "Your templates" with one card per template (Note glyph, name, description and an italic one-line text preview
/// of its HTML) carrying Edit and Delete buttons. Tapping a card opens it; Delete confirms with the editor's strings and
/// refreshes the list. With no templates a centred empty card explains what templates are for.
/// </summary>
public sealed partial class EmailTemplatesPageViewController(
    EmailTemplatesPageViewModel viewModel,
    IMailDialogService dialogService,
    IDispatcher dispatcher,
    IWinoLogger logger)
    : SettingsPageViewController<EmailTemplatesPageViewModel>(viewModel, dispatcher, logger)
{
    private readonly WinoSettingsGroup _templates = new();
    private WinoSettingsPageIntro? _emptyIntro;
    private BindingScope? _rowScope;
    private bool _rebuildQueued;
    private bool _loaded;

    protected override void BuildPage()
    {
        // iOS shows no page description: New template is the navigation bar's "+".
        var create = BarButton(WinoIconGlyph.Add, Translator.SettingsEmailTemplates_NewTemplateTitle, ViewModel.CreateTemplate);
        create.AccessibilityHint = Translator.SettingsEmailTemplates_NewTemplateDescription;

        _emptyIntro = Intro(Translator.Mobile_Templates_EmptyTitle, Translator.Mobile_Templates_EmptyText, WinoSettingsIllustration.Empty);
        _emptyIntro.Hidden = true;
        Add(_templates);
        Bind.Collection(ViewModel.EmailTemplates, QueueRebuild);
    }

    protected override async Task InitializeAsync(NavigationMode mode, object? parameter)
    {
        await base.InitializeAsync(mode, parameter);
        await ViewModel.LoadAsync();
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            _loaded = true;
            QueueRebuild();
        });
    }

    private void QueueRebuild()
    {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        BeginInvokeOnMainThread(() =>
        {
            _rebuildQueued = false;
            Rebuild();
        });
    }

    /// <summary>One row per template that opens its editor. With no templates the page shows the empty intro instead.</summary>
    private void Rebuild()
    {
        _rowScope?.Dispose();
        _rowScope = Bindings.Own(new BindingScope());
        _templates.Clear();

        var templates = ViewModel.EmailTemplates.ToList();
        foreach (var template in templates)
        {
            var name = string.IsNullOrWhiteSpace(template.Name) ? Translator.SettingsEmailTemplates_EditPageTitle : template.Name;
            _templates.Add(NavigationRow(name, () => ViewModel.OpenTemplate(template)));
        }
        _templates.Hidden = templates.Count == 0;
        if (_emptyIntro is not null) _emptyIntro.Hidden = !_loaded || templates.Count > 0;
    }

    /// <summary>The template's text on one line: block breaks become spaces, markup and entities are removed.</summary>
    internal static string Preview(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return string.Empty;
        var text = HiddenBlocks().Replace(html, string.Empty);
        text = BlockBreaks().Replace(text, "\n");
        text = Tags().Replace(text, string.Empty);
        text = WebUtility.HtmlDecode(text).Replace(' ', ' ');
        var lines = text.Split('\n')
            .Select(line => Whitespace().Replace(line, " ").Trim())
            .Where(line => line.Length > 0);
        return string.Join(" ", lines);
    }

    [GeneratedRegex(@"<(style|script|head)[^>]*>.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HiddenBlocks();

    [GeneratedRegex(@"<br\s*/?>|</(p|div|li|tr|h[1-6]|blockquote|table)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockBreaks();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
