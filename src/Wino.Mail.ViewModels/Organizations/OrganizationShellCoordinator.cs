#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Organizations;

namespace Wino.Mail.ViewModels.Organizations;

public sealed class OrganizationShellCoordinator :
    IOrganizationShellCoordinator,
    IRecipient<OrganizationStateChangedMessage>,
    IRecipient<WinoAccountSignedInMessage>,
    IRecipient<WinoAccountSignedOutMessage>
{
    // The website promises that a change reaches the apps within 15 minutes.
    private static readonly TimeSpan RefreshMaxAge = TimeSpan.FromMinutes(15);

    private const string AnnouncementSeenKey = "OrganizationAnnouncementSeenId";
    private const string JoinOfferSeenKey = "OrganizationJoinOfferSeen";
    private const string WelcomeSeenKey = "OrganizationWelcomeSeen";
    private const string ReportVerdictSeenKey = "OrganizationReportVerdictSeen";

    private readonly IWinoOrganizationService _organizationService;
    private readonly IWinoAccountProfileService _profileService;
    private readonly IAppLockService _appLockService;
    private readonly IPreferencesService _preferencesService;
    private readonly IConfigurationService _configuration;
    private readonly IDispatcher _dispatcher;
    private readonly ILogger _logger = Log.ForContext<OrganizationShellCoordinator>();

    private bool _isSignedIn;
    private DateTimeOffset _lastTimerRefreshUtc = DateTimeOffset.MinValue;

    public OrganizationShellCoordinator(
        IMessenger messenger,
        IWinoOrganizationService organizationService,
        IWinoAccountProfileService profileService,
        IAppLockService appLockService,
        IPreferencesService preferencesService,
        IConfigurationService configuration,
        IDispatcher dispatcher,
        IPlatformCapabilities capabilities)
    {
        _organizationService = organizationService;
        _profileService = profileService;
        _appLockService = appLockService;
        _preferencesService = preferencesService;
        _configuration = configuration;
        _dispatcher = dispatcher;
        IsEnabled = capabilities.OrganizationSettings;

        if (IsEnabled)
        {
            messenger.Register<OrganizationStateChangedMessage>(this);
            messenger.Register<WinoAccountSignedInMessage>(this);
            messenger.Register<WinoAccountSignedOutMessage>(this);
        }
    }

    public bool IsEnabled { get; }

    public OrganizationState Current => _organizationService.Current;

    public TimeSpan RefreshTimerInterval { get; } = TimeSpan.FromMinutes(1);

    // The organization state often changes right after a sign-in, whose own message would otherwise take the bar
    // the same moment; waiting a little lets the notices queue behind it instead of competing with it.
    public TimeSpan NoticeDelay { get; } = TimeSpan.FromSeconds(3);

    public event EventHandler? StateChanged;

    // A cached state of an account that is no longer signed in still needs one refresh, which clears it.
    private bool HasWinoAccount => _isSignedIn || Current.WinoAccountId is not null;

    public async Task StartAsync()
    {
        if (!IsEnabled)
            return;

        _lastTimerRefreshUtc = DateTimeOffset.MinValue;
        _isSignedIn = await _profileService.HasActiveAccountAsync().ConfigureAwait(false);
        if (!HasWinoAccount)
            return;

        // The cached state may already require the lock; a change message only comes when the state differs.
        await _organizationService.RefreshAsync(force: false).ConfigureAwait(false);
        await RaiseStateChangedAsync().ConfigureAwait(false);
    }

    public void OnForeground()
    {
        if (!IsEnabled || !HasWinoAccount)
            return;

        _ = _organizationService.RefreshIfStaleAsync(RefreshMaxAge);
    }

    // Ticks every minute so a change lands within about 15 minutes of the last check; while refreshes fail, the timer
    // tries at most once per 15 minutes instead of every tick.
    public void OnRefreshTimerTick()
    {
        if (!IsEnabled || !HasWinoAccount)
            return;

        var now = DateTimeOffset.UtcNow;
        if (now - _lastTimerRefreshUtc < RefreshMaxAge)
            return;

        if (_organizationService.LastRefreshedUtc is { } lastRefreshed && now - lastRefreshed <= RefreshMaxAge)
            return;

        _lastTimerRefreshUtc = now;
        _ = _organizationService.RefreshIfStaleAsync(RefreshMaxAge);
    }

    public bool IsAppLockSetupRequired
        => IsEnabled && Current.IsAppLockBlocking && _appLockService.IsSupported && !_appLockService.IsEnabled;

    public bool ShouldPromptForAppLock
        => IsEnabled && Current.RequireAppLock && _appLockService.IsSupported && !_appLockService.IsEnabled;

    public Task SignOutFromAppLockSetupAsync() => _profileService.SignOutAsync();

    public void Receive(OrganizationStateChangedMessage message) => _ = RaiseStateChangedAsync();

    public void Receive(WinoAccountSignedInMessage message) => _isSignedIn = true;

    public void Receive(WinoAccountSignedOutMessage message) => _isSignedIn = false;

    // The state is applied on a background thread inside the organization service; a failure here must not reach it,
    // or the refresh would count as failed.
    private async Task RaiseStateChangedAsync()
    {
        try
        {
            await _dispatcher.ExecuteOnUIThread(() =>
            {
                _preferencesService.RefreshManagedPreferences();
                StateChanged?.Invoke(this, EventArgs.Empty);
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[Organization] The shell could not apply the organization state.");
        }
    }

    public IReadOnlyList<OrganizationNotice> TakeDueNotices()
    {
        var notices = new List<OrganizationNotice>();
        if (!IsEnabled)
            return notices;

        var organization = Current;

        if (organization.Announcement is { } announcement)
        {
            var announcementId = string.IsNullOrWhiteSpace(announcement.Id)
                ? announcement.UpdatedUtc?.ToString("O") ?? announcement.Text ?? string.Empty
                : announcement.Id;
            var seenId = $"{organization.Organization?.Id:N}:{announcementId}";
            if (_configuration.Get<string>(AnnouncementSeenKey, string.Empty) != seenId)
            {
                _configuration.Set(AnnouncementSeenKey, seenId);
                var hasLink = Uri.TryCreate(announcement.Url, UriKind.Absolute, out var link);
                notices.Add(new OrganizationNotice(
                    InfoBarMessageType.Information,
                    organization.OrganizationName,
                    announcement.Text ?? string.Empty,
                    hasLink ? Translator.Business_Announcement_Open : Translator.Business_Announcement_View,
                    hasLink ? link : null));
            }
        }

        // Owner and admins only, once per app session while the invoice stays unpaid.
        if (_organizationService.IsOverdueInvoiceNoticeDue)
        {
            _organizationService.MarkOverdueInvoiceNoticeShown();
            notices.Add(new OrganizationNotice(
                InfoBarMessageType.Warning,
                Translator.Business_Billing_OverdueTitle,
                OrganizationBillingTexts.OverdueMessage(organization),
                OrganizationBillingTexts.OverdueAction(organization),
                organization.OverdueInvoiceUri ?? _organizationService.BillingUri));
        }

        if (_organizationService.Offboarding is { IsShownInShell: false } offboarding)
        {
            _organizationService.MarkOffboardingShown();
            notices.Add(new OrganizationNotice(
                InfoBarMessageType.Information,
                string.Format(Translator.Business_Offboarding_Title, offboarding.OrganizationName),
                Translator.Business_Offboarding_InfoBar,
                Translator.Business_Offboarding_Review,
                null));
        }

        // A new member is welcomed once, in the first 14 days after joining.
        if (organization.IsActive && organization.JoinedUtc is { } joinedUtc && DateTimeOffset.UtcNow - joinedUtc < TimeSpan.FromDays(14))
        {
            var welcomeKey = $"{organization.WinoAccountId:N}:{organization.Organization?.Id:N}";
            if (_configuration.Get<string>(WelcomeSeenKey, string.Empty) != welcomeKey)
            {
                _configuration.Set(WelcomeSeenKey, welcomeKey);
                notices.Add(new OrganizationNotice(
                    InfoBarMessageType.Information,
                    string.Format(Translator.Business_Welcome_Title, organization.OrganizationName),
                    organization.Welcome?.Text is { } welcome && !string.IsNullOrWhiteSpace(welcome) ? welcome : Translator.Business_Welcome_Default,
                    Translator.Business_Announcement_View,
                    null));
            }
        }

        if (_organizationService.PendingPolicyChange is { } change && organization.IsActive)
        {
            _organizationService.MarkPolicyChangeShown();
            notices.Add(new OrganizationNotice(
                InfoBarMessageType.Information,
                string.Format(Translator.Business_PolicyChanged_Title, change.OrganizationName),
                OrganizationPolicyNames.Describe(change) is { Length: > 0 } named
                    ? named
                    : string.Format(Translator.Business_PolicyChanged_Message, change.TurnedOn, change.TurnedOff, organization.SettingsTitle),
                Translator.Business_Announcement_View,
                null));
        }

        // IT reviewed one of the member's reports. The first time a Wino Account is seen, its existing verdicts are only
        // remembered, so old reviews don't show after signing in on a new device. An account with no verdict yet is
        // remembered too, otherwise its first verdict would be taken for an old one and never shown.
        if (organization.IsActive && organization.LatestReportVerdictUtc is null)
        {
            var accountPrefix = $"{organization.WinoAccountId:N}:";
            if (!_configuration.Get<string>(ReportVerdictSeenKey, string.Empty).StartsWith(accountPrefix, StringComparison.Ordinal))
                _configuration.Set(ReportVerdictSeenKey, accountPrefix + "none");
        }
        else if (organization.IsActive && organization.LatestReportVerdictUtc is { } verdictUtc && !string.IsNullOrWhiteSpace(organization.LatestReportVerdict))
        {
            var accountPrefix = $"{organization.WinoAccountId:N}:";
            var verdictKey = accountPrefix + verdictUtc.UtcDateTime.ToString("O");
            var seen = _configuration.Get<string>(ReportVerdictSeenKey, string.Empty);
            if (seen != verdictKey)
            {
                _configuration.Set(ReportVerdictSeenKey, verdictKey);
                if (seen.StartsWith(accountPrefix, StringComparison.Ordinal))
                {
                    notices.Add(new OrganizationNotice(
                        InfoBarMessageType.Information,
                        Translator.Business_Report_Verdict_NoticeTitle,
                        string.Format(Translator.Business_Report_Verdict_Notice, organization.OrganizationName, ReportVerdictNames.For(organization.LatestReportVerdict)),
                        Translator.Business_Announcement_View,
                        null));
                }
            }
        }

        if (organization.Joinable is { } joinable && !string.IsNullOrWhiteSpace(joinable.OrganizationName))
        {
            var seenKey = $"{organization.WinoAccountId:N}:{joinable.OrganizationName}";
            if (_configuration.Get<string>(JoinOfferSeenKey, string.Empty) != seenKey)
            {
                _configuration.Set(JoinOfferSeenKey, seenKey);
                notices.Add(new OrganizationNotice(
                    InfoBarMessageType.Information,
                    string.Format(Translator.Business_Join_Title, joinable.OrganizationName),
                    joinable.Mode == OrganizationJoinModes.Auto
                        ? string.Format(Translator.Business_Join_Auto, joinable.Domain)
                        : string.Format(Translator.Business_Join_Request, joinable.Domain),
                    Translator.Business_Announcement_View,
                    null));
            }
        }

        return notices;
    }
}
