#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Protocol;
using Serilog;
using Wino.Agent.Runtime.Ports;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.AppLock;
using Wino.Core.Domain.Models.Mcp;
using Wino.Core.Services.Assistant;
using Wino.Services.Interfaces;

namespace Wino.Core.Services.Mcp;

/// <summary>
/// The tools of the MCP server. A call that needs the user waits for them for a while, then tells the AI app so; the
/// same call again joins the first one, so the user is never asked twice for one thing.
/// </summary>
internal sealed partial class McpTools
{
    private static readonly TimeSpan MaximumWait = TimeSpan.FromSeconds(50);
    private static readonly TimeSpan ResultLifetime = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan LockedWindowWait = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan UnlockLifetime = TimeSpan.FromMinutes(10);
    private static readonly ILogger Logger = Log.ForContext<McpTools>();

    private sealed record RunningCall(McpCall Call, Task<McpToolResult> Result);

    private readonly IMcpServerSettings _settings;
    private readonly McpApprovalQueue _approvals;
    private readonly IAgentDomainQueries _queries;
    private readonly AgentPlanExecutor _executor;
    private readonly IAccountService _accounts;
    private readonly IMailService _mails;
    private readonly IFolderService _folders;
    private readonly ICalendarService _calendars;
    private readonly ITaskQueryService _tasks;
    private readonly IMailCategoryService _categories;
    private readonly IPreferencesService _preferences;
    private readonly IWinoRequestDelegator _requests;
    private readonly McpMailWriter _writer;
    private readonly McpDraftChecks _checks;
    private readonly IMailInvitationService _invitations;
    private readonly IAdvancedSearchService? _search;
    private readonly ICalendarAvailabilityService? _availability;
    private readonly IAppLockService? _appLock;
    private readonly Action<string, string> _recordChange;
    private readonly CancellationToken _stop;
    private readonly List<McpToolDefinition> _definitions;

    private readonly object _gate = new();
    private readonly Dictionary<string, RunningCall> _calls = new(StringComparer.Ordinal);
    private readonly HashSet<string> _needsFix = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, Lazy<Task<McpApprovalAnswer>>> _unlockQuestions = new();
    private long _lastCall = Environment.TickCount64;

    public McpTools(McpToolServices services, McpApprovalQueue approvals, Action<string, string> recordChange, CancellationToken stop)
    {
        _settings = services.Settings;
        _approvals = approvals;
        _queries = services.Queries;
        _executor = services.Executor;
        _accounts = services.Accounts;
        _mails = services.Mails;
        _folders = services.Folders;
        _calendars = services.Calendars;
        _tasks = services.Tasks;
        _categories = services.Categories;
        _preferences = services.Preferences;
        _requests = services.Requests;
        _writer = services.Writer;
        _checks = services.Checks;
        _invitations = services.Invitations;
        _search = services.Search;
        _availability = services.Availability;
        _appLock = services.AppLock;
        _recordChange = recordChange;
        _stop = stop;
        _definitions = CreateDefinitions();

        if (_appLock is not null)
        {
            _appLock.StateChanged += OnAppLockChanged;
            stop.Register(() => _appLock.StateChanged -= OnAppLockChanged);
        }
    }

    public List<Tool> List() => Offered().Select(static definition => new Tool
    {
        Name = definition.Name,
        Title = definition.Title,
        Description = definition.Description,
        InputSchema = ParseSchema(definition.InputSchema),
        Annotations = new ToolAnnotations
        {
            Title = definition.Title,
            ReadOnlyHint = definition.Level == McpToolLevel.Read,
            DestructiveHint = definition.IsDestructive,
            OpenWorldHint = definition.IsOpenWorld
        }
    }).ToList();

    public bool Offers(string name) => Offered().Any(definition => definition.Name == name);

