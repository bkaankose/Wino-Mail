using Android.Views;

namespace Wino.Mail.Android.Infrastructure;

/// <summary>
/// A page that takes a hardware keyboard shortcut (Ctrl with a key) that no focused view handled. The activity asks the
/// pages on screen in turn.
/// </summary>
public interface IKeyShortcutHandler
{
    bool OnKeyShortcut(Keycode keyCode, KeyEvent keyEvent);
}
