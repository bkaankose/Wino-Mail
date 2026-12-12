#nullable enable
using System;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Organizations;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Wino Business account setup presets: the organization's admin picks the provider, or the IMAP or POP3 servers, for
/// a company domain. A preset carries hosts, ports and URLs only; the user always types their own password here.
/// </summary>
public partial class AccountSetupPageViewModel
{
    private OrganizationAccountPresetDto? FindOrganizationPreset(string address)
        => _organizationPolicy?.Current.FindAccountPreset(address);

    /// <summary>The provider an organization preset forces for <paramref name="address"/>; null without one.</summary>
    private AccountSetupProviderChoice? GetOrganizationProviderChoice(string address)
    {
        AccountSetupProviderChoiceKind? kind = FindOrganizationPreset(address)?.Provider switch
        {
            OrganizationPresetProviders.Google => AccountSetupProviderChoiceKind.Google,
            OrganizationPresetProviders.Microsoft => AccountSetupProviderChoiceKind.Microsoft,
            OrganizationPresetProviders.Exchange => AccountSetupProviderChoiceKind.Exchange,
            OrganizationPresetProviders.Imap => AccountSetupProviderChoiceKind.Imap,
            OrganizationPresetProviders.Pop3 => AccountSetupProviderChoiceKind.Pop3,
            _ => null
        };

        return kind is { } value ? ProviderChoices.FirstOrDefault(choice => choice.Kind == value) : null;
    }

    /// <summary>The servers an IMAP or POP3 preset sets for <paramref name="address"/>, without any sign-in secret.</summary>
    private CustomServerInformation? GetOrganizationPresetServer(string address)
    {
        if (FindOrganizationPreset(address) is not { } preset
            || preset.Provider is not (OrganizationPresetProviders.Imap or OrganizationPresetProviders.Pop3)
            || string.IsNullOrWhiteSpace(preset.IncomingHost)
            || string.IsNullOrWhiteSpace(preset.OutgoingHost)
            || preset.IncomingPort is not > 0
            || preset.OutgoingPort is not > 0)
            return null;

        var userName = preset.UsernameFormat switch
        {
            OrganizationPresetUsernameFormats.LocalPart => address[..Math.Max(0, address.IndexOf('@'))],
            OrganizationPresetUsernameFormats.Ask => string.Empty,
            _ => address
        };

        var isImap = preset.Provider == OrganizationPresetProviders.Imap;

        return new CustomServerInformation
        {
            Id = Guid.NewGuid(),
            Address = address,
            IncomingServer = preset.IncomingHost.Trim(),
            IncomingServerPort = preset.IncomingPort.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
            IncomingServerSocketOption = ToConnectionSecurity(preset.IncomingSecurity),
            IncomingServerUsername = userName,
            IncomingServerType = isImap ? CustomIncomingServerType.IMAP4 : CustomIncomingServerType.POP3,
            OutgoingServer = preset.OutgoingHost.Trim(),
            OutgoingServerPort = preset.OutgoingPort.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
            OutgoingServerSocketOption = ToConnectionSecurity(preset.OutgoingSecurity),
            OutgoingServerUsername = userName,
            CalDavServiceUrl = isImap ? preset.CalDavUrl?.Trim() ?? string.Empty : string.Empty,
            CardDavServiceUrl = isImap ? preset.CardDavUrl?.Trim() ?? string.Empty : string.Empty,
            ConnectionPolicyVersion = ImapConnectionPolicyVersion.Corrected,
            MaxConcurrentClients = 5
        };
    }

    private static ImapConnectionSecurity ToConnectionSecurity(string? security) => security switch
    {
        OrganizationPresetSecurity.SslTls => ImapConnectionSecurity.SslTls,
        OrganizationPresetSecurity.StartTls => ImapConnectionSecurity.StartTls,
        _ => ImapConnectionSecurity.Auto
    };

    /// <summary>The EWS address an Exchange preset sets for <paramref name="address"/>; null without one.</summary>
    private string? GetOrganizationPresetExchangeUrl(string address)
        => FindOrganizationPreset(address) is { Provider: OrganizationPresetProviders.Exchange, ExchangeUrl: { } url } && !string.IsNullOrWhiteSpace(url)
            ? url.Trim()
            : null;

    [ObservableProperty]
    public partial bool IsOrganizationPresetSignIn { get; set; }

    [ObservableProperty]
    public partial string OrganizationPresetText { get; set; } = string.Empty;

    private void ClearOrganizationPresetSignIn()
    {
        IsOrganizationPresetSignIn = false;
        OrganizationPresetText = string.Empty;
    }

    /// <summary>The sign-in step runs on the organization's servers: say so, and open the user name box when the preset asks for one.</summary>
    private void ApplyOrganizationPresetSignIn(string address)
    {
        if (FindOrganizationPreset(address) is not { } preset)
            return;

        var organizationName = _organizationPolicy?.Current.OrganizationName ?? string.Empty;
        var domain = preset.Domain ?? AddressDomain;

        OrganizationPresetText = string.IsNullOrWhiteSpace(preset.Note)
            ? string.Format(Translator.Business_Preset_SignIn, organizationName, domain)
            : string.Format(Translator.Business_Preset_SignInWithNote, organizationName, domain, preset.Note.Trim());
        IsOrganizationPresetSignIn = true;

        if (preset.UsernameFormat == OrganizationPresetUsernameFormats.Ask)
            IsImapUserNameShown = true;
    }
}
