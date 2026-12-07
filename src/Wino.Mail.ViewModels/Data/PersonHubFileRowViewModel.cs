#nullable enable
using System;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain.Models.PersonHub;
using Wino.Core.Extensions;
using Wino.Mail.ViewModels.Common.Attachments;

namespace Wino.Mail.ViewModels.Data;

/// <summary>An indexed attachment in the person hub. Its content is produced only when it is opened or saved.</summary>
public sealed partial class PersonHubFileRowViewModel : AttachmentViewModelBase
{
    public PersonHubFileRowViewModel(PersonHubFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        Source = file;
        AttachmentId = file.AttachmentId;
        AccountId = file.AccountId;
        FileId = file.FileId;
        PartIndex = file.PartIndex;
        MailUniqueId = file.MailUniqueId;
        FileName = file.FileName ?? string.Empty;
        ReadableSize = file.Size.GetBytesReadable();
        AccountName = file.AccountName ?? string.Empty;
        MailSubject = file.MailSubject ?? string.Empty;
        MailDate = file.MailDateUtc.ToLocalTime();
        DateText = MailDate.ToString("g", CultureInfo.CurrentCulture);
    }

    internal PersonHubFile Source { get; }

    public Guid Id => AttachmentId;

    public Guid AttachmentId { get; }

    public Guid AccountId { get; }

    public Guid FileId { get; }

    public int PartIndex { get; }

    public Guid MailUniqueId { get; }

    public override string FileName { get; }

    public override string ReadableSize { get; }

    public string AccountName { get; }

    public string MailSubject { get; }

    /// <summary>Local time.</summary>
    public DateTime MailDate { get; }

    public string DateText { get; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    public override string ToString() => FileName;
}
