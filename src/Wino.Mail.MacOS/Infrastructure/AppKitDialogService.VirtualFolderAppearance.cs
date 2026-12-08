using AppKit;
using CoreGraphics;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Folders;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.MacOS.Views.Settings;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>
/// "Icon and colors" of a virtual folder (Windows VirtualFolderAppearanceDialog): the account group icons in two rows,
/// and the text and background colours from the folder colour palette, each with its status line and Reset. Only these
/// choices scroll; the preview stays in view below them. A caution appears when both colours are set and read poorly
/// together; saving stays allowed.
/// </summary>
public sealed partial class AppKitDialogService
{
    // Twelve 40pt icon tiles with 6pt gaps: the 24 icons fit in two rows.
    private const double AppearanceWidth = 546;
    private const double AppearanceChoicesMaxHeight = 360;

    private sealed class AppearanceChoicesView : NSView
    {
        public override bool IsFlipped => true;
    }

    public async Task<VirtualFolderAppearance?> ShowVirtualFolderAppearanceDialogAsync(VirtualFolderAppearance current, string? previewName)
    {
        var icon = current.Icon;
        var textHex = current.TextColorHex;
        var backgroundHex = current.BackgroundColorHex;
        var palette = FolderColorOption.CreateAll();

        // Preview: the chip and the name as the pane draws them.
        var (chip, chipIcon) = VirtualFolderPresentation.Chip(AccountGroupIcons.GetGlyph(icon), textHex, backgroundHex, 28, 15);
        var name = WinoStyle.Label(string.IsNullOrWhiteSpace(previewName) ? Translator.VirtualFolders_Title : previewName, WinoStyle.Body, WinoStyle.PrimaryText);
        var nameChip = new WinoSurfaceView { CornerRadius = 4, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(name, nameChip, 2, 6, 2, 6);
        var previewLabel = WinoStyle.Label(Translator.VirtualFolderAppearance_Preview, WinoStyle.Caption, WinoStyle.SecondaryText);
        var preview = WinoLayout.HStack(WinoStyle.Space2, chip, nameChip, WinoLayout.Spacer(), previewLabel);
        preview.Alignment = NSLayoutAttribute.CenterY;

        // Icons.
        var grid = new AccountGroupDetailsPageViewController.ChoiceGrid();
        WinoAccessibility.Label(grid, Translator.VirtualFolderAppearance_Icon);
        var icons = AccountGroupIcons.All;

        // Colours.
        var textStatus = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText);
        var backgroundStatus = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText);
        var textReset = SettingsBinder.CreateButton(Translator.Buttons_Reset);
        WinoAccessibility.Label(textReset, Translator.VirtualFolderAppearance_ResetTextColor);
        var backgroundReset = SettingsBinder.CreateButton(Translator.Buttons_Reset);
        WinoAccessibility.Label(backgroundReset, Translator.VirtualFolderAppearance_ResetBackgroundColor);
        var textSwatches = new WinoColorSwatchPicker();
        textSwatches.SetColors(palette.Select(option => (option.TextColorHex, option.DisplayName)).ToList());
        WinoAccessibility.Label(textSwatches, Translator.VirtualFolderAppearance_TextColor);
        var backgroundSwatches = new WinoColorSwatchPicker();
        backgroundSwatches.SetColors(palette.Select(option => (option.BackgroundColorHex, option.DisplayName)).ToList());
        WinoAccessibility.Label(backgroundSwatches, Translator.VirtualFolderAppearance_BackgroundColor);
        var caution = WinoStyle.Label(Translator.VirtualFolderAppearance_LowContrast, WinoStyle.Caption, WinoStyle.Caution, 0);
        var note = WinoStyle.Label(Translator.VirtualFolderAppearance_FixedColorsNote, WinoStyle.Caption, WinoStyle.SecondaryText, 0);

        Action? resizeChoices = null;

        void Refresh()
        {
            var glyph = AccountGroupIcons.GetGlyph(icon);
            VirtualFolderPresentation.Apply(chip, chipIcon, glyph, textHex, backgroundHex);
            name.TextColor = WinoStyle.FromHexString(textHex) ?? WinoStyle.PrimaryText;
            nameChip.Fill = WinoStyle.FromHexString(backgroundHex);
            grid.SelectedIndex = Array.IndexOf(icons, icon);
            textSwatches.SelectedHex = palette.FirstOrDefault(option => string.Equals(option.TextColorHex, textHex, StringComparison.OrdinalIgnoreCase))?.TextColorHex;
            backgroundSwatches.SelectedHex = palette.FirstOrDefault(option => string.Equals(option.BackgroundColorHex, backgroundHex, StringComparison.OrdinalIgnoreCase))?.BackgroundColorHex;
            textStatus.StringValue = string.IsNullOrWhiteSpace(textHex)
                ? Translator.VirtualFolderAppearance_TextDefaultStatus
                : string.Format(Translator.VirtualFolderAppearance_CustomStatus, ColorName(palette, textHex, text: true));
            backgroundStatus.StringValue = string.IsNullOrWhiteSpace(backgroundHex)
                ? Translator.VirtualFolderAppearance_BackgroundDefaultStatus
                : string.Format(Translator.VirtualFolderAppearance_CustomStatus, ColorName(palette, backgroundHex, text: false));
            textReset.Enabled = !string.IsNullOrWhiteSpace(textHex);
            backgroundReset.Enabled = !string.IsNullOrWhiteSpace(backgroundHex);
            caution.Hidden = !IsLowContrast(textHex, backgroundHex);
            resizeChoices?.Invoke();
        }

