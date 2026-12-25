using Android.Views;
using Android.Widget;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;

namespace Wino.Mail.Android.Views.Settings.GeneralAndMail;

/// <summary>
/// Settings › Mail › Email templates (design Templates page): the New template action is the bar button; each template is
/// a navigation row whose summary line is its description and that opens the editor, where Delete lives. With no
/// templates the empty illustration explains what a template is. The route runs OnNavigatedTo and then the template
/// load (iOS InitializeAsync); the entry remembers that the load finished so a recreated view does not flash the empty state.
/// </summary>
public sealed partial class EmailTemplatesPageFragment : SettingsPageFragment<EmailTemplatesPageViewModel>, ISettingsPageBarSource
{
    public string? BarActionTitle => Translator.SettingsEmailTemplates_NewTemplateTitle;

    public WinoIconGlyph BarActionGlyph => WinoIconGlyph.Add;

    public void InvokeBarAction() => VM.CreateTemplate();

    private const string LoadedKey = "EmailTemplates.Loaded";

    private WinoSettingsGroup? _list;
    private View? _empty;

    /// <summary>The intro carries the action, so the catalog description is not repeated above it.</summary>
    protected override bool ShowsPageDescription => false;

    /// <summary>The route's activation step: loads the templates, then marks the entry loaded and refreshes its view.</summary>
    public static async Task LoadAsync(PageEntry entry)
    {
        if (entry.ViewModel is not EmailTemplatesPageViewModel viewModel) return;
        await viewModel.LoadAsync();
        await entry.Dispatcher.ExecuteOnUIThread(() =>
        {
            entry.State[LoadedKey] = true;
            (entry.Fragment as EmailTemplatesPageFragment)?.Rebuild();
        });
    }

    private bool IsLoaded => Entry?.State.ContainsKey(LoadedKey) == true;

    protected override void BuildPage()
    {
        var vm = VM;
        _list = Add(new WinoSettingsGroup(Ctx) { Visibility = ViewStates.Gone });

        var empty = new WinoSettingsPageIntro(Ctx, WinoSettingsArt.Empty, Translator.Mobile_Templates_EmptyTitle, Translator.Mobile_Templates_EmptyText, null);
        empty.Visibility = ViewStates.Gone;
        _empty = Add(empty, fullWidth: true);

        Bindings.Own(new ActionDisposable(() =>
        {
            _list = null;
            _empty = null;
        }));
        Bind.Collection(vm.EmailTemplates, Rebuild);

        // The entry outlives its view: a view built again after the editor shows the template saved or deleted there.
        if (IsLoaded && Entry is { } entry) ReloadAfterReturn(entry);
    }

    private async void ReloadAfterReturn(PageEntry entry)
    {
        try { await LoadAsync(entry); }
        catch (Exception exception) { ReportError(exception); }
    }

    private void Rebuild()
    {
        if (_list is not { } list || View is null) return;
        list.Clear();

        var templates = VM.EmailTemplates.ToList();
        foreach (var template in templates) list.Add(TemplateCard(template));

        var hasItems = templates.Count > 0;
        list.Visibility = hasItems ? ViewStates.Visible : ViewStates.Gone;
        if (_empty is not null) _empty.Visibility = IsLoaded && !hasItems ? ViewStates.Visible : ViewStates.Gone;
    }

    /// <summary>One template row: its name, its description as the summary line, and a chevron. A tap opens the editor.</summary>
    private WinoSettingsCard TemplateCard(EmailTemplate template)
    {
        var name = string.IsNullOrWhiteSpace(template.Name) ? Translator.SettingsEmailTemplates_EditPageTitle : template.Name;
        var card = NavigationCard(name, null, WinoIconGlyph.None, () => VM.OpenTemplate(template));
        card.Value = string.IsNullOrWhiteSpace(template.Description) ? null : template.Description;
        return card;
    }
}
