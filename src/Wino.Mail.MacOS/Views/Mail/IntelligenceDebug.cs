#if DEBUG
using Wino.Mail.MacOS.Infrastructure;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// Debug-bridge commands for the reader's Wino Intelligence card (DEBUG builds only): <c>intel-header</c> (presenter and
/// card state), <c>intel-card demo|empty|off</c> (invented Wino Intelligence state: a summary and labels, or processed with
/// nothing found, so the buttons move to the To line; it also loads the stored mail flow actions of the shown mail as
/// suggestions), <c>intel-expand</c> (opens or closes the card as a click on the row does), <c>intel-translate [code]</c>
/// and <c>intel-process</c>. Nothing signs in or changes an account.
/// </summary>
public sealed partial class MailRenderingPageViewController
{
    private void RegisterIntelligenceDebugCommands()
    {
        MacDebugBridge.Register("intel-header", _ => IntelligenceDebugAsync(() => Task.CompletedTask));

        MacDebugBridge.Register("intel-card", args => IntelligenceDebugAsync(() =>
        {
            _demoCard = args.Length == 0 || args[0] == "off" ? null : args[0];
            ViewModel.SetIntelligenceVisible(_intelligence is { } presenter && IsIntelligenceShown(presenter));
            ViewModel.IsLeadBesideSummary = _intelligence is { } shown && IsIntelligenceShown(shown) && BriefingText(shown).Length > 0;
            SyncIntelligenceCard();
            return Task.Delay(600);
        }));

        MacDebugBridge.Register("intel-expand", _ => IntelligenceDebugAsync(() =>
        {
            _intelligenceCard?.ToggleExpanded();
            return Task.CompletedTask;
        }));

        MacDebugBridge.Register("intel-translate", args => IntelligenceDebugAsync(() =>
        {
            if (_intelligence is not { IsTranslateAvailable: true } presenter) return Task.CompletedTask;
            if (args.Length > 0) presenter.SelectedTargetLanguage = args[0];
            return presenter.ShowSelectedTranslationAsync();
        }));

        MacDebugBridge.Register("intel-process", _ => IntelligenceDebugAsync(() =>
            _intelligence is { CanRequestProcessing: true } presenter
                ? presenter.RequestProcessingCommand.ExecuteAsync(null)
                : Task.CompletedTask));
    }

    /// <summary>Runs <paramref name="action"/> on the UI thread, waits for it, and reports the card state.</summary>
    private async Task<string> IntelligenceDebugAsync(Func<Task> action)
    {
        if (_intelligenceDisposed || _intelligence is null) return "no reader";
        Task operation = Task.CompletedTask;
        await Dispatcher.ExecuteOnUIThread(() => operation = action());
        await operation;
        var result = string.Empty;
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            var presenter = _intelligence;
            result = presenter is null
                ? "no reader"
                : $"visible={presenter.IsVisible} demo={_demoCard ?? "off"} key={presenter.ContentKey} suggestions={ViewModel.Suggestions.Count} " +
                  $"showingTranslation={presenter.IsShowingTranslation} | {_intelligenceCard?.Dump()}";
        });
        return result;
    }
}
#endif