    public async Task<McpToolResult> CallAsync(McpConnectedApp app, string name, IDictionary<string, JsonElement>? arguments, CancellationToken ct)
    {
        Interlocked.Exchange(ref _lastCall, Environment.TickCount64);
        var definition = _definitions.First(item => item.Name == name);
        var args = new McpToolArgs(arguments);
        var key = $"{app.Id:N}\n{name}\n{args.Canonical()}";

        RunningCall? running;
        lock (_gate)
        {
            if (!_calls.TryGetValue(key, out running))
            {
                var call = new McpCall(app, args, _needsFix.Contains(key), _approvals, _appLock, _stop);
                running = new RunningCall(call, Task.Run(() => RunAsync(definition, call), _stop));
                _calls[key] = running;
                _ = ForgetAsync(key, running);
            }
        }

        var deadline = DateTime.UtcNow + MaximumWait;
        while (true)
        {
            var left = deadline - DateTime.UtcNow;
            var slice = left > TimeSpan.Zero ? left : TimeSpan.FromSeconds(1);
            var finished = await Task.WhenAny(running.Result, Task.Delay(slice, ct)).ConfigureAwait(false);
            if (finished == running.Result)
                return await running.Result.ConfigureAwait(false);

            ct.ThrowIfCancellationRequested();
            if (running.Call.WaitingDetail is { } waiting)
                return McpToolResult.Status("waiting_for_user", waiting);
        }
    }

    /// <summary>
    /// A result is kept for a short time only when the user was asked, so the repeated call gets the answer. Everything
    /// else runs again: a second search must see new mail.
    /// </summary>
    private async Task ForgetAsync(string key, RunningCall running)
    {
        try
        {
            var result = await running.Result.ConfigureAwait(false);
            lock (_gate)
            {
                if (result.IsNeedsFix)
                    _needsFix.Add(key);
                else
                    _needsFix.Remove(key);
            }

            if (running.Call.HasAskedUser && !result.IsNeedsFix)
                await Task.Delay(ResultLifetime, _stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            lock (_gate)
                _calls.Remove(key);
        }
    }

    private async Task<McpToolResult> RunAsync(McpToolDefinition definition, McpCall call)
    {
        McpToolResult result;
        try
        {
            // The content of a new mail comes from the AI app, not from Wino, and the user unlocks when they select Send.
            if (definition.Name != "send_mail" && !await EnsureUnlockedAsync(call).ConfigureAwait(false))
                return McpToolResult.Status("declined", "The user did not unlock Wino for this app. Do not try again unless the user asks.");

            using var allowed = _appLock?.AllowActionsWhileLocked();
            result = await definition.Run(call).ConfigureAwait(false);
        }
        catch (McpInputException ex)
        {
            result = McpToolResult.Fail(ex.Message);
        }
        catch (AppLockedException)
        {
            result = McpToolResult.Fail("Wino is locked. Ask the user to unlock Wino, then try again.");
        }
        catch (OperationCanceledException) when (call.Ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "The MCP tool {Tool} failed.", definition.Name);
            result = McpToolResult.Fail("Wino could not complete this request. Tell the user.");
        }

        Logger.Information("The MCP tool {Tool} ended: {Outcome}.", definition.Name, result.IsError ? "failed" : "answered");
        return result;
    }

    private async Task<bool> EnsureUnlockedAsync(McpCall call)
    {
        if (_appLock?.IsLocked != true)
            return true;

        // AI apps make several calls at once; one answer of the user counts for all that wait.
        var question = _unlockQuestions.GetOrAdd(call.App.Id, _ => new Lazy<Task<McpApprovalAnswer>>(() => AskToUnlockAsync(call.App)));
        var answer = await call.WaitForUserAsync(() => question.Value, "Wino is locked. The user must unlock it for this app in the small Wino window.").ConfigureAwait(false);
        return answer.IsApproved;
    }

