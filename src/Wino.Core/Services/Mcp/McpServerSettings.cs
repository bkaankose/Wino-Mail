#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Mcp;

namespace Wino.Core.Services.Mcp;

/// <summary>
/// Settings in the local configuration, keys in the secure store. The store holds only the SHA-256 of a key: the app has
/// the key, and Wino needs only to recognize it.
/// </summary>
public sealed class McpServerSettings(IConfigurationService configuration, ISecureItemStore secureItems) : IMcpServerSettings
{
    private const string Prefix = "McpServer.";
    private const string AppsKey = Prefix + "Apps";
    private const string HiddenAccountsKey = Prefix + "HiddenAccounts";
    private const string KeyScope = "mcp-server";
    private const char RowSeparator = '\n';
    private const char FieldSeparator = '\t';

    private readonly object _gate = new();
    private List<McpConnectedApp>? _apps;
    private Dictionary<Guid, byte[]>? _keyHashes;

    public event EventHandler<string>? Changed;

    public bool IsEnabled
    {
        get => configuration.Get(Prefix + nameof(IsEnabled), false);
        set => Set(nameof(IsEnabled), IsEnabled, value);
    }

    public McpServerAccess Access
    {
        get => (McpServerAccess)configuration.Get(Prefix + nameof(Access), (int)McpServerAccess.ReadOnly);
        set => Set(nameof(Access), (int)Access, (int)value);
    }

    public bool IsAccountShared(Guid accountId) => !HiddenAccounts().Contains(accountId);

    public void SetAccountShared(Guid accountId, bool isShared)
    {
        var hidden = HiddenAccounts();
        if (isShared ? !hidden.Remove(accountId) : !hidden.Add(accountId))
            return;

        configuration.Set(HiddenAccountsKey, string.Join(FieldSeparator, hidden));
        Changed?.Invoke(this, nameof(IsAccountShared));
    }

    public IReadOnlyList<McpConnectedApp> ConnectedApps
    {
        get
        {
            lock (_gate)
                return Apps().ToArray();
        }
    }

    public string AddApp(string name)
    {
        var key = "wino_" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var app = new McpConnectedApp(Guid.NewGuid(), Clean(name), DateTimeOffset.Now);
        lock (_gate)
        {
            var apps = Apps();
            secureItems.Write(KeyScope, app.Id.ToString("N"), Hash(key));
            apps.Add(app);
            _keyHashes = null;
            SaveApps(apps);
        }

        Changed?.Invoke(this, nameof(ConnectedApps));
        return key;
    }

    public void RemoveApp(Guid appId)
    {
        lock (_gate)
        {
            var apps = Apps();
            if (apps.RemoveAll(app => app.Id == appId) == 0)
                return;

            SaveApps(apps);
            _keyHashes = null;
            secureItems.Delete(KeyScope, appId.ToString("N"));
        }

        Changed?.Invoke(this, nameof(ConnectedApps));
    }

    public McpConnectedApp? FindApp(string key)
    {
        var presented = Hash(key);
        lock (_gate)
        {
            var apps = Apps();
            _keyHashes ??= apps
                .Select(app => (app.Id, Hash: secureItems.Read(KeyScope, app.Id.ToString("N"))))
                .Where(static entry => entry.Hash is { Length: > 0 })
                .ToDictionary(static entry => entry.Id, static entry => entry.Hash!);

            McpConnectedApp? found = null;
            foreach (var app in apps)
            {
                if (_keyHashes.TryGetValue(app.Id, out var expected) && CryptographicOperations.FixedTimeEquals(presented, expected))
                    found = app;
            }

            return found;
        }
    }

    private static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));

    private static string Clean(string name)
        => name.Replace(FieldSeparator, ' ').Replace(RowSeparator, ' ').Replace('\r', ' ').Trim();

    private List<McpConnectedApp> Apps()
    {
        if (_apps is not null)
            return _apps;

        _apps = [];
        foreach (var row in configuration.Get(AppsKey, string.Empty).Split(RowSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = row.Split(FieldSeparator);
            if (fields.Length == 3 && Guid.TryParse(fields[0], out var id) && long.TryParse(fields[1], CultureInfo.InvariantCulture, out var seconds))
                _apps.Add(new McpConnectedApp(id, fields[2], DateTimeOffset.FromUnixTimeSeconds(seconds)));
        }

        return _apps;
    }

    private void SaveApps(List<McpConnectedApp> apps)
        => configuration.Set(AppsKey, string.Join(RowSeparator, apps.Select(static app =>
            string.Join(FieldSeparator, app.Id.ToString("N"), app.AddedAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), app.Name))));

    private HashSet<Guid> HiddenAccounts()
    {
        var hidden = new HashSet<Guid>();
        foreach (var text in configuration.Get(HiddenAccountsKey, string.Empty).Split(FieldSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (Guid.TryParse(text, out var id))
                hidden.Add(id);
        }

        return hidden;
    }

    private void Set<T>(string name, T current, T value)
    {
        if (Equals(current, value))
            return;

        configuration.Set(Prefix + name, value!);
        Changed?.Invoke(this, name);
    }
}
