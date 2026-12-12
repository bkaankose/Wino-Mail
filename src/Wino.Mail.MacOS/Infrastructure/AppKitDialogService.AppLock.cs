using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.MacOS.Views.AppLock;

namespace Wino.Mail.MacOS.Infrastructure;

public sealed partial class AppKitDialogService
{
    /// <summary>The PIN prompt the app lock platform shows before a sensitive step.</summary>
    public Task<bool> ShowAppLockVerificationAsync()
        => services?.GetService<IAppLockService>() is { } appLock
            ? PresentAsync(window => AppLockVerificationSheet.PresentAsync(window, appLock))
            : Task.FromResult(false);
}
