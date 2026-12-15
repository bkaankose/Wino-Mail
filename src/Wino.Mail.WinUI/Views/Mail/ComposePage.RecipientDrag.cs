using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.ApplicationModel.DataTransfer.DragDrop;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;

namespace Wino.Mail.WinUI.Views.Mail;

/// <summary>
/// Dragging recipient tokens between To, Cc and Bcc (#1322). A drop moves them; Ctrl copies. The page only finds the
/// fields and the position; the view model's collections change.
/// </summary>
public sealed partial class ComposePage
{
    // The drag carries a private format, not text: a text drag over the typing field would be inserted there as text.
    private const string RecipientDragFormat = "Wino.ComposerRecipients";

    private List<AccountContact>? _draggedRecipients;
    private ComposerRecipientField _draggedRecipientsSource;

    private static ComposerRecipientField? GetRecipientField(TokenizingTextBox box)
        => box.Tag?.ToString() switch
        {
            "ToBox" => ComposerRecipientField.To,
            "CCBox" => ComposerRecipientField.Cc,
            "BCCBox" => ComposerRecipientField.Bcc,
            _ => null
        };

    private void RecipientDragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        var recipients = e.Items.OfType<AccountContact>().ToList();
        if (sender is not TokenizingTextBox box || GetRecipientField(box) is not { } field || recipients.Count == 0)
        {
            e.Cancel = true;
            return;
        }

        _draggedRecipients = recipients;
        _draggedRecipientsSource = field;
        e.Data.SetData(RecipientDragFormat, string.Join(";", recipients.Select(recipient => recipient.Address)));
        e.Data.RequestedOperation = DataPackageOperation.Move | DataPackageOperation.Copy;
    }

    private void RecipientDragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
        => _draggedRecipients = null;

    private void RecipientBoxDragOver(object sender, DragEventArgs e)
    {
        if (sender is not TokenizingTextBox box || GetRecipientField(box) is not { } field)
            return;

        string caption;
        if (_draggedRecipients is not null && e.DataView.Contains(RecipientDragFormat))
        {
            var copy = field != _draggedRecipientsSource && e.Modifiers.HasFlag(DragDropModifiers.Control);
            e.AcceptedOperation = copy ? DataPackageOperation.Copy : DataPackageOperation.Move;
            caption = copy ? Translator.Composer_RecipientDropCopy : Translator.Composer_RecipientDropMove;
        }
        else if (e.DataView.Contains(StandardDataFormats.Text))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            caption = Translator.Composer_RecipientDropAdd;
        }
        else
        {
            return;
        }

        e.Handled = true;
        e.DragUIOverride.Caption = caption;
        e.DragUIOverride.IsCaptionVisible = true;
        e.DragUIOverride.IsGlyphVisible = true;
        ShowRecipientDropTarget(box, true);
    }

    private void RecipientBoxDragLeave(object sender, DragEventArgs e)
    {
        if (sender is TokenizingTextBox box)
            ShowRecipientDropTarget(box, false);
    }

    private async void RecipientBoxDrop(object sender, DragEventArgs e)
    {
        if (sender is not TokenizingTextBox box || GetRecipientField(box) is not { } field)
            return;

        ShowRecipientDropTarget(box, false);
        e.Handled = true;
        var targetIndex = GetRecipientDropIndex(box, e);

        if (_draggedRecipients is { } recipients && e.DataView.Contains(RecipientDragFormat))
        {
            var copy = field != _draggedRecipientsSource && e.Modifiers.HasFlag(DragDropModifiers.Control);
            e.AcceptedOperation = copy ? DataPackageOperation.Copy : DataPackageOperation.Move;
            _draggedRecipients = null;
            ViewModel.DropRecipients(recipients, _draggedRecipientsSource, field, targetIndex, copy);
            return;
        }

        if (!e.DataView.Contains(StandardDataFormats.Text))
            return;

        var deferral = e.GetDeferral();
        try
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            var text = await e.DataView.GetTextAsync();
            await ViewModel.DropRecipientTextAsync(text, field, targetIndex);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Dropped text could not be read as recipients.");
        }
        finally
        {
            deferral.Complete();
        }
    }

    /// <summary>
    /// The recipient index the pointer is before, in reading order. Tokens wrap, so a token on an earlier row, or
    /// on the pointer's row with its middle to the left of the pointer, comes before it.
    /// </summary>
    [WinRT.DynamicWindowsRuntimeCast(typeof(TokenizingTextBoxItem))]
    private static int GetRecipientDropIndex(TokenizingTextBox box, DragEventArgs e)
    {
        var index = 0;
        for (var itemIndex = 0; itemIndex < box.Items.Count; itemIndex++)
        {
            if (box.Items[itemIndex] is not AccountContact || box.ContainerFromIndex(itemIndex) is not TokenizingTextBoxItem container)
                continue;

            var position = e.GetPosition(container);
            var before = position.Y > container.ActualHeight
                || (position.Y >= 0 && position.X >= container.ActualWidth / 2);

            if (before)
                index++;
        }

        return index;
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(Brush))]
    private static void ShowRecipientDropTarget(TokenizingTextBox box, bool show)
    {
        if (show && Application.Current.Resources.TryGetValue("SystemControlHighlightListAccentLowBrush", out var brush) && brush is Brush accent)
            box.Background = accent;
        else
            box.ClearValue(Control.BackgroundProperty);
    }
}
