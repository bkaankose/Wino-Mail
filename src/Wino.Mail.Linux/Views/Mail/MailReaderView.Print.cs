using Wino.Core.Domain;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels.Collections;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Linux;
using Wino.Tuval.Print;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>Print and PDF export of the message as the reader shows it, through a presenter bound to this reader's mail view.</summary>
internal sealed partial class MailReaderView
{
    partial void InitializePrint()
    {
        var self = new WeakReference<MailReaderView>(this);
        ViewModel.PrintPresenter = new LinuxMailPrintPresenter(EngineHost,
            () => self.TryGetTarget(out var view) && !view.IsReleased ? view._mailView.Widget : null,
            () => self.TryGetTarget(out var view) && !view.IsReleased && view._reader?.HasMessage == true ? view._mailView.Reader : null,
            () => self.TryGetTarget(out var view) ? view.CreatePrintHeader() : new PrintHeader(null, null, null, null, null),
            Dispatcher);
        Bindings.Own(new ActionDisposable(() => ViewModel.PrintPresenter = null));
    }

    private PrintHeader CreatePrintHeader()
        => new(string.IsNullOrWhiteSpace(ViewModel.Subject) ? Translator.MailItemNoSubject : ViewModel.Subject, FormatSender(),
            FormatPrintRecipients(ViewModel.ToItems), FormatPrintRecipients(ViewModel.CcItems),
            MailRowPresentation.FormatReaderDate(ViewModel.CreationDate, ViewModel.PreferencesService.MailTimeFormatPreference));

    private static string FormatPrintRecipients(IEnumerable<AccountContactViewModel> recipients)
        => string.Join("; ", recipients.Select(static recipient =>
            string.IsNullOrWhiteSpace(recipient.Name) || string.Equals(recipient.Name, recipient.Address, StringComparison.OrdinalIgnoreCase)
                ? recipient.Address
                : $"{recipient.Name} <{recipient.Address}>"));
}
