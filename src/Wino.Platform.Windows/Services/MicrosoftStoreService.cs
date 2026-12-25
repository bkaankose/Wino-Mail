using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Services.Store;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Platform.Windows;
using Wino.Platform.Windows.Interfaces;
using Wino.Platform.Windows.Models;
using WinRT.Interop;
using WinoAddOnProductType = Wino.Core.Domain.Enums.WinoAddOnProductType;
using WinoStorePurchaseResult = Wino.Core.Domain.Enums.StorePurchaseResult;

namespace Wino.Platform.Windows.Services;

/// <summary>
/// One <see cref="StoreContext"/>, one main-window HWND initialization path, for licenses,
/// purchases, the review prompt and package updates.
/// </summary>
public sealed class MicrosoftStoreService : IMicrosoftStoreService
{
    private const string RatedStorageKey = "RatedStorageKey";
    private const string LatestAskedKey = "LatestAskedKey";
    private const string StoreReviewUri = "ms-windows-store://review/?ProductId=9NCRCVJC50WL";

    // Partner Center product IDs (the licenses' InAppOfferToken). They are permanent and cannot be renamed.
    private static readonly Dictionary<WinoAddOnProductType, string> ProductIds = new()
    {
        { WinoAddOnProductType.UNLIMITED_ACCOUNTS, "UnlimitedAccounts" },
        { WinoAddOnProductType.PLUS, "Wino Mail Plus" },
        { WinoAddOnProductType.PRO, "Wino Mail Pro" },
        { WinoAddOnProductType.PLUS_UPGRADE, "Wino Mail Pro Upgrade" }
    };

    private static readonly Dictionary<WinoAddOnProductType, string> SkuIds = new()
    {
        { WinoAddOnProductType.UNLIMITED_ACCOUNTS, "9P02MXZ42GSM" },
        { WinoAddOnProductType.PLUS, "9NZDKSP32NWJ" },
        { WinoAddOnProductType.PRO, "9PG3176J9XTQ" },
        { WinoAddOnProductType.PLUS_UPGRADE, "9PCP838CD6XJ" }
    };

    private readonly IConfigurationService _configurationService;
    private readonly IWinoLogger _logger;
    private readonly INativeAppService _nativeAppService;
    private readonly IWindowsMainWindowHost _mainWindowHost;

    // Resolved lazily: the dialog service reaches this service again through the Wino account
    // profile, intelligence and billing chain, so a direct constructor dependency would be a cycle.
    private readonly Lazy<IMailDialogService> _dialogService;

    private readonly SemaphoreSlim _operationSemaphore = new(1, 1);
    private StoreContext _storeContext;
    private int _isInstalling;

    public bool HasAvailableUpdate { get; private set; }

    public MicrosoftStoreService(IConfigurationService configurationService,
                                 IWinoLogger logger,
                                 INativeAppService nativeAppService,
                                 IWindowsMainWindowHost mainWindowHost,
                                 Lazy<IMailDialogService> dialogService)
    {
        _configurationService = configurationService;
        _logger = logger;
        _nativeAppService = nativeAppService;
        _mainWindowHost = mainWindowHost;
        _dialogService = dialogService;
    }

    #region Licenses and purchases

    public async Task<bool> HasProductAsync(WinoAddOnProductType productType)
    {
        if (!ProductIds.TryGetValue(productType, out var productKey))
            return false;

        var appLicense = await GetContext().GetAppLicenseAsync();

        if (appLicense == null)
            return false;

        // Access the valid licenses for durable add-ons for this app.
        foreach (KeyValuePair<string, StoreLicense> item in appLicense.AddOnLicenses)
        {
            StoreLicense addOnLicense = item.Value;

            if (addOnLicense.InAppOfferToken == productKey)
            {
                return addOnLicense.IsActive;
            }
        }

        return false;
    }

    public async Task<IReadOnlyList<WinoOwnedStoreProduct>> GetOwnedProductsAsync()
    {
        var owned = new List<WinoOwnedStoreProduct>();
        try
        {
            var appLicense = await GetContext().GetAppLicenseAsync();
            if (appLicense == null)
                return owned;

            Dictionary<string, DateTimeOffset>? acquiredDates = null;
            foreach (var license in appLicense.AddOnLicenses.Values)
            {
                if (!license.IsActive || FindProductType(license.InAppOfferToken) is not { } productType)
                    continue;

                acquiredDates ??= await GetAcquiredDatesAsync();
                var storeId = SkuIds[productType];
                owned.Add(new WinoOwnedStoreProduct(productType, acquiredDates.TryGetValue(storeId, out var acquired) ? acquired : null));
            }
        }
        catch (Exception ex) when (IsExpectedStoreUnavailableError(ex))
        {
            Serilog.Log.Warning("Store licenses are unavailable (HRESULT 0x{HResult:X8}).", ex.HResult);
        }
        catch (Exception ex)
        {
            _logger.CaptureException(ex, nameof(GetOwnedProductsAsync));
        }

        return owned;
    }

