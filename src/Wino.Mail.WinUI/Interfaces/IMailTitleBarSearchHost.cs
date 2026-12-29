using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wino.Mail.Controls.Core.SearchBar;

namespace Wino.Mail.WinUI.Interfaces;

public interface IMailTitleBarSearchHost : ITitleBarSearchHost
{
    Task OnMailSearchSubmittedAsync(SearchBarSubmittedEventArgs args);

    /// <summary>The pill of the search on screen.</summary>
    SearchBarReach SearchReach { get; }

    /// <summary>Another surface (Wino Assistant) replaced the search, so the box shows its text and its pill.</summary>
    event EventHandler? SearchReplaced;

    /// <summary>The page changed the query itself (an Advanced Search chip was removed), so the box shows the new text.</summary>
    event EventHandler? SearchTextReplaced;
}
