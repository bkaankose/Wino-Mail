using System;
using System.Linq;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.System;
using Wino.Mail.ViewModels;
using Wino.Mail.WinUI.Helpers;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// The composer's recipient field. While a screen reader listens, the list fails selection changes made from the
/// keyboard with E_UNEXPECTED (#1262). The toolkit makes them inside its own key handlers, where nothing catches the
/// error and the process ends. The native cause is not known: replacing the toolkit's automation peer did not help.
/// This box handles Left, Right, Delete and Backspace on recipients itself and never touches the selection: focus
/// alone decides what moves and what is removed.
/// </summary>
public sealed partial class RecipientTokenBox : TokenizingTextBox
{
    /// <summary>
    /// Delete or Backspace on a recipient. The owner removes it from the collection behind the box; the toolkit's
    /// TokenItemRemoved still covers the remove button.
    /// </summary>
    public event TypedEventHandler<RecipientTokenBox, object>? RecipientRemoveRequested;

    /// <summary>
    /// Text with more than one recipient was pasted into the typing field, such as a column copied from a
    /// spreadsheet. The box does not insert it: a single-line text box keeps only the first line, and the toolkit
    /// would add the rest one token at a time. The owner adds the recipients in one batch.
    /// </summary>
    public event TypedEventHandler<RecipientTokenBox, string>? RecipientListPasted;

    public RecipientTokenBox()
    {
        GotFocus += TypingFieldGotFocus;
    }

    // The typing field is recreated as tokens are added, so each one is hooked when it takes focus; a paste needs focus.
    [WinRT.DynamicWindowsRuntimeCast(typeof(TextBox))]
    private void TypingFieldGotFocus(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not TextBox textBox)
            return;

