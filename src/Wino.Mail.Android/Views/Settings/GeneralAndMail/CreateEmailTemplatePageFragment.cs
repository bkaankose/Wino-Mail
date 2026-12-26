using Android.Views;
using Android.Widget;
using Google.Android.Material.Button;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Helpers;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.Android.Views.Dialogs;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Settings.GeneralAndMail;

/// <summary>
/// Settings › Email templates › template (Windows CreateEmailTemplatePage, iOS CreateEmailTemplatePageViewController).
/// The title follows the template name. Name, Note, To, Subject and Signature are full-width fields in one group; the Content header
/// precedes the rich text editor (<see cref="WinoHtmlTextEditor"/>, Wino's own composer), set up with the composer font,
/// size, spell check and auto-correct preferences. Delete (existing templates only) is its own group below the editor,
/// and Save is the top app bar action; both return to the list. Navigation parameter: the template id, or
/// none. The route runs OnNavigatedTo and then the template load (iOS InitializeAsync); the loaded HTML, and the edited
/// HTML when the view is recreated, live in the entry.
/// </summary>
public sealed class CreateEmailTemplatePageFragment : SettingsPageFragment<CreateEmailTemplatePageViewModel>, ISettingsPageTitleSource, ISettingsPageBarSource
{
    public string? BarActionTitle => Translator.Buttons_Save;

    public WinoIconGlyph BarActionGlyph => WinoIconGlyph.None;

    public void InvokeBarAction()
    {
        if (CanSave) Run(SaveAsync());
    }

    private const string HtmlKey = "CreateEmailTemplate.Html";
    private const string FocusedKey = "CreateEmailTemplate.Focused";

    private WinoHtmlTextEditor? _editor;
    private EditText? _nameField;
    private MaterialButton? _delete;
    private bool _busy;
    private bool _editorReady;

    public string? PageTitle => ViewModel is not { } vm
        ? null
        : !string.IsNullOrWhiteSpace(vm.TemplateName)
            ? vm.TemplateName.Trim()
            : vm.IsExistingTemplate ? Translator.SettingsEmailTemplates_EditPageTitle : Translator.SettingsEmailTemplates_CreatePageTitle;

    /// <summary>The subtitle follows whether the template exists, so the catalog description is not shown.</summary>
    protected override bool ShowsPageDescription => false;

    /// <summary>The route's activation step: loads the template, keeps its HTML in the entry and fills the editor.</summary>
    public static async Task LoadAsync(PageEntry entry)
    {
        if (entry.ViewModel is not CreateEmailTemplatePageViewModel viewModel) return;
        var html = await viewModel.LoadAsync(entry.Parameter);
        await entry.Dispatcher.ExecuteOnUIThread(() =>
        {
            entry.State[HtmlKey] = html ?? string.Empty;
            (entry.Fragment as CreateEmailTemplatePageFragment)?.ApplyLoadedContent();
        });
    }

