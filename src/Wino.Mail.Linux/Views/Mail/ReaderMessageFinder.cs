using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// Finds text in the reader's web view through WebKit's find controller. WebKit answers asynchronously and never reports
/// which match is current, while <see cref="IMailMessageFinder.Find"/> answers at once: a new query returns no matches
/// while <see cref="IsCounting"/>, and <see cref="ResultChanged"/> carries the count when WebKit has it. The current index
/// is kept here: the first match after a new search, then one step per Next or Previous with wrap-around.
/// </summary>
internal sealed class ReaderMessageFinder : IMailMessageFinder, IDisposable
{
    private const uint MaxMatches = 1000;
    private const uint Options = (uint)(WebKit.FindOptions.CaseInsensitive | WebKit.FindOptions.WrapAround);

    private readonly WebKit.FindController _controller;
    private readonly Queue<string> _counting = new();
    private readonly List<IDisposable> _subscriptions = [];
    private string _query = string.Empty;
    private int _count;
    private int _index = -1;

    public ReaderMessageFinder(WebKit.WebView view)
    {
        _controller = view.GetFindController() ?? throw new InvalidOperationException("The reader's web view has no find controller.");
        _subscriptions.Add(GtkSignals.Connect<WebKit.FindController, WebKit.FindController.CountedMatchesSignalArgs>(
            h => _controller.OnCountedMatches += h, h => _controller.OnCountedMatches -= h, (_, args) => OnCounted(args.MatchCount)));
    }

    /// <summary>The query and its result once WebKit counted the matches of the current query.</summary>
    public event Action<string, MailFindResult>? ResultChanged;

    /// <summary>True while WebKit has not answered how often the current query matches.</summary>
    public bool IsCounting => _query.Length > 0 && _counting.Contains(_query);

    public MailFindResult Find(string query, MailFindDirection direction)
    {
        if (string.IsNullOrEmpty(query))
        {
            ClearFind(false);
            return new MailFindResult(-1, 0);
        }

        if (direction == MailFindDirection.Start || !string.Equals(query, _query, StringComparison.Ordinal))
        {
            _query = query;
            _count = 0;
            _index = -1;
            // Each count request is answered once, in order; a web process that ended drops its answers.
            if (_counting.Count >= 16) _counting.Clear();
            _counting.Enqueue(query);
            _controller.Search(query, Options, MaxMatches);
            _controller.CountMatches(query, Options, MaxMatches);
            return new MailFindResult(-1, 0);
        }

        if (_count == 0) return new MailFindResult(-1, 0);

        if (direction == MailFindDirection.Next)
        {
            _index = (_index + 1) % _count;
            _controller.SearchNext();
        }
        else
        {
            _index = (_index - 1 + _count) % _count;
            _controller.SearchPrevious();
        }
        return new MailFindResult(_index, _count);
    }

    // WebKit keeps the last match selected after search_finish, which is what keepSelection asks for; a new query
    // replaces the selection with its own first match.
    public void ClearFind(bool keepSelection)
    {
        _query = string.Empty;
        _count = 0;
        _index = -1;
        _controller.SearchFinish();
    }

    private void OnCounted(uint matches)
    {
        if (_counting.Count == 0) return;
        var query = _counting.Dequeue();
        if (!string.Equals(query, _query, StringComparison.Ordinal) || _counting.Contains(query)) return;
        // WebKit reports G_MAXUINT when there are more than MaxMatches.
        _count = (int)Math.Min(matches, MaxMatches);
        _index = _count > 0 ? 0 : -1;
        ResultChanged?.Invoke(query, new MailFindResult(_index, _count));
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        ResultChanged = null;
        _counting.Clear();
    }
}
