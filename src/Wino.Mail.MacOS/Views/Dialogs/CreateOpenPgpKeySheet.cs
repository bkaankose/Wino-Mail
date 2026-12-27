using AppKit;
using Wino.Core.Domain;
using Wino.Mail.MacOS.Views.Account;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Dialogs;

/// <summary>Asks which of the user's addresses gets a new OpenPGP key (Windows CreateOpenPgpKeyDialog).</summary>
internal sealed class CreateOpenPgpKeySheet : WinoAccountSheet<string>
{
    private readonly IReadOnlyList<string> _addresses;
    private readonly NSPopUpButton _address = new() { TranslatesAutoresizingMaskIntoConstraints = false };

    public CreateOpenPgpKeySheet(IReadOnlyList<string> addresses) : base(480)
    {
        _addresses = addresses;
        Sheet.Title = Translator.SecurityItems_CreateKey_Title;

        var heading = WinoStyle.Label(Translator.SecurityItems_CreateKey_Title, WinoStyle.Heading, WinoStyle.PrimaryText, 0);
        var text = WinoStyle.Label(Translator.SecurityItems_CreateKey_Message, WinoStyle.Body, WinoStyle.SecondaryText, 0);
        text.PreferredMaxLayoutWidth = 432;
        var header = WinoLayout.VStack(8, heading, text);
        text.WidthAnchor.ConstraintEqualTo(header.WidthAnchor).Active = true;
        AddRow(header);

        foreach (var address in addresses) _address.Menu!.AddItem(new NSMenuItem(address));
        _address.SelectItem(0);
        WinoAccessibility.Label(_address, Translator.SecurityItems_Address);
        var field = WinoLayout.VStack(5, WinoStyle.Label(Translator.SecurityItems_Address, NSFont.SystemFontOfSize(12), WinoStyle.PrimaryText), _address);
        _address.WidthAnchor.ConstraintEqualTo(field.WidthAnchor).Active = true;
        AddRow(field);

        Secondary.Title = Translator.Buttons_Cancel;
        Primary.Title = Translator.SecurityItems_CreateKey;
    }

    protected override NSView? InitialResponder => _address;

    protected override Task PrimaryAsync()
    {
        var index = (int)_address.IndexOfSelectedItem;
        Finish(index >= 0 && index < _addresses.Count ? _addresses[index] : null);
        return Task.CompletedTask;
    }
}
