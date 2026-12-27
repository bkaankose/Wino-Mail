using AppKit;
using CoreGraphics;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.MailFileImport;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>
/// Import from an Outlook data file (Windows MailFileImportDialog) as a sheet. The open panel that picked the file grants
/// the sandboxed app access to it until the app quits, so the import can read it after the sheet closed.
/// </summary>
public sealed partial class AppKitDialogService
{
    private const int FolderIndent = 20;

#if DEBUG
    /// <summary>Set by the debug bridge to pick a file in place of the open panel.</summary>
    internal static string? DebugPickedFile { get; set; }

    internal static MailFileImportDialogModel? DebugMailFileImport { get; private set; }
#endif

    public async Task<MailFileImportRequest?> ShowMailFileImportDialogAsync(string filePath)
    {
        if (services?.GetService<IMailFileImportService>() is not { } importService) return null;

        var model = new MailFileImportDialogModel(importService, filePath);
#if DEBUG
        DebugMailFileImport = model;
        try { return await PresentAsync(window => PresentMailFileImport(window, model)); }
        finally { DebugMailFileImport = null; }
#else
        return await PresentAsync(window => PresentMailFileImport(window, model));
#endif
    }

    private static Task<MailFileImportRequest?> PresentMailFileImport(NSWindow window, MailFileImportDialogModel model)
    {
        var completion = new TaskCompletionSource<MailFileImportRequest?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellation = new CancellationTokenSource();
        var sheet = new NSWindow(new CGRect(0, 0, 500, 540), NSWindowStyle.Titled | NSWindowStyle.Resizable, NSBackingStore.Buffered, false);
        sheet.ReleaseWhenClosed(false);
        sheet.MinSize = new CGSize(440, 440);

        var reading = WinoStyle.Label(Translator.MailFileImport_Reading, WinoStyle.Description, WinoStyle.SecondaryText);
        var error = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.PrimaryText, 0);

        var accountLabel = WinoStyle.Label(Translator.MailFileImport_Account, WinoStyle.Body);
        var account = WinoAccessibility.Label(new NSPopUpButton { TranslatesAutoresizingMaskIntoConstraints = false }, Translator.MailFileImport_Account);
        account.Activated += (_, _) =>
        {
            if (account.IndexOfSelectedItem is >= 0 and var index && index < model.Accounts.Count) model.SelectedAccount = model.Accounts[(int)index];
        };

        var nameLabel = WinoStyle.Label(Translator.MailFileImport_FolderName, WinoStyle.Body);
        var name = WinoAccessibility.Label(new NSTextField { StringValue = model.RootFolderName, TranslatesAutoresizingMaskIntoConstraints = false }, Translator.MailFileImport_FolderName);
        name.Changed += (_, _) => model.RootFolderName = name.StringValue;

        var foldersLabel = WinoStyle.Label(Translator.MailFileImport_Folders, WinoStyle.Body);
        var selectedCount = WinoStyle.Label(string.Empty, WinoStyle.Description, WinoStyle.SecondaryText);
        var foldersHeader = WinoLayout.HStack(WinoStyle.Space2, foldersLabel, WinoLayout.Spacer(), selectedCount);

        var document = new WinoSurfaceView { TranslatesAutoresizingMaskIntoConstraints = false };
        var rows = WinoLayout.VStack(WinoStyle.Space2);
        rows.TranslatesAutoresizingMaskIntoConstraints = false;
        document.AddSubview(rows);
        NSLayoutConstraint.ActivateConstraints(
        [
            rows.TopAnchor.ConstraintEqualTo(document.TopAnchor, 8),
            rows.LeadingAnchor.ConstraintEqualTo(document.LeadingAnchor, 8),
            rows.TrailingAnchor.ConstraintEqualTo(document.TrailingAnchor, -12),
            rows.BottomAnchor.ConstraintEqualTo(document.BottomAnchor, -8)
        ]);
        var scroll = new NSScrollView { DocumentView = document, HasVerticalScroller = true, DrawsBackground = false, BorderType = NSBorderType.BezelBorder, TranslatesAutoresizingMaskIntoConstraints = false };
        document.WidthAnchor.ConstraintEqualTo(scroll.ContentView.WidthAnchor).Active = true;

        var range = WinoStyle.Label(string.Empty, WinoStyle.Description, WinoStyle.PrimaryText, 0);
        var upload = WinoStyle.Label(Translator.MailFileImport_UploadNotice, WinoStyle.Description, WinoStyle.SecondaryText, 0);
        var otherItems = WinoStyle.Label(Translator.MailFileImport_OtherItemsNotice, WinoStyle.Description, WinoStyle.SecondaryText, 0);

