using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Helpers;
using Wino.Core.Domain.Models.Reader;
using Wino.Editor;
using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;
using Wino.Tuval;
using Wino.Tuval.Editing;

namespace Wino.Mail.Linux.Rendering;

/// <summary>
/// The editor's context menu (Windows EngineMailEditorView, macOS <c>MacEngineEditor.ContextMenu</c>): spelling guesses
/// with Ignore and Add to dictionary, editing and link commands, picture Resize and Describe, and editing protected content.
/// A date the local model marked in the user's text opens an event or a task, when the composer handles
/// <see cref="DateActionRequested"/>.
/// </summary>
internal sealed partial class LinuxEngineEditor
{
    private const int MaximumSpellingSuggestions = 5;

    private WinoMenuPopover? _menu;

    /// <summary>Add to calendar or Create task on a marked date; without a handler the menu offers neither.</summary>
    public event EventHandler<EditorDateAction>? DateActionRequested;

    private void View_ContextMenuRequested(object? sender, ContextMenuRequest request)
    {
        if (_disposed) return;

        var menu = WinoMenus.Create();
        AddDateItems(menu, request);
        if (request.IsEditable && request.MisspelledWord is not null)
        {
            foreach (var suggestion in request.SpellingSuggestions.Take(MaximumSpellingSuggestions))
                menu.Item(suggestion, () => _view.ApplySpellingSuggestion(request, suggestion));

            if (request.SpellingSuggestions.Count == 0)
                menu.Item(Translator.Composer_SpellingNoSuggestions, static () => { }, enabled: false);

            menu.Item(Translator.Composer_SpellingIgnore, () => _view.IgnoreSpelling(request));
            menu.Item(Translator.Composer_SpellingAddToDictionary, () => _view.AddToSpellingDictionary(request));
            menu.Separator();
        }

        if (request.IsEditable)
            menu.Item(Translator.MacOSMenu_Cut, () => _view.Cut(), request.HasSelection);

        menu.Item(Translator.Buttons_Copy, () => _view.CopySelection(), request.HasSelection, icon: WinoIconGlyph.Copy);

        if (request.IsEditable)
        {
            menu.Item(Translator.MacOSMenu_Paste, _view.Paste, icon: WinoIconGlyph.ClipboardPaste);
            menu.Item(Translator.Composer_PasteAsPlainText, _view.PastePlainText);
        }

        if (request.IsEditable && request.OnImage)
        {
            menu.Separator();
            menu.Item(Translator.Composer_ResizePicture, () => RunPictureCommand(Engine.ResizeSelectedImageAsync));
            menu.Item(Translator.Composer_PictureDescription, () => RunPictureCommand(Engine.DescribeSelectedImageAsync));
        }

        if (request.LinkUrl is { Length: > 0 } linkUrl)
        {
            menu.Separator();
            if (Uri.TryCreate(linkUrl, UriKind.Absolute, out var uri))
                menu.Item(Translator.Composer_OpenLink, () => _ = OpenLinkAsync(uri), icon: WinoIconGlyph.OpenInNewWindow);

            menu.Item(LinkCopyText.IsMailAddress(linkUrl) ? Translator.MacOS_Reader_CopyAddress : Translator.Reader_ContextMenu_CopyLink, () => _ = Engine.CopyLinkAsync(linkUrl), icon: WinoIconGlyph.Copy);

            if (request.IsEditable && !string.IsNullOrWhiteSpace(_view.EditState?.LinkUrl))
                menu.Item(Translator.Composer_RemoveLink, () => _ = RemoveLinkAsync(), icon: WinoIconGlyph.LinkDismiss);
        }

        if (request.IsEditable && _view.CanExecute(EditCommandKind.TableDelete))
        {
            menu.Separator();
            menu.Item(Translator.Composer_TableAddRow, () => _view.Execute(EditCommandKind.TableAddRow));
            menu.Item(Translator.Composer_TableRemoveRow, () => _view.Execute(EditCommandKind.TableRemoveRow));
            menu.Item(Translator.Composer_TableAddColumn, () => _view.Execute(EditCommandKind.TableAddColumn));
            menu.Item(Translator.Composer_TableRemoveColumn, () => _view.Execute(EditCommandKind.TableRemoveColumn));
            menu.Item(Translator.Composer_TableDelete, () => _view.Execute(EditCommandKind.TableDelete));
        }

        if (_view.CanExecute(EditCommandKind.MakeIslandEditable))
        {
            menu.Separator();
            menu.Item(Translator.Composer_EditProtectedContent, () => _view.Execute(EditCommandKind.MakeIslandEditable));
        }

        menu.Separator();
        menu.Item(Translator.MacOSMenu_SelectAll, _view.SelectAll);

        CloseContextMenu();
        _menu = ContextMenu.Show(_view.FocusWidget, menu.Build(), request.ViewPoint.X, request.ViewPoint.Y, () => _menu = null);
    }

    private void CloseContextMenu()
    {
        if (_menu is { IsOpen: true } open) open.Popdown();
        _menu = null;
    }

    private async void RunPictureCommand(Func<CancellationToken, Task> command)
    {
        try
        {
            await command(CancellationToken.None);
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception exception)
        {
            OperationFailed?.Invoke(this, exception);
        }
    }

    private async Task RemoveLinkAsync()
    {
        try
        {
            await Engine.ExecuteCommandAsync(EditorCommand.RemoveLink());
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void AddDateItems(WinoMenuBuilder menu, ContextMenuRequest request)
    {
        if (DateActionRequested is null) return;
        foreach (var target in request.Targets)
        {
            if (target.Kind != ContextTargetKind.Entity || Engine.GetEntityDate(target.Index) is not { } date) continue;
            menu.Item(MailRenderingPageViewModel.FormatDetectedDate(date), static () => { }, enabled: false);
            menu.Item(Translator.Reader_Date_AddToCalendar, () => DateActionRequested?.Invoke(this, new EditorDateAction(date, IsTask: false)));
            menu.Item(Translator.Reader_Date_CreateTask, () => DateActionRequested?.Invoke(this, new EditorDateAction(date, IsTask: true)));
            menu.Separator();
            return;
        }
    }
}

/// <summary>A date marked in the editor and what the user wants from it: a task, or else an event.</summary>
internal sealed record EditorDateAction(MailDetectedDate Date, bool IsTask);
