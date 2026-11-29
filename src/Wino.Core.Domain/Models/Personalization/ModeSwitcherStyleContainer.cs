using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Personalization;

public class ModeSwitcherStyleContainer
{
    public ModeSwitcherStyleContainer(ModeSwitcherStyle style, string title)
    {
        Style = style;
        Title = title;
    }

    public ModeSwitcherStyle Style { get; }
    public string Title { get; }
}