    /// <summary>
    /// The acquisition date of each durable add-on in the user's Store collection, keyed by Store ID. Licenses carry no
    /// purchase date, so the collection is read once for the add-ons a license reports.
    /// </summary>
    private async Task<Dictionary<string, DateTimeOffset>> GetAcquiredDatesAsync()
    {
        var dates = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var result = await GetContext().GetUserCollectionAsync(new[] { "Durable" });
            if (result.ExtendedError != null)
                Serilog.Log.Warning("Store collection could not be read (HRESULT 0x{HResult:X8}).", result.ExtendedError.HResult);

            foreach (var product in result.Products.Values)
            {
                foreach (var sku in product.Skus)
                {
                    if (!sku.IsInUserCollection || sku.CollectionData == null)
                        continue;

                    var acquired = sku.CollectionData.AcquiredDate;
                    if (!dates.TryGetValue(product.StoreId, out var known) || acquired < known)
                        dates[product.StoreId] = acquired;
                }
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Store collection could not be read.");
        }

        return dates;
    }

    private static WinoAddOnProductType? FindProductType(string inAppOfferToken)
    {
        foreach (var pair in ProductIds)
        {
            if (pair.Value == inAppOfferToken)
                return pair.Key;
        }

        return null;
    }

    public async Task<string?> GetDisplayPriceAsync(WinoAddOnProductType productType)
    {
        if (!SkuIds.TryGetValue(productType, out var storeId))
            return null;

        try
        {
            var result = await GetContext().GetStoreProductsAsync(new[] { "Durable" }, new[] { storeId });
            if (result.ExtendedError != null)
            {
                Serilog.Log.Warning("Store price of {Product} could not be read (HRESULT 0x{HResult:X8}).", productType, result.ExtendedError.HResult);
                return null;
            }

            foreach (var product in result.Products.Values)
            {
                if (string.Equals(product.StoreId, storeId, StringComparison.OrdinalIgnoreCase))
                    return string.IsNullOrWhiteSpace(product.Price?.FormattedPrice) ? null : product.Price.FormattedPrice;
            }
        }
        catch (Exception ex) when (IsExpectedStoreUnavailableError(ex))
        {
            Serilog.Log.Warning("Store prices are unavailable (HRESULT 0x{HResult:X8}).", ex.HResult);
        }
        catch (Exception ex)
        {
            _logger.CaptureException(ex, nameof(GetDisplayPriceAsync));
        }

        return null;
    }

    public async Task<WinoStorePurchaseResult> PurchaseAsync(WinoAddOnProductType productType)
    {
        if (!SkuIds.TryGetValue(productType, out var storeId))
            return WinoStorePurchaseResult.NotPurchased;

        if (await HasProductAsync(productType))
            return WinoStorePurchaseResult.AlreadyPurchased;

        if (!_mainWindowHost.IsMainWindowAvailable)
            return WinoStorePurchaseResult.NotPurchased;

        var result = await RunOnMainWindowAsync(async context => await context.RequestPurchaseAsync(storeId));

        return result.Status switch
        {
            StorePurchaseStatus.Succeeded => WinoStorePurchaseResult.Succeeded,
            StorePurchaseStatus.AlreadyPurchased => WinoStorePurchaseResult.AlreadyPurchased,
            _ => WinoStorePurchaseResult.NotPurchased
        };
    }

    public async Task<string> GetCustomerCollectionsIdAsync(string serviceTicket, string publisherUserId)
    {
        // No Store UI is shown, so the context needs no window.
        var storeIdKey = await GetContext().GetCustomerCollectionsIdAsync(serviceTicket, publisherUserId);
        return string.IsNullOrWhiteSpace(storeIdKey) ? null : storeIdKey;
    }

    #endregion

    #region Rating

