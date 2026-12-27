using System;
using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.WinUI.Dialogs;

/// <summary>Reads the mail file when it opens; closing it stops a read that is still running.</summary>
public sealed partial class MailFileImportDialog : ContentDialog
{
    private readonly CancellationTokenSource _readCancellation = new();

    internal MailFileImportDialogModel Model { get; }

    public MailFileImportDialog(MailFileImportDialogModel model)
    {
        Model = model ?? throw new ArgumentNullException(nameof(model));

        InitializeComponent();
    }

    private async void DialogOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        await Model.LoadAsync(_readCancellation.Token);

        // Import is disabled when the dialog opens, so the focus went to Cancel. The picker takes it only after its first layout.
        if (Model.IsReady)
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AccountPicker.Focus(FocusState.Programmatic));
    }

    private void DialogClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
        => _readCancellation.Cancel();

    internal static Thickness GetIndent(int depth) => new(depth * 20, 0, 0, 0);
}