        var cancel = new NSButton { Title = Translator.Buttons_Cancel, BezelStyle = NSBezelStyle.Rounded, KeyEquivalent = "\u001b" };
        var import = new NSButton { Title = Translator.Buttons_Import, BezelStyle = NSBezelStyle.Rounded, KeyEquivalent = "\r", Enabled = false };

        var subscriptions = new List<Action>();
        var filled = false;

        void Finish(MailFileImportRequest? result)
        {
            cancellation.Cancel();
            if (completion.TrySetResult(result)) window.EndSheet(sheet);
        }

        void Refresh()
        {
            if (model.IsReady && !filled)
            {
                filled = true;
                // AddItem drops an earlier item with the same title, and two accounts can share a name.
                foreach (var item in model.Accounts) account.Menu?.AddItem(new NSMenuItem(item.DisplayName));
                account.SelectItem(0);
                foreach (var item in model.Folders)
                {
                    var row = FolderRow(item, subscriptions);
                    rows.AddArrangedSubview(row);
                    row.WidthAnchor.ConstraintEqualTo(rows.WidthAnchor).Active = true;
                }
                sheet.MakeFirstResponder(name);
            }

            reading.Hidden = !model.IsReading;
            error.StringValue = model.ErrorMessage;
            error.Hidden = !model.HasError;
            foreach (var view in new NSView[] { accountLabel, account, nameLabel, name, foldersHeader, scroll, upload }) view.Hidden = !model.IsReady;
            selectedCount.StringValue = model.SelectedCountText;
            range.StringValue = model.RangeNotice;
            range.Hidden = !model.HasRangeNotice;
            otherItems.Hidden = !(model.IsReady && model.HasOtherItems);
            import.Hidden = model.HasError;
            import.Enabled = model.CanImport;
        }

        void OnModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args) => Refresh();
        model.PropertyChanged += OnModelChanged;

        cancel.Activated += (_, _) => Finish(null);
        import.Activated += (_, _) => Finish(model.CreateRequest());

        var title = WinoStyle.Label(Translator.MailFileImport_Title, WinoStyle.Heading);
        var filler = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        filler.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Vertical);
        var buttons = WinoLayout.HStack(WinoStyle.Space2, WinoLayout.Spacer(), cancel, import);
        var stack = WinoLayout.VStack(WinoStyle.Space3, title, reading, error, accountLabel, account, nameLabel, name, foldersHeader, scroll, range, upload, otherItems, filler, buttons);
        stack.SetCustomSpacing((nfloat)WinoStyle.Space1, accountLabel);
        stack.SetCustomSpacing((nfloat)WinoStyle.Space1, nameLabel);
        stack.SetCustomSpacing((nfloat)WinoStyle.Space1, foldersHeader);
        stack.EdgeInsets = new NSEdgeInsets(18, 20, 16, 20);
        foreach (var view in new NSView[] { reading, error, account, name, foldersHeader, scroll, range, upload, otherItems, buttons }) view.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor, 1, -40).Active = true;
        scroll.HeightAnchor.ConstraintGreaterThanOrEqualTo(120).Active = true;
        scroll.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Vertical);
        if (sheet.ContentView is { } content) WinoLayout.Fill(stack, content);

        window.BeginSheet(sheet, _ =>
        {
            model.PropertyChanged -= OnModelChanged;
            foreach (var unsubscribe in subscriptions) unsubscribe();
            completion.TrySetResult(null);
            cancellation.Dispose();
            sheet.Dispose();
        });

        Refresh();
        _ = model.LoadAsync(cancellation.Token);
        return completion.Task;
    }

    private static NSView FolderRow(MailFileImportFolderItem item, List<Action> subscriptions)
    {
        var checkbox = WinoCheckbox.Create(item.Name);
        checkbox.State = item.IsSelected ? NSCellStateValue.On : NSCellStateValue.Off;
        checkbox.LineBreakMode = NSLineBreakMode.TruncatingTail;
        checkbox.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        checkbox.Activated += (_, _) => item.IsSelected = checkbox.State == NSCellStateValue.On;

        void OnItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
            => checkbox.State = item.IsSelected ? NSCellStateValue.On : NSCellStateValue.Off;
        item.PropertyChanged += OnItemChanged;
        subscriptions.Add(() => item.PropertyChanged -= OnItemChanged);

        var count = WinoStyle.Label(item.MailCountText, WinoStyle.Caption, WinoStyle.SecondaryText);
        var row = WinoLayout.HStack(WinoStyle.Space2, checkbox, WinoLayout.Spacer(), count);
        row.Alignment = NSLayoutAttribute.CenterY;
        row.EdgeInsets = new NSEdgeInsets(0, item.Depth * FolderIndent, 0, 0);
        return row;
    }
}
