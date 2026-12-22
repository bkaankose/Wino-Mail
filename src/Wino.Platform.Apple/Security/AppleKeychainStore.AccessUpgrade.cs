using System.Runtime.InteropServices;
using Foundation;
using ObjCRuntime;
using Security;
using Serilog;

namespace Wino.Platform.Apple.Security;

public sealed partial class AppleKeychainStore
{
    private const string SecurityLibrary = "/System/Library/Frameworks/Security.framework/Security";
    private static readonly TimeSpan UpgradeRetryInterval = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Earlier releases wrote items without an accessibility class, so the Keychain gave them WhenUnlocked and they could
    /// not be read while the screen was locked. This moves them to the class <see cref="Write"/> uses. It retries while the
    /// device is locked and never throws.
    /// </summary>
    public Task UpgradeAccessAsync(CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        try
        {
            var waiting = false;
            while (true)
            {
                var (upgraded, failure) = UpgradeAccess();
                if (upgraded > 0) Log.Information("Made {Count} Keychain items readable while the screen is locked.", upgraded);
                if (failure is null) return;
                if (failure is not (SecStatusCode.InteractionNotAllowed or SecStatusCode.NotAvailable))
                {
                    Log.Warning("The Keychain access class could not be updated (OSStatus {Status}).", (int)failure);
                    return;
                }
                if (!waiting) Log.Information("The Keychain is locked. Its access classes are updated after the unlock.");
                waiting = true;
                await Task.Delay(UpgradeRetryInterval, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { Log.Warning(error, "The Keychain access class could not be updated."); }
    }, cancellationToken);

    /// <summary>One pass over this app's WhenUnlocked items. It changes the class only and never reads or writes a secret.</summary>
    internal (int Upgraded, SecStatusCode? Failure) UpgradeAccess()
    {
        var status = FindWhenUnlocked(out var items);
        if (status == SecStatusCode.ItemNotFound) return (0, null);
        if (status != SecStatusCode.Success) return (0, status);

        var upgraded = 0;
        SecStatusCode? failure = null;
        foreach (var (service, account) in items)
        {
            // The class in the query leaves an item alone that a write has already moved in the meantime.
            using var query = new SecRecord(SecKind.GenericPassword)
            {
                Service = service,
                Account = account,
                Accessible = SecAccessible.WhenUnlocked,
                UseDataProtectionKeychain = true
            };
            using var attributes = new SecRecord { Accessible = SecAccessible.AfterFirstUnlock };
            var updated = SecKeyChain.Update(query, attributes);
            if (updated == SecStatusCode.Success) upgraded++;
            else if (updated != SecStatusCode.ItemNotFound) failure = updated;
        }
        return (upgraded, failure);
    }

    private SecStatusCode FindWhenUnlocked(out List<(string Service, string Account)> items)
    {
        items = [];
        using var record = new SecRecord(SecKind.GenericPassword) { Accessible = SecAccessible.WhenUnlocked, UseDataProtectionKeychain = true };
        using var query = NSMutableDictionary.FromDictionary(record.ToDictionary());
        var library = Dlfcn.dlopen(SecurityLibrary, 0);
        // SecKeyChain.QueryAsRecord always asks for the secrets too, so the attribute-only query is built here.
        query[Constant(library, "kSecReturnAttributes")] = NSNumber.FromBoolean(true);
        query[Constant(library, "kSecMatchLimit")] = Constant(library, "kSecMatchLimitAll");
        var status = SecItemCopyMatching(query.Handle, out var result);
        GC.KeepAlive(query);
        if (status != SecStatusCode.Success) return status;

        using var found = Runtime.GetNSObject<NSArray>(result, true);
        var serviceKey = Constant(library, "kSecAttrService");
        var accountKey = Constant(library, "kSecAttrAccount");
        var prefix = Service(string.Empty);
        for (nuint index = 0; index < (found?.Count ?? 0); index++)
        {
            var attributes = found!.GetItem<NSDictionary>(index);
            if (attributes[serviceKey]?.ToString() is { } service && service.StartsWith(prefix, StringComparison.Ordinal)
                && attributes[accountKey]?.ToString() is { } account)
                items.Add((service, account));
        }
        return status;
    }

    private static NSString Constant(IntPtr library, string name)
        => Dlfcn.GetStringConstant(library, name) ?? throw new InvalidOperationException($"{name} is missing from the Security framework.");

    [DllImport(SecurityLibrary)]
    private static extern SecStatusCode SecItemCopyMatching(NativeHandle query, out IntPtr result);
}
