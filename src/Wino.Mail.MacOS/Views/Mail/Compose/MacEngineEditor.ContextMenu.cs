using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AppKit;
using CoreGraphics;
using Wino.Core.Domain;
using Wino.Core.Domain.Helpers;
using Wino.Core.Domain.Models.Reader;
using Wino.Editor;
using Wino.Mail.ViewModels;
using Wino.Tuval;
using Wino.Tuval.Editing;
using Wino.Tuval.Selection;

namespace Wino.Mail.MacOS.Views.Mail.Compose;

/// <summary>
/// The composer's context menu (Windows EngineMailEditorView context menu): spelling suggestions, editing and link
/// commands, picture Resize and Describe, drawn in the editor's own theme rather than the app's.
/// </summary>
public sealed partial class MacEngineEditor
{
    private const int MaximumSpellingSuggestions = 5;

    private bool _isDarkEditor;

    /// <summary>
    /// Raised when the user picks Add to calendar or Create task on a date the local model marked in their text. Without
    /// a handler the menu offers neither.
    /// </summary>
    public event EventHandler<(MailDetectedDate Date, bool IsTask)>? DateActionRequested;

    private void AddDateItems(NSMenu menu, ContextMenuRequest request)
    {
        if (DateActionRequested is null)
            return;

        foreach (var target in request.Targets)
        {
            if (target.Kind != ContextTargetKind.Entity || Engine.GetEntityDate(target.Index) is not { } date)
                continue;

            menu.AddItem(MenuItem(MailRenderingPageViewModel.FormatDetectedDate(date), null));
            menu.AddItem(MenuItem(Translator.Reader_Date_AddToCalendar, () => DateActionRequested?.Invoke(this, (date, false))));
            menu.AddItem(MenuItem(Translator.Reader_Date_CreateTask, () => DateActionRequested?.Invoke(this, (date, true))));
            menu.AddItem(NSMenuItem.SeparatorItem);
            return;
        }
    }

    private void View_ContextMenuRequested(object? sender, ContextMenuRequest request)
    {
        var menu = new NSMenu { AutoEnablesItems = false };
        menu.Appearance = NSAppearance.GetAppearance(_isDarkEditor ? NSAppearance.NameDarkAqua : NSAppearance.NameAqua);

        AddDateItems(menu, request);

        if (request.IsEditable && request.MisspelledWord is not null)
        {
            foreach (var suggestion in request.SpellingSuggestions.Take(MaximumSpellingSuggestions))
                menu.AddItem(MenuItem(suggestion, () => _view.ApplySpellingSuggestion(request, suggestion)));

            if (request.SpellingSuggestions.Count == 0)
                menu.AddItem(MenuItem(Translator.Composer_SpellingNoSuggestions, null));

            menu.AddItem(MenuItem(Translator.Composer_SpellingIgnore, () => _view.IgnoreSpelling(request)));
            menu.AddItem(MenuItem(Translator.Composer_SpellingAddToDictionary, () => _view.AddToSpellingDictionary(request)));
            menu.AddItem(NSMenuItem.SeparatorItem);
        }

        if (request.IsEditable)
            menu.AddItem(MenuItem(Translator.MacOSMenu_Cut, () => _view.Cut(), request.HasSelection));

        menu.AddItem(MenuItem(Translator.Buttons_Copy, () => _view.CopySelection(), request.HasSelection));

        if (request.IsEditable)
        {
            menu.AddItem(MenuItem(Translator.MacOSMenu_Paste, () => _view.Paste()));
            menu.AddItem(MenuItem(Translator.Composer_PasteAsPlainText, () => _view.PastePlainText()));
        }

        if (request.IsEditable && request.OnImage)
        {
            menu.AddItem(NSMenuItem.SeparatorItem);
            menu.AddItem(MenuItem(Translator.Composer_ResizePicture, () => RunPictureCommand(Engine.ResizeSelectedImageAsync)));
            menu.AddItem(MenuItem(Translator.Composer_PictureDescription, () => RunPictureCommand(Engine.DescribeSelectedImageAsync)));
        }

        if (request.LinkUrl is { Length: > 0 } linkUrl)
        {
            menu.AddItem(NSMenuItem.SeparatorItem);
            if (Uri.TryCreate(linkUrl, UriKind.Absolute, out var uri))
                menu.AddItem(MenuItem(Translator.Composer_OpenLink, () => _ = OpenLinkAsync(uri)));

            menu.AddItem(MenuItem(LinkCopyText.IsMailAddress(linkUrl) ? Translator.MacOS_Reader_CopyAddress : Translator.Reader_ContextMenu_CopyLink, () => _ = Engine.CopyLinkAsync(linkUrl)));

            if (request.IsEditable && !string.IsNullOrWhiteSpace(_view.EditState?.LinkUrl))
                menu.AddItem(MenuItem(Translator.Composer_RemoveLink, () => _ = RemoveLinkAsync()));
        }

        if (request.IsEditable && _view.CanExecute(EditCommandKind.TableDelete))
        {
            menu.AddItem(NSMenuItem.SeparatorItem);
            menu.AddItem(MenuItem(Translator.Composer_TableAddRow, () => _view.Execute(EditCommandKind.TableAddRow)));
            menu.AddItem(MenuItem(Translator.Composer_TableRemoveRow, () => _view.Execute(EditCommandKind.TableRemoveRow)));
            menu.AddItem(MenuItem(Translator.Composer_TableAddColumn, () => _view.Execute(EditCommandKind.TableAddColumn)));
            menu.AddItem(MenuItem(Translator.Composer_TableRemoveColumn, () => _view.Execute(EditCommandKind.TableRemoveColumn)));
            menu.AddItem(MenuItem(Translator.Composer_TableDelete, () => _view.Execute(EditCommandKind.TableDelete)));
        }

        if (_view.CanExecute(EditCommandKind.MakeIslandEditable))
        {
            menu.AddItem(NSMenuItem.SeparatorItem);
            menu.AddItem(MenuItem(Translator.Composer_EditProtectedContent, () => _view.Execute(EditCommandKind.MakeIslandEditable)));
        }

        menu.AddItem(NSMenuItem.SeparatorItem);
        menu.AddItem(MenuItem(Translator.MacOSMenu_SelectAll, () => _view.SelectAll()));

        menu.PopUpMenu(null, new CGPoint(request.ViewPoint.X, request.ViewPoint.Y), _view);
    }

    private static NSMenuItem MenuItem(string title, Action? action, bool isEnabled = true)
    {
        var item = new NSMenuItem(title, (_, _) => action?.Invoke()) { Enabled = isEnabled && action is not null };
        return item;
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
}
