using Wino.Core.Domain;
using Wino.Core.Domain.Helpers;
using Wino.Core.Domain.Models.Reader;
using Wino.Mail.Linux.Rendering;
using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;
using Wino.Tuval;
using Wino.Tuval.Primitives;
using Wino.Tuval.Selection;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// The reader's menus (Windows and macOS reader context menu): the engine reports the targets under the pointer and this
/// part builds the menu from them. A click on an underlined date opens the date menu.
/// </summary>
internal sealed partial class MailReaderView
{
    private readonly Gtk.GestureClick _dateClick = Gtk.GestureClick.New();

    private void InitializeContextMenu()
    {
        EventHandler<ContextMenuRequest> requested = (_, request) => ShowContextMenu(request);
        _mailView.ContextMenuRequested += requested;
        Bindings.Own(new ActionDisposable(() => _mailView.ContextMenuRequested -= requested));

        // Not claimed: the engine needs the same press and release for selection and reply rows.
        _dateClick.SetButton((uint)Gdk.Constants.BUTTON_PRIMARY);
        _dateClick.SetPropagationPhase(Gtk.PropagationPhase.Bubble);
        Bindings.Own(GtkSignals.Connect<Gtk.GestureClick, Gtk.GestureClick.ReleasedSignalArgs>(h => _dateClick.OnReleased += h, h => _dateClick.OnReleased -= h,
            (_, args) =>
            {
                if (args.NPress == 1) ShowDateMenuAt(args.X, args.Y);
            }));
        var focusWidget = _mailView.FocusWidget;
        focusWidget.AddController(_dateClick);
        Bindings.Own(new ActionDisposable(() => focusWidget.RemoveController(_dateClick)));
    }

    private void ShowDateMenuAt(double x, double y)
    {
        if (IsReleased || _reader is not { } reader || _mailView.Reader is not { } session) return;
        if (session.HitTest(new PxPoint((float)x, (float)y)).Link is not null) return;
        if (reader.GetDateAt(x, y) is not { } date) return;
        var entries = new List<EngineMenuEntry?>();
        AddDateEntries(entries, date);
        EngineContextMenu.Show(_mailView.FocusWidget, new PxPoint((float)x, (float)y), entries);
    }

    private void ShowContextMenu(ContextMenuRequest request)
    {
        if (IsReleased) return;
        var entries = new List<EngineMenuEntry?>();
        var targets = request.Targets;
        foreach (var target in targets)
        {
            if (target.Kind == ContextTargetKind.Date && _reader?.GetDate(target.Index) is { } date)
            {
                AddDateEntries(entries, date);
                break;
            }
        }

        if (request.HasSelection)
            entries.Add(new EngineMenuEntry(Translator.Buttons_Copy, () => _mailView.CopySelection()));

        if (!string.IsNullOrEmpty(request.LinkUrl))
        {
            var url = request.LinkUrl;
            entries.Add(new EngineMenuEntry(LinkCopyText.IsMailAddress(url) ? Translator.MacOS_Reader_CopyAddress : Translator.Reader_ContextMenu_CopyLink, () => Observe(ViewModel.CopyLinkCommand.ExecuteAsync(url))));
        }

        if (request.OnImage && _mailView.Reader is { } session && session.TryGetImageAt(request.ViewPoint, out var image) && !image.Bytes.IsEmpty)
            entries.Add(new EngineMenuEntry(Translator.Reader_ContextMenu_CopyImage, () => CopyImage(image.Bytes)));

        AddTableEntries(entries, targets);

        entries.Add(null);
        entries.Add(new EngineMenuEntry(Translator.Reader_ContextMenu_SelectAll, () => _mailView.SelectAll()));

        EngineContextMenu.Show(_mailView.FocusWidget, request.ViewPoint, entries);
    }

    private void AddDateEntries(List<EngineMenuEntry?> entries, MailDetectedDate date)
    {
        var text = MailRenderingPageViewModel.FormatDetectedDate(date);
        entries.Add(new EngineMenuEntry(text, static () => { }, IsEnabled: false));
        entries.Add(new EngineMenuEntry(Translator.Reader_Date_AddToCalendar, () => Observe(ViewModel.AddDateToCalendarCommand.ExecuteAsync(date))));
        entries.Add(new EngineMenuEntry(Translator.Reader_Date_CreateTask, () => Observe(ViewModel.CreateTaskForDateCommand.ExecuteAsync(date))));
        entries.Add(null);
        entries.Add(new EngineMenuEntry(Translator.Reader_Date_Copy, () => Observe(ViewModel.CopyClipboardCommand.ExecuteAsync(text))));
        entries.Add(null);
    }

    private void AddTableEntries(List<EngineMenuEntry?> entries, IReadOnlyList<ContextTarget> targets)
    {
        foreach (var target in targets)
        {
            if (target.Kind != ContextTargetKind.Table) continue;
            entries.Add(new EngineMenuEntry(Translator.Reader_ContextMenu_CopyTable, () => CopyTable(target, TableTextFormat.TabSeparated)));
            entries.Add(new EngineMenuEntry(Translator.Reader_ContextMenu_CopyTableAsCsv, () => CopyTable(target, TableTextFormat.Csv)));
            return;
        }
    }

    // Copy table carries the cells as tab-separated text, Copy as CSV the CSV text.
    private void CopyTable(ContextTarget target, TableTextFormat format)
    {
        try
        {
            if (_mailView.Reader?.GetTableContent(target, format) is not { } content || string.IsNullOrEmpty(content.PlainText)) return;
            EngineClipboard.SetText(_mailView.FocusWidget, content.PlainText);
        }
        catch (Exception exception) { ReportError(exception); }
    }

    private void CopyImage(ReadOnlyMemory<byte> bytes)
    {
        try { EngineClipboard.SetImage(_mailView.FocusWidget, bytes); }
        catch (Exception exception) { ReportError(exception); }
    }

#if DEBUG
    /// <summary>The menu the engine raises for the middle of the view, without a pointer.</summary>
    internal Wino.Tuval.MailViewController DebugController => _mailView.Controller;

    internal void DebugShowContextMenu()
    {
        var focusWidget = _mailView.FocusWidget;
        var point = new PxPoint(focusWidget.GetWidth() / 2f, focusWidget.GetHeight() / 2f);
        var targets = _mailView.Reader is { } session ? session.GetContextTargets(point) : [];
        ShowContextMenu(new ContextMenuRequest(point, null, false, _mailView.Reader?.GetSelectedText().Length > 0, false, null, []) { Targets = targets });
    }
#endif
}
