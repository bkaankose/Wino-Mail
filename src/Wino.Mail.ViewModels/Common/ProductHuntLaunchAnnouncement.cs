using System;
using System.Threading.Tasks;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;

namespace Wino.Mail.ViewModels.Common;

/// <summary>The dialog about the Product Hunt launch, shown once and only on the launch day.</summary>
public sealed class ProductHuntLaunchAnnouncement(
    IConfigurationService configuration,
    IMailDialogService dialogs,
    IExternalLauncher launcher,
    TimeProvider time = null)
{
    // A Product Hunt launch day runs for 24 hours from 00:01 Pacific time, which is 09:01 in Warsaw.
    private static readonly DateTimeOffset LaunchStart = new(2027, 1, 19, 8, 1, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset LaunchEnd = LaunchStart.AddDays(1);

    // Kept out of IPreferencesService, so settings export does not carry it to another machine.
    private const string ShownKey = "ProductHuntLaunch_Shown";

    private bool _isShowing;

    /// <summary>Call on the UI thread.</summary>
    public async Task ShowIfDueAsync()
    {
        var now = (time ?? TimeProvider.System).GetUtcNow();
        if (_isShowing || now < LaunchStart || now >= LaunchEnd || configuration.Get(ShownKey, false))
            return;

        _isShowing = true;
        try
        {
            var answer = await dialogs.ShowProductHuntLaunchAsync();
            if (answer is null)
                return;

            configuration.Set(ShownKey, true);

            if (answer == true)
                await launcher.LaunchUriAsync(new Uri(AppUrls.ProductHunt));
        }
        finally
        {
            _isShowing = false;
        }
    }
}
