#if DEBUG
using System.Globalization;
using Wino.Editor;
using Wino.Tuval.Platform;
using Wino.Tuval.Primitives;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-reader-hover</c> <c>s</c> url (empty clears; <c>safe:</c> prefix = a Safe Links target),
/// <c>debug-reader-privacy</c> (opens the popover), <c>debug-reader-load-once</c>, <c>debug-reader-context-menu</c>
/// (the engine menu for the middle of the body), <c>debug-reader-pointer</c> <c>s</c> <c>x y move|press|click</c> in the
/// body, <c>debug-reader-key</c> <c>s</c> an engine key name such as Tab, Enter or Space (the body needs the focus).
/// </summary>
internal static partial class ReaderDebugActions
{
    static partial void RegisterPrivacy(Adw.Application application, Func<IServiceProvider?> services)
    {
        Add(application, "debug-reader-hover", "s", value =>
        {
            var bar = Current().DebugLinkTarget ?? throw new InvalidOperationException("The reader has no link bar.");
            if (value.Length == 0) bar.Clear();
            else if (value.StartsWith("safe:", StringComparison.Ordinal))
                bar.Show(new RendererLinkHoverEventArgs("https://nam01.safelinks.protection.outlook.com/?url=x", value["safe:".Length..]));
            else bar.Show(new RendererLinkHoverEventArgs(value, null));
        });
        Add(application, "debug-reader-privacy", null, _ => Current().DebugShowPrivacy());
        Add(application, "debug-reader-load-once", null, _ => Current().DebugLoadOnce());
        Add(application, "debug-reader-context-menu", null, _ => Current().DebugShowContextMenu());
        Add(application, "debug-reader-pointer", "s", value =>
        {
            var parts = value.Split(' ');
            var point = new PxPoint(float.Parse(parts[0], CultureInfo.InvariantCulture), float.Parse(parts[1], CultureInfo.InvariantCulture));
            var controller = Current().DebugController;
            controller.PointerMoved(point, KeyModifiers.None);
            if (parts[2] is "press" or "click") controller.PointerPressed(point, PointerButtons.Left, KeyModifiers.None, PointerKind.Mouse, 1);
            if (parts[2] is "click") controller.PointerReleased(point, PointerButtons.Left, KeyModifiers.None);
        });
        Add(application, "debug-reader-key", "s", value =>
        {
            Current().DebugMailView.FocusWidget.GrabFocus();
            Current().DebugController.KeyDown(Enum.Parse<Key>(value), KeyModifiers.None);
        });
    }
}
#endif
