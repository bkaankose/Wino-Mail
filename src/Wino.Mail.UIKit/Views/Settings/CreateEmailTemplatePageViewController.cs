using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Helpers;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.UIKit.Views.Dialogs;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Settings › Email templates › template (Windows CreateEmailTemplatePage). The title follows the template name, with
/// "Edit template" (or "Create a new e-mail template") under it. Name and Description cards carry full-width fields;
/// the Template content header precedes the rich text editor (<see cref="WinoRichTextEditorView"/>: the format
/// toolbar over the composer's editor, at least 270pt tall, as in the signature editor). The footer
/// holds Delete (existing templates only) and the primary Save, which pass the editor HTML to the ViewModel; both
/// return to the list. Navigation parameter: the template id, or none.
/// </summary>
public sealed class CreateEmailTemplatePageViewController(
    CreateEmailTemplatePageViewModel viewModel,
    IServiceProvider services,
    IDispatcher dispatcher,
    IWinoLogger logger)
    : SettingsPageViewController<CreateEmailTemplatePageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private const double MinimumEditorHeight = 270;
    private const double PreferredEditorHeight = 360;

    private WinoRichTextEditorView? _editor;
    private UIBarButtonItem? _save;
    private bool _busy;
    private bool _editorDisposed;

    public string? PageTitle => !string.IsNullOrWhiteSpace(ViewModel.TemplateName)
        ? ViewModel.TemplateName.Trim()
        : ViewModel.IsExistingTemplate ? Translator.SettingsEmailTemplates_EditPageTitle : Translator.SettingsEmailTemplates_CreatePageTitle;


    public event EventHandler? PageTitleChanged;

    public override bool HasPendingWork => base.HasPendingWork || _busy;

    protected override void BuildPage()
    {
        var vm = ViewModel;

        _save = BarButton(WinoIconGlyph.Save, Translator.Buttons_Save, () => Run(SaveAsync()));

        var subject = Bind.TextRow(vm, Translator.SettingsEmailTemplates_SubjectTitle, nameof(vm.TemplateSubject), s => s.TemplateSubject, (s, v) => s.TemplateSubject = v,
            Translator.SettingsEmailTemplates_SubjectPlaceholder);

        AddSection(null, null,
            Bind.TextRow(vm, Translator.SettingsEmailTemplates_NameTitle, nameof(vm.TemplateName), s => s.TemplateName, (s, v) => s.TemplateName = v,
                Translator.SettingsEmailTemplates_NamePlaceholder),
            Bind.TextRow(vm, Translator.Mobile_Templates_Note, nameof(vm.TemplateDescription), s => s.TemplateDescription, (s, v) => s.TemplateDescription = v,
                Translator.Mobile_Templates_Optional),
            Bind.TextRow(vm, Translator.SettingsEmailTemplates_ToTitle, nameof(vm.TemplateTo), s => s.TemplateTo, (s, v) => s.TemplateTo = v,
                Translator.Mobile_Templates_Optional),
            subject,
            Bind.ChoiceRow<CreateEmailTemplatePageViewModel, EmailTemplateSignatureOption>(vm, Translator.SettingsEmailTemplates_SignatureTitle,
                s => s.SignatureOptions.ToList(), option => option.Name,
                nameof(vm.SelectedSignatureOption), s => s.SelectedSignatureOption, (s, v) => s.SelectedSignatureOption = v,
                itemsProperty: nameof(vm.SignatureOptions)));

        var content = new WinoSettingsRow(string.Empty) { Detail = BuildEditor() };
        AddSection(Translator.Mobile_Templates_Content, null, content, PlaceholderRow(subject.Trailing as UITextField));

        var delete = ActionRowFor(Translator.Mobile_Templates_Delete, () => Run(DeleteAsync()), destructive: true);
        Bind.Visible(delete, vm, nameof(vm.IsExistingTemplate), s => s.IsExistingTemplate);
        AddSection(null, null, delete);

        // The title follows the name and whether the template already exists.
        Bind.Bind(vm, nameof(vm.TemplateName), s => s.TemplateName, _ => PageTitleChanged?.Invoke(this, EventArgs.Empty));
        Bind.Bind(vm, nameof(vm.IsExistingTemplate), s => s.IsExistingTemplate, _ => PageTitleChanged?.Invoke(this, EventArgs.Empty));
        Refresh();
    }

    /// <summary>The menu leaves the keyboard focus where it is, so the field that is being edited gets the placeholder.</summary>
    private WinoSettingsRow PlaceholderRow(UITextField? subject)
    {
        var button = new UIButton(UIButtonType.System)
        {
            ShowsMenuAsPrimaryAction = true,
            HorizontalAlignment = UIControlContentHorizontalAlignment.Leading,
            Menu = UIMenu.Create([UIDeferredMenuElement.CreateUncached(completion =>
            {
                var isSubject = subject is { IsFirstResponder: true };
                completion((isSubject ? TemplatePlaceholders.ForSubject : TemplatePlaceholders.ForBody)
                    .Select(placeholder => (UIMenuElement)UIAction.Create(placeholder, null, null, _ =>
                    {
                        if (isSubject) subject!.InsertText(placeholder);
                        else if (_editor is { } editor && !_editorDisposed) Run(editor.TemplateEditor.InsertTextAsync(placeholder));
                    })).ToArray());
            })])
        };
        button.SetTitle(Translator.SettingsEmailTemplates_InsertPlaceholder, UIControlState.Normal);
        return new WinoSettingsRow(string.Empty) { Detail = button };
    }

    /// <summary>The rich text editor (format toolbar and editor surface) at the composer's preferred height.</summary>
    private UIView BuildEditor()
    {
        var editor = new WinoRichTextEditorView(Translator.SettingsEmailTemplates_ContentTitle, services, ReportError);
        var preferred = editor.EditorSurface.HeightAnchor.ConstraintEqualTo((nfloat)PreferredEditorHeight);
        preferred.Priority = 750;
        NSLayoutConstraint.ActivateConstraints(
        [
            editor.EditorSurface.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)MinimumEditorHeight),
            preferred
        ]);
        EventHandler ready = (_, _) => Refresh();
        editor.ReadyChanged += ready;
        Bindings.Own(new ActionDisposable(() => editor.ReadyChanged -= ready));
        _editor = editor;
        ViewModel.TemplateEditor = editor.TemplateEditor;
        return editor;
    }

    protected override async Task InitializeAsync(NavigationMode mode, object? parameter)
    {
        await base.InitializeAsync(mode, parameter);
        var html = await ViewModel.LoadAsync(parameter);
        var dark = false;
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            dark = WinoTraits.IsDark(TraitCollection);
        });
        await LoadEditorAsync(html, dark);
    }

    protected override async Task DeactivateAsync()
    {
        await base.DeactivateAsync();
        await DisposeEditorAsync();
    }

    /// <summary>Renders the template once the editor session is up; the view applies the composer preferences and theme.</summary>
    private async Task LoadEditorAsync(string? html, bool dark)
    {
        if (_editor is not { } editor || _editorDisposed) return;
        await editor.LoadAsync(html, dark);
    }

    private bool CanSave => _editor is { IsReady: true } && !_editorDisposed && !_busy;

    private void Refresh()
    {
        if (_save is { } save) save.Enabled = CanSave;
    }

    /// <summary>The ViewModel validates the name (warning info bar), saves and goes back.</summary>
    private async Task SaveAsync()
    {
        if (!CanSave || _editor is not { } editor) return;
        _busy = true;
        Refresh();
        try
        {
            View?.EndEditing(true);
            var html = await editor.GetHtmlBodyAsync() ?? string.Empty;
            await ViewModel.SaveAsync(html);
        }
        finally
        {
            await Dispatcher.ExecuteOnUIThread(() =>
            {
                _busy = false;
                if (!_editorDisposed) Refresh();
            });
        }
    }

    /// <summary>The ViewModel confirms, deletes and goes back.</summary>
    private async Task DeleteAsync()
    {
        if (_busy || !ViewModel.IsExistingTemplate) return;
        _busy = true;
        Refresh();
        try { await ViewModel.DeleteAsync(); }
        finally
        {
            await Dispatcher.ExecuteOnUIThread(() =>
            {
                _busy = false;
                if (!_editorDisposed) Refresh();
            });
        }
    }

    private async Task DisposeEditorAsync()
    {
        if (_editorDisposed) return;
        _editorDisposed = true;
        ViewModel.TemplateEditor = null;
        if (_editor is not { } editor) return;
        try { await editor.DisposeAsync(); }
        catch (Exception exception) { ReportError(exception); }
    }

    private async void Run(Task operation)
    {
        try { await operation; }
        catch (ObjectDisposedException) { }
        catch (Exception exception) { ReportError(exception); }
    }
}