    private bool IsAskingThresholdExceeded()
    {
        var latestAskedDate = _configurationService.Get(LatestAskedKey, DateTime.MinValue);

        // Never asked before.
        // Set the threshold and wait for the next trigger.

        if (latestAskedDate == DateTime.MinValue)
        {
            _configurationService.Set(LatestAskedKey, DateTime.UtcNow);
        }
        else if (DateTime.UtcNow >= latestAskedDate.AddMinutes(30))
        {
            return true;
        }

        return false;
    }

    public async Task PromptRatingDialogAsync()
    {
        // Annoying.
        if (Debugger.IsAttached) return;

        // Swallow all exceptions. App should not crash in any errors.

        try
        {
            bool isRated = _configurationService.GetRoaming(RatedStorageKey, false);

            if (isRated) return;

            if (!IsAskingThresholdExceeded()) return;

            var isRateWinoApproved = await _dialogService.Value.ShowWinoCustomMessageDialogAsync(Translator.StoreRatingDialog_Title,
                Translator.StoreRatingDialog_MessageFirstLine,
                Translator.Buttons_RateWino,
                Wino.Core.Domain.Enums.WinoCustomMessageDialogIcon.Question,
                Translator.Buttons_No,
                RatedStorageKey);

            if (isRateWinoApproved)
            {
                // The Store's in-app review fails natively (access violation in Windows.ApplicationModel.Store.dll)
                // for a package the Store did not install, which no catch can handle, so those packages open the Store page.
                if (_nativeAppService.Distribution is WindowsAppDistribution.Sideload or WindowsAppDistribution.Beta)
                {
                    await _nativeAppService.LaunchUriAsync(new Uri(StoreReviewUri));
                    return;
                }

                // In case of failure of this call, we will navigate users to Store page directly.

                try
                {
                    await ShowPortableRatingDialogAsync();
                }
                catch (Exception)
                {
                    await _nativeAppService.LaunchUriAsync(new Uri(StoreReviewUri));
                }
            }
        }
        catch (Exception) { }
        finally
        {
            _configurationService.Set(LatestAskedKey, DateTime.UtcNow);
        }
    }

    private async Task ShowPortableRatingDialogAsync()
    {
        var dialogService = _dialogService.Value;
        StoreRateAndReviewResult result = await RunOnMainWindowAsync(async context => await context.RequestRateAndReviewAppAsync());

        // Check status
        switch (result.Status)
        {
            case StoreRateAndReviewStatus.Succeeded:
                if (result.WasUpdated)
                    dialogService.InfoBarMessage(Translator.Info_ReviewSuccessTitle, Translator.Info_ReviewUpdatedMessage, Wino.Core.Domain.Enums.InfoBarMessageType.Success);
                else
                    dialogService.InfoBarMessage(Translator.Info_ReviewSuccessTitle, Translator.Info_ReviewNewMessage, Wino.Core.Domain.Enums.InfoBarMessageType.Success);

                _configurationService.Set(RatedStorageKey, true);
                break;
            case StoreRateAndReviewStatus.CanceledByUser:
                break;

            case StoreRateAndReviewStatus.NetworkError:
                dialogService.InfoBarMessage(Translator.Info_ReviewNetworkErrorTitle, Translator.Info_ReviewNetworkErrorMessage, Wino.Core.Domain.Enums.InfoBarMessageType.Warning);
                break;
            default:
                dialogService.InfoBarMessage(Translator.Info_ReviewUnknownErrorTitle, string.Format(Translator.Info_ReviewUnknownErrorMessage, result.ExtendedError.Message), Wino.Core.Domain.Enums.InfoBarMessageType.Warning);
                break;
        }
    }

    public async Task LaunchStorePageForReviewAsync()
    {
        try
        {
            // Routed through the one launcher so the default-browser workaround applies everywhere.
            await _nativeAppService.LaunchUriAsync(new Uri(StoreReviewUri));
        }
        catch (Exception) { }
    }

    #endregion

    #region Updates

    public async Task<bool> RefreshAvailabilityAsync()
    {
        await _operationSemaphore.WaitAsync().ConfigureAwait(false);

        try
        {
            switch (_nativeAppService.Distribution)
            {
                case WindowsAppDistribution.Sideload:
                    HasAvailableUpdate = await AppInstallerUpdater.IsUpdateAvailableAsync();
                    return HasAvailableUpdate;
                case WindowsAppDistribution.Beta:
                case WindowsAppDistribution.Debug:
                    return false;
            }

            var updates = await RunOnMainWindowAsync(async context =>
                await context.GetAppAndOptionalStorePackageUpdatesAsync());
            HasAvailableUpdate = updates?.Count > 0;

            return HasAvailableUpdate;
        }
        catch (Exception ex) when (IsExpectedStoreUnavailableError(ex))
        {
            // The Store is unreachable, its service is disabled, or the package is not Store-installed.
            // These are environment states, not defects; keep them out of crash reporting.
            Serilog.Log.Warning("Store update check is unavailable (HRESULT 0x{HResult:X8}).", ex.HResult);
            return false;
        }
        catch (Exception ex)
        {
            _logger.CaptureException(ex, nameof(RefreshAvailabilityAsync));
            // An unsuccessful check does not invalidate the last successful snapshot.
            return false;
        }
        finally
        {
            _operationSemaphore.Release();
        }
    }