        foreach (var value in icons)
        {
            var choice = new WinoIconView(AccountGroupIcons.GetGlyph(value), 20) { Colorful = false };
            choice.AccessibilityElement = false;
            var picked = value;
            grid.AddChoice(choice, AccountGroupIcons.GetDisplayName(value), () => { icon = picked; Refresh(); });
        }
        textSwatches.SelectionChanged += (_, hex) => { textHex = hex; Refresh(); };
        backgroundSwatches.SelectionChanged += (_, hex) => { backgroundHex = hex; Refresh(); };
        textReset.Activated += (_, _) => { textHex = null; Refresh(); };
        backgroundReset.Activated += (_, _) => { backgroundHex = null; Refresh(); };
        Refresh();

        NSView Header(string title, NSTextField status, NSButton reset)
        {
            var label = WinoStyle.Label(title, WinoStyle.BodyStrong, WinoStyle.PrimaryText);
            var text = WinoLayout.VStack(1, label, status);
            text.Alignment = NSLayoutAttribute.Leading;
            var row = WinoLayout.HStack(WinoStyle.Space2, text, WinoLayout.Spacer(), reset);
            row.Alignment = NSLayoutAttribute.CenterY;
            return row;
        }

        var iconLabel = WinoStyle.Label(Translator.VirtualFolderAppearance_Icon, WinoStyle.BodyStrong, WinoStyle.PrimaryText);
        var stack = WinoLayout.VStack(WinoStyle.Space2,
            iconLabel, grid,
            Header(Translator.VirtualFolderAppearance_TextColor, textStatus, textReset), textSwatches,
            Header(Translator.VirtualFolderAppearance_BackgroundColor, backgroundStatus, backgroundReset), backgroundSwatches,
            caution, note);
        stack.Alignment = NSLayoutAttribute.Leading;
        stack.SetCustomSpacing(14, grid);
        stack.SetCustomSpacing(14, textSwatches);
        foreach (var view in stack.ArrangedSubviews) view.WidthAnchor.ConstraintEqualTo((nfloat)AppearanceWidth).Active = true;

        // The choices scroll inside a document view sized to their height.
        var document = new AppearanceChoicesView { TranslatesAutoresizingMaskIntoConstraints = true };
        document.AddSubview(stack);
        stack.TranslatesAutoresizingMaskIntoConstraints = false;
        NSLayoutConstraint.ActivateConstraints(
        [
            stack.TopAnchor.ConstraintEqualTo(document.TopAnchor),
            stack.LeadingAnchor.ConstraintEqualTo(document.LeadingAnchor)
        ]);
        grid.SetFrameSize(new CGSize(AppearanceWidth, 100));
        grid.Layout();
        // The visible height leaves room for the low-contrast caution, so it can appear without hiding the note.
        var cautionHidden = caution.Hidden;
        caution.Hidden = false;
        stack.LayoutSubtreeIfNeeded();
        var visibleHeight = Math.Min((double)stack.FittingSize.Height, AppearanceChoicesMaxHeight);
        caution.Hidden = cautionHidden;
        stack.LayoutSubtreeIfNeeded();
        var choicesHeight = (double)stack.FittingSize.Height;
        document.Frame = new CGRect(0, 0, AppearanceWidth, choicesHeight);
        var scroll = new NSScrollView(new CGRect(0, 0, AppearanceWidth, visibleHeight))
        {
            DocumentView = document,
            HasVerticalScroller = choicesHeight > visibleHeight,
            AutohidesScrollers = true,
            DrawsBackground = false,
            BorderType = NSBorderType.NoBorder,
            TranslatesAutoresizingMaskIntoConstraints = true
        };

        // The preview row sits under a separator at the bottom and never scrolls.
        var separator = new NSBox(new CGRect(0, 0, AppearanceWidth, 1)) { BoxType = NSBoxType.NSBoxSeparator };
        preview.TranslatesAutoresizingMaskIntoConstraints = false;
        preview.WidthAnchor.ConstraintEqualTo((nfloat)AppearanceWidth).Active = true;
        preview.LayoutSubtreeIfNeeded();
        var previewHeight = Math.Max(32, (double)preview.FittingSize.Height);
        const double gap = 12;

