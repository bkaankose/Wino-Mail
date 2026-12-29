using AppKit;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.AppKit.SearchBar;
using Wino.Mail.Controls.Core.SearchBar;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Shell;

/// <summary>
/// The toolbar search field. On the mail page the empty field offers the recent searches, or the example questions
/// while Smart is selected; the other pages show their own suggestions (<see cref="IShellSearchSuggestionTarget"/>).
/// </summary>
internal sealed partial class ShellToolbar
{
    private const string RecentSearchesKey = "WinoMailSearchRecents";
    private const int MaximumRecentSearches = 10;
    private static readonly object ClearRecentsTag = new();

    private WinoSearchBarView? _searchBar;
    private ShellSearchSuggestionList? _searchList;
    private IShellSearchReachTarget? _reachTarget;

    private NSToolbarItem CreateSearchItem()
    {
        var bar = new WinoSearchBarView();
        bar.TextChanged += (_, _) => RunSearch(target =>
        {
            RefreshSearchList();
            (target as IShellSearchSuggestionTarget)?.SearchFieldEditing(bar);
            return target.SearchTextChangedAsync(bar.Text);
        });
        bar.Submitted += (_, _) => SubmitSearch();
        bar.Cleared += (_, _) => RunSearch(static target => target.SearchClearedAsync());
        bar.Focused += (_, _) => RefreshSearchList();
        // The toolbar moves the item after it has laid out the field.
        bar.Resized += (_, _) => NSApplication.SharedApplication.BeginInvokeOnMainThread(() => _searchList?.Reposition(bar));
        bar.EditingEnded += (_, _) =>
        {
            _searchList?.Close();
            RunSearch(target =>
            {
                (target as IShellSearchSuggestionTarget)?.SearchFieldEndedEditing(bar);
                return Task.CompletedTask;
            });
        };
        bar.ReachChosen += (_, reach) =>
        {
            _searchList?.Close();
            RunSearch(target => (target as IShellSearchReachTarget)?.SearchReachChosenAsync(reach) ?? Task.CompletedTask);
        };
        bar.FiltersClicked += (sender, _) => Safe(() =>
        {
            _searchList?.Close();
            _reachTarget?.ShowSearchFilters(sender as NSView ?? bar);
        });
        bar.Command = SearchCommand;
        _searchBar = bar;
        RefreshSearch();
        RegisterSearchDebugCommands(bar);
        return new NSToolbarItem(SearchId)
        {
            View = bar,
            Label = Translator.SearchBarPlaceholder,
            PaletteLabel = Translator.SearchBarPlaceholder,
            Bordered = false,
            VisibilityPriority = 1000
        };
    }

    public void FocusSearch() => _searchBar?.Focus();

    /// <summary>Clears the field without notifying and goes back to Local, for example after a page change.</summary>
    public void ResetSearch()
    {
        SetSearchText(string.Empty);
        RefreshSearch();
    }

    /// <summary>Sets the field text without notifying, for example the keywords applied from the search filters.</summary>
    public void SetSearchText(string text)
    {
        if (_searchBar is { } bar) bar.Text = text;
    }

    public void ShowSearchText(string text)
    {
        if (_searchBar is { IsEditing: false } bar) bar.Text = text;
    }

    /// <summary>Lets go of the page before it is released.</summary>
    public void DetachSearchTarget()
    {
        _searchList?.Close();
        if (_reachTarget is not null) _reachTarget.SearchReachStateChanged -= SearchReachStateChanged;
        _reachTarget = null;
    }

    private void SearchReachStateChanged(object? sender, EventArgs args) => RefreshSearch();

    private void RefreshSearch()
    {
        if (_searchBar is not { } bar) return;
        var target = _searchTarget();
        var reach = target as IShellSearchReachTarget;
        if (!ReferenceEquals(reach, _reachTarget))
        {
            DetachSearchTarget();
            _reachTarget = reach;
            if (reach is not null) reach.SearchReachStateChanged += SearchReachStateChanged;
        }
        bar.Enabled = target is not null;
        bar.Placeholder = target?.SearchPlaceholder ?? Translator.SearchBarPlaceholder;
        bar.SetMail(reach is not null, reach?.ShowsSearchReach == true, reach?.IsSmartSearchAvailable == true, reach?.ActiveSearchFilterCount ?? 0);
        bar.SetReach(reach?.SearchReach ?? SearchBarReach.DownloadedOnly, animate: false);
        bar.IsSearching = reach?.IsSmartSearching == true;
    }

    private void SubmitSearch()
    {
        if (_searchBar is not { } bar || string.IsNullOrWhiteSpace(bar.Text)) return;
        _searchList?.Close();
        var text = bar.Text.Trim();
        if (_reachTarget is not null && bar.Reach != SearchBarReach.Smart) RememberSearch(text);
        RunSearch(target => target.SearchSubmittedAsync(text));
    }

