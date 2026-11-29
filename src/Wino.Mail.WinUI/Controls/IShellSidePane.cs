using System;
using System.Threading.Tasks;

namespace Wino.Mail.WinUI.Controls;

internal interface IShellSidePane
{
    event EventHandler? CloseRequested;

    Task OnPaneOpenedAsync();

    void OnPaneClosed();

    void FocusFirst();
}
