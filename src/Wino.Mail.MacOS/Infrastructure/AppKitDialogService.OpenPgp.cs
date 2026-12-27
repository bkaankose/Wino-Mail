using Wino.Mail.MacOS.Views.Dialogs;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>The address choice for a new OpenPGP key.</summary>
public sealed partial class AppKitDialogService
{
    public Task<string?> ShowCreateOpenPgpKeyDialogAsync(IReadOnlyList<string> addresses)
        => PresentOnTopAsync(window => new CreateOpenPgpKeySheet(addresses).PresentAsync(window));
}