    private async Task<McpApprovalAnswer> AskToUnlockAsync(McpConnectedApp app)
    {
        using var unlocked = CancellationTokenSource.CreateLinkedTokenSource(_stop);
        void TakeQuestionAway(object? sender, EventArgs e)
        {
            if (_appLock?.IsLocked == true)
                return;

            try
            {
                unlocked.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The user answered at the same moment.
            }
        }

        _appLock!.StateChanged += TakeQuestionAway;
        try
        {
            if (!_appLock.IsLocked)
                return new McpApprovalAnswer(true);

            return await _approvals.AskAsync(new McpApprovalRequest(
                Guid.NewGuid(), McpApprovalKind.Unlock, app.Name,
                string.Format(CultureInfo.CurrentCulture, Translator.McpApproval_UnlockTitle, app.Name),
                Translator.AppLock_Unlock, Translator.McpApproval_NotNow) { NeedsUnlock = true }, unlocked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!_stop.IsCancellationRequested)
        {
            // The user unlocked Wino in its own window or for another question.
            return new McpApprovalAnswer(true);
        }
        finally
        {
            _appLock.StateChanged -= TakeQuestionAway;
            _unlockQuestions.TryRemove(app.Id, out _);
        }
    }

    private void OnAppLockChanged(object? sender, EventArgs e)
    {
        if (_appLock is { IsEnabled: true, IsLocked: false } && !_approvals.IsAppWindowOpen())
            _ = LockAfterUseAsync(_appLock);
    }

    /// <summary>
    /// Closing the main window locks Wino. After an unlock in the approval window there may never be a main window, so
    /// Wino locks again when no AI app used it for a while.
    /// </summary>
    private async Task LockAfterUseAsync(IAppLockService appLock)
    {
        try
        {
            Interlocked.Exchange(ref _lastCall, Environment.TickCount64);
            while (!appLock.IsLocked && !_approvals.IsAppWindowOpen())
            {
                var left = UnlockLifetime - TimeSpan.FromMilliseconds(Environment.TickCount64 - Interlocked.Read(ref _lastCall));
                if (left <= TimeSpan.Zero)
                {
                    appLock.LockSession();
                    return;
                }

                await Task.Delay(left, _stop).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The server stops, so nothing would lock Wino later.
            if (!_approvals.IsAppWindowOpen())
                appLock.LockSession();
        }
    }

    private IEnumerable<McpToolDefinition> Offered()
        => _definitions.Where(definition => definition.Level == McpToolLevel.Read || _settings.Access == McpServerAccess.ReadAndChange);

    private static JsonElement ParseSchema(string schema)
    {
        using var document = JsonDocument.Parse(schema);
        return document.RootElement.Clone();
    }

    private void Record(McpCall call, string format, string detail, params object[] values)
        => _recordChange(string.Format(CultureInfo.CurrentCulture, format, [call.App.Name, .. values]), detail);

    // ---- what the user shares ------------------------------------------------------------------------------------

    private async Task<List<MailAccount>> SharedAccountsAsync(CancellationToken ct)
        => (await _queries.GetAccountsAsync(ct).ConfigureAwait(false)).Where(account => _settings.IsAccountShared(account.Id)).ToList();

    private async Task<List<MailAccount>> SelectedAccountsAsync(McpCall call)
        => call.Args.Id("account_id") is { } id ? [await RequireAccountAsync(id, call.Ct).ConfigureAwait(false)] : await SharedAccountsAsync(call.Ct).ConfigureAwait(false);

    private async Task<MailAccount> RequireAccountAsync(Guid id, CancellationToken ct)
        => (await SharedAccountsAsync(ct).ConfigureAwait(false)).Find(account => account.Id == id)
           ?? throw new McpInputException("No shared account has this id. Call list_accounts.");

    private async Task<MailCopy> RequireMailAsync(Guid id, string source = "search_mail")
        => await _mails.GetSingleMailItemAsync(id).ConfigureAwait(false) is { AssignedAccount: { } account } mail && _settings.IsAccountShared(account.Id)
            ? mail
            : throw new McpInputException($"No mail has this id now. Call {source} again.");
}
