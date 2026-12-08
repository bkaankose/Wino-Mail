using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wino.Mail.Controls.Core.SearchBar;

namespace Wino.Mail.WinUI.Interfaces;

public interface IMailTitleBarSearchHost : ITitleBarSearchHost
{
    Task OnMailSearchSubmittedAsync(SearchBarSubmittedEventArgs args);

    /// <summary>The page changed the query itself (an Advanced Search chip was removed), so the box shows the new text.</summary>
    event EventHandler? SearchTextReplaced;
}
