#if DEBUG
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.DeviceAi;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels.DeviceAi;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Debug-only layer over the real Apple Intelligence model. <c>deviceai state STATE|real</c> answers with a
/// <see cref="DeviceTextModelState"/> this Mac is not in; summaries still come from the real model. <c>deviceai tip</c> runs
/// the shell's tip check, <c>deviceai tip open|close|never</c> presses a part of the shown tip, <c>deviceai cover all|NAME|none</c> shows a coverage message on the open page, and
/// <c>deviceai</c> prints the state.
/// </summary>
internal sealed class DeviceAiDebug(IDeviceTextModel inner) : IDeviceTextModel
{
    private static DeviceTextModelState? _state;

    public static OnDeviceAiSettingsViewModel? Page { get; set; }

    public static void Register(Func<IDeviceAiService> service, Action showTip, Action<string> pressTip, Func<string> describeTip)
    {
        MacDebugBridge.Register("deviceai", async args =>
        {
            switch (args)
            {
                case ["state", var name]:
                    _state = Enum.TryParse<DeviceTextModelState>(name, true, out var state) ? state : null;
                    if (Page is not null) await Page.RefreshAsync();
                    else await service().RefreshAsync();
                    break;
                case ["cover", .. var names] when Page is { } page:
                    page.ShowCoverage(names switch
                    {
                        ["all"] => new DeviceAiCoverage(["All"], HasUncoveredAccounts: false),
                        ["none"] => new DeviceAiCoverage([], HasUncoveredAccounts: true),
                        _ => new DeviceAiCoverage([string.Join(' ', names)], HasUncoveredAccounts: true)
                    });
                    break;
                case ["tip"]:
                    showTip();
                    break;
                case ["tip", var button]:
                    pressTip(button);
                    break;
            }
            await Task.Delay(600);
            var described = Page is { } vm
                ? $"problem=\"{vm.DeviceProblemText}\" settings={vm.IsOpenSystemSettingsVisible} section={vm.IsDeviceSectionVisible} coverage=\"{vm.CoverageText}\" canChange={vm.CanChangeDeviceAi}/{vm.CanChangeShortSummary} on={vm.IsDeviceAiEnabled}/{vm.IsShortSummaryEnabled} winoAi={vm.IsWinoAiEnabled} plan={vm.IsWinoAiPlanNeeded}"
                : "no page";
            return $"{service().Status.State} | {described} | tip {describeTip()}";
        });
    }

    public DeviceTextModelKind Kind => inner.Kind;
    public bool CanDownload => inner.CanDownload;
    public bool CanOpenSystemSettings => inner.CanOpenSystemSettings;

    public Task<DeviceTextModelStatus> GetStatusAsync(CancellationToken cancellationToken = default)
        => _state is { } state
            ? Task.FromResult(new DeviceTextModelStatus(state, state == DeviceTextModelState.Failed ? "Simulated error" : null))
            : inner.GetStatusAsync(cancellationToken);

    public Task<DeviceTextModelStatus> DownloadAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default)
        => inner.DownloadAsync(progress, cancellationToken);
    public Task OpenSystemSettingsAsync() => inner.OpenSystemSettingsAsync();
    public string? DetectLanguage(string text) => inner.DetectLanguage(text);
    public Task<DeviceTextResult> GenerateAsync(string instructions, string prompt, CancellationToken cancellationToken = default)
        => inner.GenerateAsync(instructions, prompt, cancellationToken);
}
#endif
