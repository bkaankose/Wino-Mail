
using Microsoft.UI.Xaml;
using Wino.Mail.WinUI.Views.Abstract;

namespace Wino.Mail.WinUI.Views.Settings;

public sealed partial class ReadComposePanePage : ReadComposePanePageAbstract
{
    public ReadComposePanePage()
    {
        InitializeComponent();
    }

    public Visibility GetReplyStyleVisibility(bool isFoldingOn, bool isConversationFoldingOn)
        => isFoldingOn && isConversationFoldingOn ? Visibility.Visible : Visibility.Collapsed;
}