        var totalHeight = visibleHeight + gap + 1 + gap + previewHeight;
        var accessory = new NSView(new CGRect(0, 0, AppearanceWidth, totalHeight)) { TranslatesAutoresizingMaskIntoConstraints = true };
        accessory.AddSubview(scroll);
        accessory.AddSubview(separator);
        accessory.AddSubview(preview);
        // Unflipped accessory: the preview at the bottom, the separator above it, the choices on top.
        NSLayoutConstraint.ActivateConstraints(
        [
            preview.LeadingAnchor.ConstraintEqualTo(accessory.LeadingAnchor),
            preview.BottomAnchor.ConstraintEqualTo(accessory.BottomAnchor),
            preview.HeightAnchor.ConstraintEqualTo((nfloat)previewHeight)
        ]);
        separator.Frame = new CGRect(0, previewHeight + gap, AppearanceWidth, 1);
        scroll.Frame = new CGRect(0, previewHeight + gap + 1 + gap, AppearanceWidth, visibleHeight);
        scroll.ContentView.ScrollToPoint(new CGPoint(0, 0));
        scroll.ReflectScrolledClipView(scroll.ContentView);
        // The caution comes and goes with the colours: the scrolled document follows the choices' height.
        resizeChoices = () =>
        {
            stack.LayoutSubtreeIfNeeded();
            var height = (double)stack.FittingSize.Height;
            if (Math.Abs(height - (double)document.Frame.Height) < 0.5) return;
            document.SetFrameSize(new CGSize(AppearanceWidth, height));
            scroll.HasVerticalScroller = height > visibleHeight;
        };

        var response = await AlertAsync(Translator.VirtualFolderAppearance_Title, string.Empty, [Translator.Buttons_Save, Translator.Buttons_Cancel], accessory
#if DEBUG
            , configure: alert => DebugAppearance = (value => { icon = value; Refresh(); }, hex => { textHex = hex; Refresh(); }, hex => { backgroundHex = hex; Refresh(); },
                () => alert.Window.SheetParent?.EndSheet(alert.Window, (NSModalResponse)(long)1000))
#endif
            );
#if DEBUG
        DebugAppearance = null;
#endif
        return response == 0 ? new VirtualFolderAppearance(icon, textHex, backgroundHex) : null;
    }

    private static string ColorName(FolderColorOption[] palette, string hex, bool text)
        => palette.FirstOrDefault(option => string.Equals(text ? option.TextColorHex : option.BackgroundColorHex, hex, StringComparison.OrdinalIgnoreCase))?.DisplayName ?? hex;

    /// <summary>WCAG contrast under 4.5:1 between two set colours.</summary>
    private static bool IsLowContrast(string? textHex, string? backgroundHex)
    {
        if (Luminance(textHex) is not { } text || Luminance(backgroundHex) is not { } background) return false;
        var (light, dark) = text > background ? (text, background) : (background, text);
        return (light + 0.05) / (dark + 0.05) < 4.5;
    }

    private static double? Luminance(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        var value = hex.TrimStart('#');
        if (value.Length == 8) value = value[2..];
        if (value.Length != 6 || !int.TryParse(value, System.Globalization.NumberStyles.HexNumber, null, out var rgb)) return null;
        static double Channel(int c) { var s = c / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * Channel((rgb >> 16) & 0xFF) + 0.7152 * Channel((rgb >> 8) & 0xFF) + 0.0722 * Channel(rgb & 0xFF);
    }

#if DEBUG
    private static (Action<AccountGroupIcon> Icon, Action<string?> Text, Action<string?> Background, Action Save)? DebugAppearance;

    /// <summary>"vf-appearance icon NAME | text HEX|reset | background HEX|reset | save" drives the open Icon and colors sheet.</summary>
    internal static void RegisterVirtualFolderAppearanceDebugCommand() => MacDebugBridge.Register("vf-appearance", args =>
    {
        if (DebugAppearance is not { } open) return Task.FromResult("no appearance sheet");
        if (args.Length == 0) return Task.FromResult("usage: vf-appearance icon NAME | text HEX|reset | background HEX|reset | save");
        string? Hex() => args.Length > 1 && args[1] != "reset" ? args[1] : null;
        switch (args[0])
        {
            case "icon" when args.Length > 1 && Enum.TryParse<AccountGroupIcon>(args[1], true, out var value): open.Icon(value); break;
            case "text": open.Text(Hex()); break;
            case "background": open.Background(Hex()); break;
            case "save": open.Save(); break;
            default: return Task.FromResult("unknown");
        }
        return Task.FromResult("ok " + string.Join(' ', args));
    });
#endif
}