        textBox.Paste -= TypingFieldPaste;
        textBox.Paste += TypingFieldPaste;
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(TextBox))]
    private async void TypingFieldPaste(object sender, TextControlPasteEventArgs e)
    {
        if (sender is not TextBox textBox)
            return;

        var content = Clipboard.GetContent();
        if (!content.Contains(StandardDataFormats.Text))
            return;

        e.Handled = true;

        string text;
        try
        {
            text = await content.GetTextAsync();
        }
        catch (Exception)
        {
            // The clipboard can be locked or emptied by another app between the check and the read.
            return;
        }

        if (ComposeRecipientRules.IsList(text))
            RecipientListPasted?.Invoke(this, text);
        else
            TypeText(textBox, text.Trim('\r', '\n', '\t'));
    }

    /// <summary>
    /// Puts the caret at the end of the typing field after recipients were added, appending <paramref name="text"/>,
    /// and scrolls it into view: the field has a maximum height and scrolls, and the typing field is its last item.
    /// </summary>
    public void ShowTypingField(string? text = null)
        => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => ShowTypingFieldNow(text));

    [WinRT.DynamicWindowsRuntimeCast(typeof(TokenizingTextBoxItem))]
    [WinRT.DynamicWindowsRuntimeCast(typeof(TextBox))]
    private void ShowTypingFieldNow(string? text)
    {
        if (Items.Count == 0 || ContainerFromIndex(Items.Count - 1) is not TokenizingTextBoxItem typingItem ||
            typingItem.FindDescendants<TextBox>().FirstOrDefault() is not { } textBox)
            return;

        if (!string.IsNullOrEmpty(text))
            textBox.Text = string.IsNullOrWhiteSpace(textBox.Text) ? text : $"{textBox.Text.TrimEnd()}, {text}";

        FocusTypingField(typingItem, atEnd: true);
        typingItem.StartBringIntoView();
    }

    // The toolkit's PreviewKeyDown handler is subscribed in its constructor; this override runs before any handler.
    [WinRT.DynamicWindowsRuntimeCast(typeof(TextBox))]
    protected override void OnPreviewKeyDown(KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.A or VirtualKey.C or VirtualKey.X && AltGrKeys.IsDown()
            && XamlRoot is not null && FocusManager.GetFocusedElement(XamlRoot) is TextBox typingField)
        {
            // The toolkit reads A, C and X with Control as Select all, Copy and Cut, also for AltGr (#1261), and
            // handling the key first also stops the text box from typing it, so the box types the character itself.
            e.Handled = true;
            TypeText(typingField, AltGrKeys.GetText(e.Key, e.KeyStatus.ScanCode));
            return;
        }

        base.OnPreviewKeyDown(e);

        if (e.Handled || XamlRoot is null || FocusManager.GetFocusedElement(XamlRoot) is not TokenizingTextBoxItem token)
            return;

        var index = IndexFromContainer(token);
        if (index < 0 || Items[index] is ITokenStringContainer)
            return;

        e.Handled = e.Key switch
        {
            VirtualKey.Left => MoveFrom(index, -1),
            VirtualKey.Right => MoveFrom(index, 1),
            VirtualKey.Delete or VirtualKey.Back => RemoveFrom(index),
            _ => false,
        };
    }

    private static void TypeText(TextBox textBox, string text)
    {
        if (text.Length == 0)
            return;

        var start = textBox.SelectionStart;
        textBox.Text = textBox.Text.Remove(start, textBox.SelectionLength).Insert(start, text);
        textBox.Select(start + text.Length, 0);
    }

    /// <summary>
    /// Moves from the typing field at <paramref name="textBox"/> to the recipient beside it when the caret is at that
    /// edge. Backspace at the start moves like Left, so a second Backspace removes the recipient.
    /// </summary>
    [WinRT.DynamicWindowsRuntimeCast(typeof(TokenizingTextBoxItem))]
    public bool MoveFromTypingField(TextBox textBox, VirtualKey key)
    {
        if (textBox.SelectionLength != 0)
            return false;

        int step;
        if (key is VirtualKey.Left or VirtualKey.Back && textBox.SelectionStart == 0)
            step = -1;
        else if (key == VirtualKey.Right && textBox.SelectionStart == textBox.Text.Length)
            step = 1;
        else
            return false;

        DependencyObject? parent = textBox;
        while (parent is not null and not TokenizingTextBoxItem)
            parent = VisualTreeHelper.GetParent(parent);

        return parent is TokenizingTextBoxItem typingItem && MoveFrom(IndexFromContainer(typingItem), step);
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(TokenizingTextBoxItem))]
    private bool MoveFrom(int index, int step)
    {
        var targetIndex = index + step;
        if (index < 0 || targetIndex < 0 || targetIndex >= Items.Count ||
            ContainerFromIndex(targetIndex) is not TokenizingTextBoxItem target)
            return false;

        return Items[targetIndex] is ITokenStringContainer
            ? FocusTypingField(target, atEnd: step < 0)
            : target.Focus(FocusState.Keyboard);
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(TokenizingTextBoxItem))]
    private bool RemoveFrom(int index)
    {
        var item = Items[index];
        RecipientRemoveRequested?.Invoke(this, item);

        if (Items.IndexOf(item) >= 0)
            return true;

        var nextIndex = index > 0 ? index - 1 : Items.Count - 1;
        if (nextIndex >= 0 && ContainerFromIndex(nextIndex) is TokenizingTextBoxItem next)
        {
            if (Items[nextIndex] is ITokenStringContainer)
                FocusTypingField(next, atEnd: true);
            else
                next.Focus(FocusState.Keyboard);
        }

        return true;
    }

    private static bool FocusTypingField(TokenizingTextBoxItem item, bool atEnd)
    {
        if (item.FindDescendants<TextBox>().FirstOrDefault() is not { } textBox)
            return false;

        textBox.SelectionStart = atEnd ? textBox.Text.Length : 0;
        textBox.SelectionLength = 0;
        return textBox.Focus(FocusState.Keyboard);
    }
}