    // 0x803FB112: Store is not available on this machine/network. 0x80070422: the Store service is disabled.
    // 0x80070002: the Store components or package registration are missing.
    private static bool IsExpectedStoreUnavailableError(Exception exception)
        => unchecked((uint)exception.HResult) is 0x803FB112u or 0x80070422u or 0x80070002u;

    public async Task<bool> StartUpdateAsync(IProgress<double>? progress = null)
    {
        // A legacy toast and the shell prompt can both request installation.
        if (Interlocked.CompareExchange(ref _isInstalling, 1, 0) != 0)
            return false;

        await _operationSemaphore.WaitAsync().ConfigureAwait(false);

        // Installing closes every process of the package. Without a restart registration a desktop
        // app stays closed, which users read as the update button doing nothing.
        var isRestartRegistered = AppRestartRegistration.RegisterForUpdate();
        var isCompleted = false;

        try
        {
            isCompleted = _nativeAppService.Distribution switch
            {
                WindowsAppDistribution.Store => await InstallStoreUpdateAsync(progress),
                WindowsAppDistribution.Sideload => await AppInstallerUpdater.InstallAsync(progress, _logger),
                _ => false
            };

            if (isCompleted)
                HasAvailableUpdate = false;

            return isCompleted;
        }
        catch (Exception ex)
        {
            _logger.CaptureException(ex, nameof(StartUpdateAsync));
            return false;
        }
        finally
        {
            // A failed install leaves the app running; keep it from relaunching on an unrelated restart.
            if (isRestartRegistered && !isCompleted)
                AppRestartRegistration.Unregister();

            _operationSemaphore.Release();
            Volatile.Write(ref _isInstalling, 0);
        }
    }

    private Task<bool> InstallStoreUpdateAsync(IProgress<double>? progress)
        => RunOnMainWindowAsync(async context =>
        {
            var updates = await context.GetAppAndOptionalStorePackageUpdatesAsync();

            if (updates == null || updates.Count == 0)
            {
                HasAvailableUpdate = false;
                return false;
            }

            HasAvailableUpdate = true;

            // Silent install needs Store auto-updates on and an unmetered network; otherwise the Store asks for consent.
            var operation = context.CanSilentlyDownloadStorePackageUpdates
                ? context.TrySilentDownloadAndInstallStorePackageUpdatesAsync(updates)
                : context.RequestDownloadAndInstallStorePackageUpdatesAsync(updates);

            // PackageDownloadProgress reaches 0.8 when the download ends and 1.0 after installation.
            var storeProgress = progress == null
                ? null
                : new Progress<StorePackageUpdateStatus>(status => progress.Report(Math.Min(status.PackageDownloadProgress / 0.8, 1) * 100));

            var result = storeProgress == null ? await operation : await operation.AsTask(storeProgress);
            var isCompleted = result?.OverallState == StorePackageUpdateState.Completed;

            if (!isCompleted && result != null)
            {
                _logger.TrackEvent("Store update installation did not complete", new Dictionary<string, string>
                {
                    { nameof(result.OverallState), result.OverallState.ToString() },
                    { nameof(context.CanSilentlyDownloadStorePackageUpdates), context.CanSilentlyDownloadStorePackageUpdates.ToString() }
                });
            }

            return isCompleted;
        });

    #endregion

    private StoreContext GetContext() => _storeContext ??= StoreContext.GetDefault();

    /// <summary>
    /// Runs a Store operation on the main window's thread with the context bound to its HWND,
    /// which the Store UI (purchase, review, update) requires.
    /// </summary>
    private Task<T> RunOnMainWindowAsync<T>(Func<StoreContext, Task<T>> operation)
        => _mainWindowHost.RunWithMainWindowHandleAsync(async windowHandle =>
        {
            var context = GetContext();
            InitializeWithWindow.Initialize(context, windowHandle);
            return await operation(context);
        });
}
