using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Linux.Views.Calendar;

namespace Wino.Mail.Linux.Infrastructure;

internal static partial class LinuxViewModelRegistration
{
    static partial void RegisterCalendar(IServiceCollection services)
    {
        CalendarSidebarEntryPoints.Register();
        services.AddSingleton<LinuxHtmlPrintPresenter>();
        services.AddSingleton<IHtmlPrintPresenter>(static provider => provider.GetRequiredService<LinuxHtmlPrintPresenter>());
    }
}
