#nullable enable
using System;
using System.Security.Cryptography;
using System.Text;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;

namespace Wino.Core.Services.Agents;

public sealed class AgentServerSettings(IConfigurationService configuration, ISecureItemStore secureItems) : IAgentServerSettings
{
    public const int DefaultPort = 42819;

    private const string Prefix = "AgentServer.";
    private const string TokenScope = "agent-server";
    private const string TokenAccount = "token";
    private readonly object _tokenGate = new();

    public event EventHandler<string>? Changed;

    public bool IsEnabled
    {
        get => configuration.Get(Prefix + nameof(IsEnabled), false);
        set => Set(nameof(IsEnabled), IsEnabled, value);
    }

    public int Port
    {
        get => configuration.Get(Prefix + nameof(Port), DefaultPort) is var port and > 1023 and <= 65535 ? port : DefaultPort;
        set => Set(nameof(Port), Port, value);
    }

    public AgentServerAccess Access
    {
        get => (AgentServerAccess)configuration.Get(Prefix + nameof(Access), (int)AgentServerAccess.ReadOnly);
        set => Set(nameof(Access), (int)Access, (int)value);
    }

    public bool IsSendingAllowed
    {
        get => configuration.Get(Prefix + nameof(IsSendingAllowed), false);
        set => Set(nameof(IsSendingAllowed), IsSendingAllowed, value);
    }

    public string GetOrCreateToken()
    {
        lock (_tokenGate)
        {
            if (secureItems.Read(TokenScope, TokenAccount) is { Length: > 0 } stored)
                return Encoding.UTF8.GetString(stored);

            return WriteNewToken();
        }
    }

    public string RegenerateToken()
    {
        string token;
        lock (_tokenGate)
            token = WriteNewToken();

        Changed?.Invoke(this, "Token");
        return token;
    }

    private string WriteNewToken()
    {
        var token = "wino_" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        secureItems.Write(TokenScope, TokenAccount, Encoding.UTF8.GetBytes(token));
        return token;
    }

    private void Set<T>(string name, T current, T value)
    {
        if (Equals(current, value))
            return;

        configuration.Set(Prefix + name, value!);
        Changed?.Invoke(this, name);
    }
}