    protected override void BuildPage()
    {
        var vm = VM;
        _busy = false;
        _editorReady = false;

        // ---- Name, note and subject ----
        var nameLayout = Bind.TextField(vm, nameof(vm.TemplateName), s => s.TemplateName, (s, v) => s.TemplateName = v,
            Translator.SettingsEmailTemplates_NamePlaceholder);
        _nameField = nameLayout.EditText;
        if (_nameField is { } nameField)
        {
            nameField.ContentDescription = Translator.SettingsEmailTemplates_NameTitle;
            nameField.ImeOptions = global::Android.Views.InputMethods.ImeAction.Next;
        }
        var fields = AddGroup(null);
        fields.Add(StackedCard(Translator.SettingsEmailTemplates_NameTitle, null, WinoIconGlyph.None, nameLayout));

        var descriptionLayout = Bind.TextField(vm, nameof(vm.TemplateDescription), s => s.TemplateDescription, (s, v) => s.TemplateDescription = v,
            Translator.Mobile_Templates_Optional);
        if (descriptionLayout.EditText is { } descriptionField) descriptionField.ContentDescription = Translator.Mobile_Templates_Note;
        fields.Add(StackedCard(Translator.Mobile_Templates_Note, null, WinoIconGlyph.None, descriptionLayout));

        var toLayout = Bind.TextField(vm, nameof(vm.TemplateTo), s => s.TemplateTo, (s, v) => s.TemplateTo = v,
            Translator.Mobile_Templates_Optional);
        if (toLayout.EditText is { } toField) toField.ContentDescription = Translator.SettingsEmailTemplates_ToTitle;
        fields.Add(StackedCard(Translator.SettingsEmailTemplates_ToTitle, null, WinoIconGlyph.None, toLayout));

        var subjectLayout = Bind.TextField(vm, nameof(vm.TemplateSubject), s => s.TemplateSubject, (s, v) => s.TemplateSubject = v,
            Translator.SettingsEmailTemplates_SubjectPlaceholder);
        if (subjectLayout.EditText is { } subjectField) subjectField.ContentDescription = Translator.SettingsEmailTemplates_SubjectTitle;
        fields.Add(StackedCard(Translator.SettingsEmailTemplates_SubjectTitle, null, WinoIconGlyph.None, subjectLayout));

        var signature = Bind.PopUp(vm, s => s.SignatureOptions, option => option.Name,
            nameof(vm.SelectedSignatureOption), s => s.SelectedSignatureOption, (s, v) => s.SelectedSignatureOption = v,
            itemsCollection: vm.SignatureOptions);
        signature.ContentDescription = Translator.SettingsEmailTemplates_SignatureTitle;
        fields.Add(StackedCard(Translator.SettingsEmailTemplates_SignatureTitle, null, WinoIconGlyph.None, signature));

        // ---- Content ----
        var contentTitle = Text(Translator.Mobile_Templates_Content, WinoTextStyle.BodyLargeStrong);
        AndroidX.Core.View.ViewCompat.SetAccessibilityHeading(contentTitle, true);
        contentTitle.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1);
        var contentHeader = Row(contentTitle, BuildPlaceholderButton(subjectLayout.EditText));
        WinoTokens.Pad(contentHeader, Resource.Dimension.wino_space_2xs, Resource.Dimension.wino_space_ml, 0, Resource.Dimension.wino_space_xs);
        Add(contentHeader);
        Add(BuildEditor());

        // ---- Footer: Delete (existing only); Save is the bar action ----
        var delete = SettingsBinder.CreateButton(Ctx, Translator.Mobile_Templates_Delete, outlined: true, WinoIconGlyph.Delete);
        delete.SetTextColor(WinoColors.Critical(Ctx));
        delete.Icon = WinoIcons.Drawable(Ctx, WinoIconGlyph.Delete, WinoTokens.Dp(Ctx, Resource.Dimension.wino_glyph_m), WinoColors.Critical(Ctx));
        Bind.Views.Click(delete, () => Run(DeleteAsync()));
        _delete = delete;


        // Delete is an action row in the error colour, for existing templates only.
        var deleteCard = Card(Translator.Mobile_Templates_Delete, null, WinoIconGlyph.None, delete);
        deleteCard.IsDestructive = true;
        Bind.Visible(deleteCard, vm, nameof(vm.IsExistingTemplate), s => s.IsExistingTemplate);
        AddGroup(null, deleteCard);

        // The title follows the name and whether the template already exists.
        Bind.Bind(vm, nameof(vm.TemplateName), s => s.TemplateName, _ => UpdateTitle());
        Bind.Bind(vm, nameof(vm.IsExistingTemplate), s => s.IsExistingTemplate, _ => UpdateTitle());

        // A recreated view keeps the edited HTML; the editor's text goes back to the entry when the view goes.
        Bindings.Own(new ActionDisposable(() =>
        {
            _editor = null;
            vm.TemplateEditor = null;
            _nameField = null;
            _delete = null;
            _editorReady = false;
            _editorLoading = false;
        }));

