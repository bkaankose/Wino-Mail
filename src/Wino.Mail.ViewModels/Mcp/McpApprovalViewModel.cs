#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.AppLock;
using Wino.Core.Domain.Models.Mcp;

namespace Wino.Mail.ViewModels.Mcp;

/// <summary>What the small approval window needs from its platform.</summary>
public interface IMcpApprovalHost
{
    /// <summary>Shows the prompt of the platform (Windows Hello) in front of the approval window.</summary>
    Task<bool> VerifyBiometricAsync();

    /// <summary>The full path of the file the user picked, or null.</summary>
    Task<string?> PickFileAsync();
}

/// <summary>
/// The small window that asks the user before an AI app sends mail, invites people, changes much mail at once or reads
/// while Wino is locked. It shows one request of <see cref="IMcpApprovalQueue"/> at a time. A correct PIN or
/// biometric check here unlocks the app too, so the user is not asked again in the main window.
/// </summary>
public sealed partial class McpApprovalViewModel(IMcpApprovalQueue queue, IAppLockService appLock) : ObservableObject
{
    // A window that opens under the pointer must not take a click that was meant for something else.
    private static readonly TimeSpan AcceptDelay = TimeSpan.FromMilliseconds(700);

    private readonly List<string> _addedFiles = [];
    private McpApprovalRequest? _request;

    public IMcpApprovalHost? Host { get; set; }

    public McpApprovalMail? Mail => _request?.Mail;

    public string ToText => Join(Mail?.To);

    public string CcText => Join(Mail?.Cc);

    public string BccText => Join(Mail?.Bcc);

    public bool HasRequest => _request is not null;

    public string Title => _request?.Title ?? string.Empty;

    public string Detail => _request?.Detail ?? string.Empty;

    public bool HasDetail => Detail.Length > 0;

    public string DeclineText => _request?.DeclineText ?? string.Empty;

    /// <summary>"Send anyway" becomes "Send" when an attached file answered the only warning.</summary>
    public string AcceptText => IsUnlocking
        ? Translator.AppLock_Unlock
        : _request is { Kind: McpApprovalKind.SendMail } && Warnings.Count == 0 ? Translator.McpApproval_Send : _request?.AcceptText ?? string.Empty;

    public ObservableCollection<McpApprovalFact> Facts { get; } = [];

    public ObservableCollection<McpApprovalWarning> Warnings { get; } = [];

    public ObservableCollection<string> Attachments { get; } = [];

    public bool HasMail => Mail is not null;

    public bool HasAttachments => Attachments.Count > 0;

    public bool HasWarnings => Warnings.Count > 0;

    public bool CanAttach => Warnings.Any(static warning => warning.CanAttach);

    public bool CanSendSeparately => Mail?.CanSendSeparately == true;

    [ObservableProperty]
    public partial bool SendsSeparately { get; set; }

    /// <summary>The PIN step: shown at once for a read request, and after "Send" while Wino is locked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AcceptText), nameof(IsPinVisible), nameof(IsBiometricVisible), nameof(IsAcceptVisible), nameof(UnlockText))]
    public partial bool IsUnlocking { get; set; }

    public bool IsPinVisible => IsUnlocking && appLock.Method == AppLockMethod.Pin;

    public bool IsBiometricVisible => IsUnlocking && (appLock.Method == AppLockMethod.Biometric || appLock.IsBiometricEnabled);

    /// <summary>With Windows Hello alone, its own button is the only way on.</summary>
    public bool IsAcceptVisible => !IsUnlocking || IsPinVisible;

    public string UnlockText => IsPinVisible && !IsBiometricVisible ? Translator.McpApproval_Locked_Pin : Translator.McpApproval_Locked_Hello;

