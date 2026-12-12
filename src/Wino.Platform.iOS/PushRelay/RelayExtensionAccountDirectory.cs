#nullable enable
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using System.Text.Json;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Platform.Apple.PushRelay;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Notifications;

namespace Wino.Platform.iOS.PushRelay;

/// <summary>
/// Keeps the Keychain directory the Notification Service Extension reads in step with the accounts: every account's
/// provider, address, token key and how much its alerts may show, keyed by the local account id the relay sends as
/// <c>cid</c>. The content level follows the notification settings and an organization's "hide notification content".
/// </summary>
public sealed class RelayExtensionAccountDirectory(IAccountService accounts, ISecureItemStore secureItems, IMessenger messenger, IPreferencesService preferences)
    : IRecipient<AccountCreatedMessage>, IRecipient<AccountUpdatedMessage>, IRecipient<AccountRemovedMessage>, IRecipient<OrganizationStateChangedMessage>
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly ILogger _logger = Log.ForContext<RelayExtensionAccountDirectory>();
    private bool _started;

    public async Task StartAsync()
    {
        if (_started) return;
        _started = true;
        messenger.Register<AccountCreatedMessage>(this);
        messenger.Register<AccountUpdatedMessage>(this);
        messenger.Register<AccountRemovedMessage>(this);
        messenger.Register<OrganizationStateChangedMessage>(this);
        preferences.PropertyChanged += PreferenceChanged;
        LogExtensionTrace();
        await RefreshAsync().ConfigureAwait(false);
    }

    /// <summary>The extension's rolling trace from the last pushes (shared Keychain), so device logs show what it did.</summary>
    private void LogExtensionTrace()
    {
        try
        {
            var bytes = secureItems.Read("relay-extension-log", "trace");
            if (bytes is null) { _logger.Information("Notification extension trace: none."); return; }
            _logger.Information("Notification extension trace:\n{Trace}", System.Text.Encoding.UTF8.GetString(bytes));
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "The notification extension trace could not be read.");
        }
    }

    public void Receive(AccountCreatedMessage message) => _ = RefreshAsync();
    public void Receive(AccountUpdatedMessage message) => _ = RefreshAsync();
    public void Receive(AccountRemovedMessage message) => _ = RefreshAsync();
    public void Receive(OrganizationStateChangedMessage message) => _ = RefreshAsync();

    private void PreferenceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IPreferencesService.MailNotificationContent)) _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            var list = await accounts.GetAccountsAsync().ConfigureAwait(false) ?? [];
            secureItems.DeleteScope(RelayExtensionShared.DirectoryScope);
            foreach (var account in list)
            {
                var provider = account.ProviderType switch
                {
                    MailProviderType.Outlook => RelayExtensionShared.ProviderGraph,
                    MailProviderType.Gmail => RelayExtensionShared.ProviderGmail,
                    MailProviderType.IMAP4 => RelayExtensionShared.ProviderImap,
                    _ => null
                };
                if (provider is null) continue;

                var entry = new RelayExtensionAccount
                {
                    Provider = provider,
                    Address = account.Address ?? string.Empty,
                    AuthenticationAddress = account.AuthenticationAddress,
                    CredentialKey = account.ProviderType == MailProviderType.Gmail ? account.Id.ToString("N") : null,
                    Content = (int)NotificationSettingsResolver.ResolveMail(preferences, account.Preferences).Content
                };
                secureItems.Write(RelayExtensionShared.DirectoryScope, account.Id.ToString("D"),
                    JsonSerializer.SerializeToUtf8Bytes(entry, RelayExtensionJsonContext.Default.RelayExtensionAccount),
                    SecureItemAccess.ThisDeviceOnlyAfterFirstUnlock);
            }
            _logger.Information("Notification extension directory written for {Count} accounts.", list.Count);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "The notification extension's account directory could not be written.");
        }
        finally
        {
            _lock.Release();
        }
    }
}
