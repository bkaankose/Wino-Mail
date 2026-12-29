#nullable enable
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Wino.Core.Domain.Models.SmartSearch;

namespace Wino.Mail.ViewModels.Data;

/// <summary>One row of "Which Anna do you mean?": a person, or everybody with that name when <see cref="Person"/> is null.</summary>
public sealed partial class SmartSearchPersonItem(SmartSearchPerson? person, string name, string detail, bool isChosen, IRelayCommand<SmartSearchPersonItem> choose)
{
    public SmartSearchPerson? Person { get; } = person;
    public string Name { get; } = name;
    public string Detail { get; } = detail;

    /// <summary>The address the picture belongs to, or empty for everybody.</summary>
    public string Address { get; } = person?.Addresses[0] ?? string.Empty;

    public bool IsEverybody => Person is null;
    public bool IsPerson => Person is not null;
    public bool IsChosen { get; } = isChosen;
    public string AutomationName => $"{Name}, {Detail}";

    /// <summary>Runs with this item as its parameter.</summary>
    public ICommand ChooseCommand { get; } = choose;
}