    [ObservableProperty]
    public partial string Pin { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorText { get; set; } = string.Empty;

    public bool HasError => ErrorText.Length > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcceptCommand), nameof(UseBiometricCommand))]
    public partial bool CanAccept { get; set; }

    /// <summary>Raised after another request, or none, is shown.</summary>
    public event EventHandler? RequestChanged;

    /// <summary>Shows the first request of the queue. Call on the UI thread.</summary>
    public void Refresh()
    {
        var current = queue.Current;
        if (current?.Id == _request?.Id)
            return;

        _request = current;
        _addedFiles.Clear();
        Replace(Facts, current?.Facts ?? []);
        Replace(Warnings, current?.Warnings ?? []);
        Replace(Attachments, current?.Mail?.Attachments.Select(static file => file.Folder.Length == 0
            ? file.Name
            : string.Format(CultureInfo.CurrentCulture, Translator.McpApproval_AttachmentFrom, file.Name, file.Folder)) ?? []);
        SendsSeparately = current?.Mail?.SendsSeparately == true;
        Pin = string.Empty;
        ErrorText = string.Empty;
        CanAccept = false;
        IsUnlocking = current?.Kind == McpApprovalKind.Unlock;
        OnPropertyChanged(string.Empty);
        RequestChanged?.Invoke(this, EventArgs.Empty);
        if (current is not null)
            _ = AllowAcceptAsync(current.Id);
    }

    [RelayCommand(CanExecute = nameof(CanAccept))]
    private async Task AcceptAsync()
    {
        if (_request is not { } request)
            return;

        // The app can lock while the window is open, so the lock counts at this moment.
        if (!IsUnlocking && appLock.IsLocked)
        {
            IsUnlocking = true;
            return;
        }

        if (IsUnlocking && appLock.IsLocked)
        {
            if (!await VerifyPinAsync())
                return;

            appLock.UnlockSession();
        }

        Approve(request);
    }

    [RelayCommand(CanExecute = nameof(CanAccept))]
    private async Task UseBiometricAsync()
    {
        if (_request is not { } request || Host is not { } host)
            return;

        ErrorText = string.Empty;
        if (!await host.VerifyBiometricAsync())
            return;

        appLock.UnlockSession();
        Approve(request);
    }

    [RelayCommand]
    private void Decline() => Answer(McpApprovalAnswer.Declined);

    [RelayCommand]
    private void EditInWino() => Answer(new McpApprovalAnswer(false) { EditInWino = true, AddedFiles = _addedFiles.ToArray() });

    [RelayCommand]
    private async Task AttachFileAsync()
    {
        if (Host is null || _request is not { } request || await Host.PickFileAsync() is not { } path || request.Id != _request?.Id)
            return;

        _addedFiles.Add(path);
        Attachments.Add(string.Format(CultureInfo.CurrentCulture, Translator.McpApproval_AttachmentFrom, Path.GetFileName(path), Path.GetFileName(Path.GetDirectoryName(path)) ?? string.Empty));
        foreach (var warning in Warnings.Where(static warning => warning.CanAttach).ToList())
            Warnings.Remove(warning);
        OnPropertyChanged(string.Empty);
    }

    private async Task<bool> VerifyPinAsync()
    {
        if (!IsPinVisible)
            return false;

        CanAccept = false;
        try
        {
            var pin = Pin;
            // The key derivation takes long enough to stall a frame.
            var result = await Task.Run(() => appLock.VerifyPin(pin));
            Pin = string.Empty;
            ErrorText = result.Status switch
            {
                AppLockPinVerificationStatus.Success => string.Empty,
                AppLockPinVerificationStatus.Throttled => string.Format(CultureInfo.CurrentCulture, Translator.AppLock_PinThrottled, Math.Max(1, (int)Math.Ceiling(result.RetryAfter.TotalSeconds))),
                _ => Translator.AppLock_PinWrong
            };
            return result.IsSuccess;
        }
        finally
        {
            CanAccept = true;
        }
    }

    private void Approve(McpApprovalRequest request)
    {
        if (request.Id == _request?.Id)
            Answer(new McpApprovalAnswer(true) { SendsSeparately = SendsSeparately, AddedFiles = _addedFiles.ToArray() });
    }

    private void Answer(McpApprovalAnswer answer)
    {
        if (_request is { } request)
            queue.Answer(request.Id, answer);
    }

    private async Task AllowAcceptAsync(Guid requestId)
    {
        await Task.Delay(AcceptDelay);
        if (_request?.Id == requestId)
            CanAccept = true;
    }

    private static string Join(IReadOnlyList<string>? people) => people is null ? string.Empty : string.Join("; ", people);

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
            target.Add(item);
    }
}
