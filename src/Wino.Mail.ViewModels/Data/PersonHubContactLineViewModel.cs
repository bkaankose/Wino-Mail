#nullable enable
using Wino.Core.Domain;

namespace Wino.Mail.ViewModels.Data;

/// <summary>An email address, phone number or postal address in the person hub's contact block.</summary>
public sealed class PersonHubContactLineViewModel
{
    public PersonHubContactLineViewModel(PersonHubContactLineKind kind, string label, string value)
    {
        Kind = kind;
        Label = label ?? string.Empty;
        Value = value ?? string.Empty;
        Id = $"{kind}:{Value}";
        CopyActionText = string.Format(Translator.PersonHub_CopyValue, Value);
    }

    /// <summary>Kind and value; the reconcile key.</summary>
    public string Id { get; }

    public PersonHubContactLineKind Kind { get; }

    /// <summary>The address's own label, or the phone or postal kind; may be empty.</summary>
    public string Label { get; }

    /// <summary>What Copy puts on the clipboard. A postal address is one comma-separated line.</summary>
    public string Value { get; }

    public string CopyActionText { get; }

    public override string ToString() => string.IsNullOrEmpty(Label) ? Value : $"{Label}, {Value}";
}
