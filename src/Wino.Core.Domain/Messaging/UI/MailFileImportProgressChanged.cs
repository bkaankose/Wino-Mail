using Wino.Core.Domain.Models.MailFileImport;

namespace Wino.Core.Domain.Messaging.UI;

public record MailFileImportProgressChanged(MailFileImportProgress Progress) : UIMessageBase<MailFileImportProgressChanged>;
