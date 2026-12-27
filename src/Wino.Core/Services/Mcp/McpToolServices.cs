#nullable enable
using Wino.Agent.Runtime.Ports;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Services.Assistant;
using Wino.Services.Interfaces;

namespace Wino.Core.Services.Mcp;

/// <summary>The services the tools run on. Search, availability and app lock are missing on hosts without them.</summary>
public sealed record McpToolServices(
    IMcpServerSettings Settings,
    IAgentDomainQueries Queries,
    AgentPlanExecutor Executor,
    IAccountService Accounts,
    IMailService Mails,
    IFolderService Folders,
    ICalendarService Calendars,
    ITaskQueryService Tasks,
    IMailCategoryService Categories,
    IPreferencesService Preferences,
    IWinoRequestDelegator Requests,
    McpMailWriter Writer,
    McpDraftChecks Checks,
    IMailInvitationService Invitations,
    IAdvancedSearchService? Search = null,
    ICalendarAvailabilityService? Availability = null,
    IAppLockService? AppLock = null);
