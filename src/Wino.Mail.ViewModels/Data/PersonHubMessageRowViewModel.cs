#nullable enable
using System;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.PersonHub;

namespace Wino.Mail.ViewModels.Data;

public sealed partial class PersonHubMessageRowViewModel : ObservableObject
{
    public PersonHubMessageRowViewModel(PersonHubMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        Source = message;
        MailUniqueId = message.MailUniqueId;
        AccountId = message.AccountId;
        AccountName = message.AccountName ?? string.Empty;
        SenderName = !string.IsNullOrWhiteSpace(message.FromName) ? message.FromName : message.FromAddress ?? string.Empty;
        IsFromPerson = message.IsFromPerson;
        Subject = string.IsNullOrWhiteSpace(message.Subject) ? Translator.MailItemNoSubject : message.Subject;
        PreviewText = message.PreviewText ?? string.Empty;
        CreationDate = message.CreationDateUtc.ToLocalTime();
        DateText = CreationDate.ToString("g", CultureInfo.CurrentCulture);
        HasAttachments = message.HasAttachments;
        IsRead = message.IsRead;
    }

    internal PersonHubMessage Source { get; }

    public Guid Id => MailUniqueId;

    public Guid MailUniqueId { get; }

    public Guid AccountId { get; }

    public string AccountName { get; }

    /// <summary>The sender's name, or the address when there is no name.</summary>
    public string SenderName { get; }

    public bool IsFromPerson { get; }

    public string Subject { get; }

    public string PreviewText { get; }

    /// <summary>Local time.</summary>
    public DateTime CreationDate { get; }

    public string DateText { get; }

    public bool HasAttachments { get; }

    [ObservableProperty]
    public partial bool IsRead { get; set; }

    /// <summary>True when only the read state differs, so the row can be kept and updated.</summary>
    internal bool CanUpdateFrom(PersonHubMessage message)
        => Source with { IsRead = message.IsRead } == message;

    public override string ToString() => $"{SenderName}, {Subject}, {DateText}";
}