        ApplyLoadedContent();
    }

    /// <summary>The menu leaves the focus where it is, so the field that is being edited gets the placeholder.</summary>
    private MaterialButton BuildPlaceholderButton(EditText? subject)
    {
        var button = SettingsBinder.CreateButton(Ctx, Translator.SettingsEmailTemplates_InsertPlaceholder, outlined: true);
        Bind.Views.Click(button, () =>
        {
            var isSubject = subject is { HasFocus: true };
            var menu = new PopupMenu(Ctx, button);
            var placeholders = isSubject ? TemplatePlaceholders.ForSubject : TemplatePlaceholders.ForBody;
            for (int index = 0; index < placeholders.Count; index++) menu.Menu.Add(0, index, index, placeholders[index]);
            menu.MenuItemClick += (_, args) =>
            {
                if (args.Item is not { } item) return;
                var placeholder = placeholders[item.ItemId];
                if (isSubject) subject!.EditableText?.Replace(Math.Max(0, subject.SelectionStart), Math.Max(0, subject.SelectionEnd), new Java.Lang.String(placeholder));
                else if (_editor?.TemplateEditor is { } editor) Run(editor.InsertTextAsync(placeholder));
            };
            menu.Show();
        });
        return button;
    }

    /// <summary>The rich text editor, at least the template editor height tall, with the composer typography and proofing.</summary>
    private View BuildEditor()
    {
        var editor = new WinoHtmlTextEditor(Ctx, Translator.SettingsEmailTemplates_ContentTitle,
            Resource.Dimension.wino_mail_template_editor_min_height);

        // The entry keeps the edited HTML, so a recreated view starts from it.
        editor.ContentChanged += async (_, _) =>
        {
            if (!_editorReady || await editor.GetHtmlAsync() is not { } html) return;
            if (Entry is { IsReleased: false } entry) entry.State[HtmlKey] = html;
        };
        _editor = editor;
        VM.TemplateEditor = editor.TemplateEditor;
        return editor;
    }

    /// <summary>Fills the editor once the template has loaded (now, or when the route's load finishes).</summary>
    private void ApplyLoadedContent()
    {
        if (_editor is not { } editor || Entry is not { } entry || !entry.State.TryGetValue(HtmlKey, out var stored)) return;
        if (!_editorReady && !_editorLoading)
        {
            _editorLoading = true;
            Run(ShowContentAsync(editor, stored as string));
        }
        if (!entry.State.ContainsKey(FocusedKey))
        {
            entry.State[FocusedKey] = true;
            if (!VM.IsExistingTemplate) _nameField?.RequestFocus();
        }
        Refresh();
    }

    private bool _editorLoading;

    private async Task ShowContentAsync(WinoHtmlTextEditor editor, string? html)
    {
        await editor.SetHtmlAsync(html);
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            if (!ReferenceEquals(_editor, editor)) return;
            _editorReady = true;
            Refresh();
        });
    }

    private bool CanSave => _editorReady && !_busy;

    private void Refresh()
    {
        if (_delete is { } delete) delete.Enabled = !_busy;
    }

    /// <summary>The ViewModel validates the name (warning info bar), saves and goes back.</summary>
    private async Task SaveAsync()
    {
        if (!CanSave || _editor is not { } editor) return;
        _busy = true;
        Refresh();
        try
        {
            if (await editor.GetHtmlAsync() is not { } html) return;
            if (Entry is { } entry) entry.State[HtmlKey] = html;
            await VM.SaveAsync(html);
        }
        finally
        {
            await Dispatcher.ExecuteOnUIThread(() =>
            {
                _busy = false;
                Refresh();
            });
        }
    }

    /// <summary>The ViewModel confirms, deletes and goes back.</summary>
    private async Task DeleteAsync()
    {
        if (_busy || !VM.IsExistingTemplate) return;
        _busy = true;
        Refresh();
        try { await VM.DeleteAsync(); }
        finally
        {
            await Dispatcher.ExecuteOnUIThread(() =>
            {
                _busy = false;
                Refresh();
            });
        }
    }

    private async void Run(Task operation)
    {
        try { await operation; }
        catch (ObjectDisposedException) { }
        catch (Exception exception) { ReportError(exception); }
    }
}