    private bool SearchCommand(string command)
    {
        if (_searchList is { IsVisible: true } list)
        {
            switch (command)
            {
                case "moveDown:": return list.Move(1);
                case "moveUp:": return list.Move(-1);
                case "insertNewline:": if (list.TryChoose()) return true; break;
                case "cancelOperation:": list.Close(); return true;
            }
        }
        try { return _searchBar is { } bar && _searchTarget() is IShellSearchSuggestionTarget suggestions && suggestions.SearchFieldCommand(bar, command); }
        catch (Exception exception) { _error(exception); return false; }
    }

    private void RefreshSearchList()
    {
        if (_searchBar is not { } bar) return;
        if (_reachTarget is null || bar.Reach == SearchBarReach.Smart || bar.Text.Length > 0 || !bar.IsEditing)
        {
            _searchList?.Close();
            return;
        }
        if (_searchList is null)
        {
            _searchList = new ShellSearchSuggestionList();
            _searchList.Chosen += (_, row) => Safe(() => ChooseSearchRow(row));
        }
        var rows = RecentSearches().Select(static text => new ShellSearchSuggestion(text, null, text,
            new WinoIconView(WinoIconGlyph.Find, 14, WinoStyle.SecondaryText) { Colorful = false })).ToList();
        if (rows.Count > 0) rows.Add(new ShellSearchSuggestion(Translator.SearchBar_ClearHistory, null, ClearRecentsTag));
        _searchList.Show(bar, rows);
    }

    private void ChooseSearchRow(ShellSearchSuggestion row)
    {
        if (ReferenceEquals(row.Tag, ClearRecentsTag))
        {
            NSUserDefaults.StandardUserDefaults.RemoveObject(RecentSearchesKey);
            return;
        }
        if (row.Tag is not string text || _searchBar is not { } bar) return;
        bar.Text = text;
        SubmitSearch();
    }

    /// <summary>
    /// "searchbar pill local|online|smart", "searchbar focus", "searchbar text TEXT", "searchbar submit" and "searchbar clear"
    /// press the parts of the field as a click does; "searchbar list N" chooses suggestion N and
    /// "searchbar key Enter|Escape|Down|Up" types a key into the field. Every form prints the field's state.
    /// </summary>
    [System.Diagnostics.Conditional("DEBUG")]
    private void RegisterSearchDebugCommands(WinoSearchBarView bar) => MacDebugBridge.Register("searchbar", args =>
    {
        void Click(string label) => Buttons(bar).First(button => button.ToolTip == label && !button.Hidden).PerformClick(bar);
        switch (args.FirstOrDefault())
        {
            case "pill":
                Click(args[1] switch { "smart" => Translator.SearchBar_SmartTooltip, "online" => Translator.SearchBar_OnlineTooltip, _ => Translator.SearchBar_LocalTooltip });
                break;
            case "focus": bar.Focus(); break;
            case "text": bar.Text = string.Join(' ', args[1..]); break;
            case "submit": Click(Translator.SearchBar_SearchButton); break;
            case "clear": Click(Translator.ToDoPage_Clear); break;
            case "filters": Click(Translator.SearchBar_Filters); break;
            case "key" when bar.Window is { FirstResponder: NSTextView editor } window:
                var (code, characters) = args[1] switch { "Escape" => (53, "\u001b"), "Down" => (125, "\uf701"), "Up" => (126, "\uf700"), _ => (36, "\r") };
                editor.KeyDown(NSEvent.KeyEvent(NSEventType.KeyDown, default, default, NSProcessInfo.ProcessInfo.SystemUptime, window.WindowNumber, null!, characters, characters, false, (ushort)code));
                break;
            case "list":
                for (int index = 0; index <= int.Parse(args[1]); index++) SearchCommand("moveDown:");
                SearchCommand("insertNewline:");
                break;
        }
        var frame = bar.ConvertRectToView(bar.Bounds, null);
        return Task.FromResult($"text='{bar.Text}' reach={bar.Reach} editing={bar.IsEditing} list={_searchList?.IsVisible == true} size={frame.Width:0}x{frame.Height:0} x={frame.X:0} responder={bar.Window?.FirstResponder?.GetType().Name}");
    });

    private static IEnumerable<NSButton> Buttons(NSView view)
        => view.Subviews.SelectMany(static child => child is NSButton button ? [button] : Buttons(child));

    private static string[] RecentSearches() => NSUserDefaults.StandardUserDefaults.StringArrayForKey(RecentSearchesKey) ?? [];

    private static void RememberSearch(string text)
    {
        var recents = RecentSearches().Where(entry => !string.Equals(entry, text, StringComparison.CurrentCultureIgnoreCase)).Prepend(text).Take(MaximumRecentSearches);
        NSUserDefaults.StandardUserDefaults.SetValueForKey(NSArray.FromStrings(recents.ToArray()), new NSString(RecentSearchesKey));
    }

    private async void RunSearch(Func<IShellSearchTarget, Task> run)
    {
        try { if (_searchTarget() is { } target) await run(target); }
        catch (Exception exception) { _error(exception); }
    }
}
