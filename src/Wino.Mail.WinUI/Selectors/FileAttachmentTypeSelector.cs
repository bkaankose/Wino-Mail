using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain.Enums;

namespace Wino.Mail.WinUI.Selectors;

public partial class FileAttachmentTypeSelector : DataTemplateSelector
{
    public DataTemplate None { get; set; } = null!;
    public DataTemplate Executable { get; set; } = null!;
    public DataTemplate Image { get; set; } = null!;
    public DataTemplate Audio { get; set; } = null!;
    public DataTemplate Video { get; set; } = null!;
    public DataTemplate PDF { get; set; } = null!;
    public DataTemplate HTML { get; set; } = null!;
    public DataTemplate RarArchive { get; set; } = null!;
    public DataTemplate Archive { get; set; } = null!;
    public DataTemplate Other { get; set; } = null!;
    public DataTemplate Document { get; set; } = null!;
    public DataTemplate Spreadsheet { get; set; } = null!;
    public DataTemplate Presentation { get; set; } = null!;
    public DataTemplate Text { get; set; } = null!;
    public DataTemplate Csv { get; set; } = null!;
    public DataTemplate Code { get; set; } = null!;
    public DataTemplate Data { get; set; } = null!;
    public DataTemplate Markdown { get; set; } = null!;
    public DataTemplate Calendar { get; set; } = null!;
    public DataTemplate Contact { get; set; } = null!;
    public DataTemplate Email { get; set; } = null!;
    public DataTemplate Font { get; set; } = null!;
    public DataTemplate Database { get; set; } = null!;
    public DataTemplate Book { get; set; } = null!;
    public DataTemplate Certificate { get; set; } = null!;
    public DataTemplate Design { get; set; } = null!;
    public DataTemplate DiskImage { get; set; } = null!;

    protected override DataTemplate SelectTemplateCore(object item, DependencyObject container)
    {
        if (item == null)
            return None;

        return (MailAttachmentType)item switch
        {
            MailAttachmentType.None => None,
            MailAttachmentType.Executable => Executable,
            MailAttachmentType.Image => Image,
            MailAttachmentType.Audio => Audio,
            MailAttachmentType.Video => Video,
            MailAttachmentType.PDF => PDF,
            MailAttachmentType.HTML => HTML,
            MailAttachmentType.RarArchive => RarArchive,
            MailAttachmentType.Archive => Archive,
            MailAttachmentType.Document => Document,
            MailAttachmentType.Spreadsheet => Spreadsheet,
            MailAttachmentType.Presentation => Presentation,
            MailAttachmentType.Text => Text,
            MailAttachmentType.Csv => Csv,
            MailAttachmentType.Code => Code,
            MailAttachmentType.Data => Data,
            MailAttachmentType.Markdown => Markdown,
            MailAttachmentType.Calendar => Calendar,
            MailAttachmentType.Contact => Contact,
            MailAttachmentType.Email => Email,
            MailAttachmentType.Font => Font,
            MailAttachmentType.Database => Database,
            MailAttachmentType.Book => Book,
            MailAttachmentType.Certificate => Certificate,
            MailAttachmentType.Design => Design,
            MailAttachmentType.DiskImage => DiskImage,
            _ => Other
        };
    }
}
