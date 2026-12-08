using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Rendering;

namespace Wino.Mail.Linux.Rendering;

/// <summary>Makes the engine editors of the composer, the signature and template editors and event notes. Main thread.</summary>
internal sealed class LinuxEngineEditorFactory(IDispatcher dispatcher, MailEngineHost engineHost, IServiceProvider services)
{
    public IDispatcher Dispatcher => dispatcher;

    public LinuxEngineEditor Create(string accessibleLabel)
        => new(dispatcher, engineHost, services.GetRequiredService<IMailDialogService>(), accessibleLabel);
}
