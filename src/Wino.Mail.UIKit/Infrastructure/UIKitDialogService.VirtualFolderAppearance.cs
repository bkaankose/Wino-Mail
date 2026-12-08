using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Folders;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Views.Dialogs;
using Wino.Mail.UIKit.Views.Settings;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Infrastructure;

/// <summary>
/// The icon and colors of a virtual folder (Windows VirtualFolderAppearanceDialog) as a form sheet: the shared account
/// group icons (in at most two rows where the sheet is wide enough), then Text color and Background color, each with Theme default, the folder
/// color swatches, More… (the system color picker) and Reset. A caution line shows when the two colors are hard to read
/// together; saving stays allowed. The light and dark preview is pinned under the choices and stays in view while they scroll.
/// </summary>
public sealed partial class UIKitDialogService
{
    private const double MinimumAppearanceContrast = 4.5;

    public Task<VirtualFolderAppearance?> ShowVirtualFolderAppearanceDialogAsync(VirtualFolderAppearance current, string? previewName)
        => PresentAsync<VirtualFolderAppearance?>(async presenter =>
        {
            var icon = AccountGroupIcons.Normalize(current.Icon);
            string? text = Normalize(current.TextColorHex);
            string? background = Normalize(current.BackgroundColorHex);
            var name = string.IsNullOrWhiteSpace(previewName) ? Translator.VirtualFolders_Title : previewName!;
            var palette = FolderColorOption.CreateAll();

            var form = new FormSheet(Translator.VirtualFolderAppearance_Title, null, Translator.Buttons_Save) { PrefersLargeDetent = true };

            var light = new AppearancePreview(name, UIUserInterfaceStyle.Light, Translator.VirtualFolderAppearance_Light);
            var dark = new AppearancePreview(name, UIUserInterfaceStyle.Dark, Translator.VirtualFolderAppearance_Dark);
            var previews = WinoLayout.HStack(12, light, dark);
            previews.Distribution = UIStackViewDistribution.FillEqually;
            form.SetPinnedFooter(Translator.VirtualFolderAppearance_Preview, previews);

            ColorCard? textCard = null, backgroundCard = null;
            UILabel? caution = null;
            var icons = new AccountGroupDetailsPageViewController.ChoiceGrid(preferredRows: 2);
            WinoAccessibility.Label(icons, Translator.VirtualFolderAppearance_Icon);
            var all = AccountGroupIcons.All;
            foreach (var option in all)
            {
                var glyph = new WinoIconView(AccountGroupIcons.GetGlyph(option), 20) { Colorful = false, IsAccessibilityElement = false };
                WinoLayout.Size(glyph, 22, 22);
                var captured = option;
                icons.AddChoice(glyph, AccountGroupIcons.GetDisplayName(option), () => { icon = captured; Apply(); });
            }
            form.AddRow(Translator.VirtualFolderAppearance_Icon, icons);

            textCard = new ColorCard(Translator.VirtualFolderAppearance_TextColor, Translator.VirtualFolderAppearance_TextDefaultStatus,
                Translator.VirtualFolderAppearance_ResetTextColor, Translator.VirtualFolderAppearance_MoreTextColors,
                palette.Select(option => (option.TextColorHex, option.DisplayName)).ToList(),
                hex => { text = hex; Apply(); }, () => PickCustom(text, hex => { text = hex; Apply(); }));
            backgroundCard = new ColorCard(Translator.VirtualFolderAppearance_BackgroundColor, Translator.VirtualFolderAppearance_BackgroundDefaultStatus,
                Translator.VirtualFolderAppearance_ResetBackgroundColor, Translator.VirtualFolderAppearance_MoreBackgroundColors,
                palette.Select(option => (option.BackgroundColorHex, option.DisplayName)).ToList(),
                hex => { background = hex; Apply(); }, () => PickCustom(background, hex => { background = hex; Apply(); }));
            form.AddRow(Translator.VirtualFolderAppearance_TextColor, textCard);
            form.AddRow(Translator.VirtualFolderAppearance_BackgroundColor, backgroundCard);

            caution = WinoStyle.Label(Translator.VirtualFolderAppearance_LowContrast, WinoStyle.Description, WinoStyle.Caution, 0);
            form.AddFullWidth(caution);
            form.AddFullWidth(WinoStyle.Label(Translator.VirtualFolderAppearance_FixedColorsNote, WinoStyle.Description, WinoStyle.SecondaryText, 0));

            void Apply()
            {
                icons.SelectedIndex = Array.IndexOf(all, icon);
                var glyph = AccountGroupIcons.GetGlyph(icon);
                light.Update(glyph, text, background);
                dark.Update(glyph, text, background);
                textCard?.Update(text);
                backgroundCard?.Update(background);
                if (caution is not null) caution.Hidden = !(text is not null && background is not null && ContrastRatio(text, background) is { } ratio && ratio < MinimumAppearanceContrast);
            }

            void PickCustom(string? hex, Action<string> picked)
            {
                var picker = new UIColorPickerViewController { SupportsAlpha = false, Title = Translator.VirtualFolderAppearance_More };
                if (WinoStyle.FromHexString(hex) is { } color) picker.SelectedColor = color;
                var pickerDelegate = new CustomColorDelegate(picked);
                picker.Delegate = pickerDelegate;
                // The native side holds the delegate weakly; this field keeps it until the sheet closes.
                _customColorDelegate = pickerDelegate;
                form.Controller.PresentViewController(picker, true, null);
            }

            Apply();
#if DEBUG
            DebugAppearance = (
                value => { if (Enum.TryParse<AccountGroupIcon>(value, true, out var parsed)) { icon = parsed; Apply(); } },
                value => { text = Normalize(value); Apply(); },
                value => { background = Normalize(value); Apply(); },
                confirmed => form.Close(confirmed),
                () => $"icon={icon} text={text ?? "default"} background={background ?? "default"} caution={caution?.Hidden == false}");
            // "vf-sheet [icon NAME|text HEX|bg HEX|save|cancel]": acts on the open sheet as a tap would, then describes it.
            UIKitDebugBridge.Register("vf-sheet", async args =>
            {
                var result = "no sheet";
                await dispatcher.ExecuteOnUIThread(() =>
                {
                    if (DebugAppearance is not { } sheet) return;
                    switch (args.FirstOrDefault())
                    {
                        case "icon": sheet.Icon(args.ElementAtOrDefault(1) ?? string.Empty); break;
                        case "text": sheet.Text(args.ElementAtOrDefault(1) ?? "default"); break;
                        case "bg": sheet.Background(args.ElementAtOrDefault(1) ?? "default"); break;
                        case "save": sheet.Close(true); result = "saved"; return;
                        case "cancel": sheet.Close(false); result = "cancelled"; return;
                    }
                    result = sheet.Describe();
                });
                return result;
            });
#endif
            bool confirmed;
            try { confirmed = await form.PresentAsync(presenter); }
            finally
            {
                _customColorDelegate = null;
#if DEBUG
                DebugAppearance = null;
#endif
            }

            return confirmed ? new VirtualFolderAppearance(icon, text, background) : null;
        }, null);

    private static CustomColorDelegate? _customColorDelegate;

    private static string? Normalize(string? hex) => string.IsNullOrWhiteSpace(hex) || hex == "default" ? null : hex;

    private static string ToHex(UIColor color)
    {
        color.GetRGBA(out var red, out var green, out var blue, out _);
        static int Channel(nfloat value) => (int)Math.Round(Math.Clamp((double)value, 0, 1) * 255);
        return $"#{Channel(red):X2}{Channel(green):X2}{Channel(blue):X2}";
    }

    /// <summary>The WCAG contrast ratio of two colors; null when either cannot be read.</summary>
    private static double? ContrastRatio(string first, string second)
    {
        if (WinoStyle.FromHexString(first) is not { } a || WinoStyle.FromHexString(second) is not { } b) return null;
        static double Luminance(UIColor color)
        {
            color.GetRGBA(out var red, out var green, out var blue, out _);
            static double Linear(nfloat channel)
            {
                var value = Math.Clamp((double)channel, 0, 1);
                return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Linear(red) + 0.7152 * Linear(green) + 0.0722 * Linear(blue);
        }
        var (lighter, darker) = (Luminance(a), Luminance(b)) is var (x, y) && x > y ? (x, y) : (y, x);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private sealed class CustomColorDelegate(Action<string> picked) : UIColorPickerViewControllerDelegate
    {
        public override void DidFinish(UIColorPickerViewController viewController) => picked(ToHex(viewController.SelectedColor));
    }

    /// <summary>One preview card: the folder row (glyph and name, with its colors) drawn in a fixed light or dark appearance.</summary>
    private sealed class AppearancePreview : UIView
    {
        private readonly WinoIconView _glyph = new(WinoIconGlyph.Folder, 16) { Colorful = false };
        private readonly UILabel _name;
        private readonly WinoSurfaceView _chip = new() { CornerRadius = 4, TranslatesAutoresizingMaskIntoConstraints = false };

        public AppearancePreview(string name, UIUserInterfaceStyle style, string caption)
        {
            TranslatesAutoresizingMaskIntoConstraints = false;
            OverrideUserInterfaceStyle = style;
            BackgroundColor = UIColor.SecondarySystemGroupedBackground;
            Layer.CornerRadius = 10;
            Layer.BorderWidth = 1;
            Layer.BorderColor = UIColor.Separator.CGColor;
            _name = WinoStyle.Label(name, WinoStyle.Body);
            WinoLayout.Size(_glyph, 20, 20);
            WinoLayout.Fill(_name, _chip, 2, 6, 2, 6);
            var row = WinoLayout.HStack(8, _glyph, _chip, WinoLayout.Spacer());
            var label = WinoStyle.Label(caption, WinoStyle.Caption, WinoStyle.SecondaryText);
            var column = WinoLayout.VStack(6, label, row);
            column.Alignment = UIStackViewAlignment.Fill;
            WinoLayout.Fill(column, this, 10, 12, 12, 12);
            IsAccessibilityElement = true;
            AccessibilityLabel = $"{caption}, {name}";
        }

        public void Update(WinoIconGlyph glyph, string? text, string? background)
        {
            _glyph.Icon = glyph;
            var textColor = WinoStyle.FromHexString(text);
            _glyph.Tint = textColor ?? WinoStyle.PrimaryText;
            _name.TextColor = textColor ?? WinoStyle.PrimaryText;
            _chip.Fill = WinoStyle.FromHexString(background) ?? UIColor.Clear;
        }
    }

    /// <summary>A color card: the status line, Theme default and the swatches, then Reset and More….</summary>
    private sealed class ColorCard : UIStackView
    {
        private readonly UILabel _status;
        private readonly string _defaultStatus;
        private readonly List<string?> _values = [];
        private readonly AccountGroupDetailsPageViewController.ChoiceGrid _grid = new();
        private readonly UIButton _reset;

        public ColorCard(string title, string defaultStatus, string resetTitle, string moreTitle, IReadOnlyList<(string Hex, string Name)> swatches,
            Action<string?> chosen, Action more)
        {
            Axis = UILayoutConstraintAxis.Vertical;
            Spacing = 8;
            Alignment = UIStackViewAlignment.Fill;
            TranslatesAutoresizingMaskIntoConstraints = false;
            _defaultStatus = defaultStatus;
            _status = WinoStyle.Label(defaultStatus, WinoStyle.Description, WinoStyle.SecondaryText, 0);
            WinoAccessibility.Label(_grid, title);

            _values.Add(null);
            _grid.AddChoice(Swatch(null), Translator.VirtualFolderAppearance_ThemeDefault, () => chosen(null));
            foreach (var (hex, name) in swatches)
            {
                _values.Add(hex);
                _grid.AddChoice(Swatch(hex), name, () => chosen(hex));
            }

            _reset = SettingsBinder.CreateButton(Translator.Buttons_Reset);
            WinoAccessibility.Label(_reset, resetTitle);
            _reset.PrimaryActionTriggered += (_, _) => chosen(null);
            var moreButton = SettingsBinder.CreateButton(Translator.VirtualFolderAppearance_More);
            WinoAccessibility.Label(moreButton, moreTitle);
            moreButton.PrimaryActionTriggered += (_, _) => more();
            var buttons = WinoLayout.HStack(8, _reset, moreButton, WinoLayout.Spacer());

            AddArrangedSubview(_status);
            AddArrangedSubview(_grid);
            AddArrangedSubview(buttons);
        }

        public void Update(string? hex)
        {
            var index = _values.FindIndex(value => string.Equals(value, hex, StringComparison.OrdinalIgnoreCase));
            _grid.SelectedIndex = index;
            _status.Text = hex is null ? _defaultStatus : string.Format(Translator.VirtualFolderAppearance_CustomStatus, hex);
            _reset.Enabled = hex is not null;
        }

        /// <summary>A 26pt color circle; Theme default is an outlined circle with a slash.</summary>
        private static UIView Swatch(string? hex)
        {
            var circle = new UIView { TranslatesAutoresizingMaskIntoConstraints = false, IsAccessibilityElement = false, UserInteractionEnabled = false };
            WinoLayout.Size(circle, 26, 26);
            circle.Layer.CornerRadius = 13;
            circle.Layer.BorderWidth = 1;
            circle.Layer.BorderColor = UIColor.Separator.CGColor;
            circle.ClipsToBounds = true;
            if (WinoStyle.FromHexString(hex) is { } color)
            {
                circle.BackgroundColor = color;
                return circle;
            }
            circle.BackgroundColor = UIColor.SystemBackground;
            var slash = new UIView { BackgroundColor = UIColor.SecondaryLabel, UserInteractionEnabled = false, Frame = new CoreGraphics.CGRect(-4, 12, 34, 1.5) };
            slash.Transform = CoreGraphics.CGAffineTransform.MakeRotation((nfloat)(-Math.PI / 4));
            circle.AddSubview(slash);
            return circle;
        }
    }

#if DEBUG
    /// <summary>The open icon and colors sheet (bridge command <c>vf-appearance</c>).</summary>
    internal static (Action<string> Icon, Action<string> Text, Action<string> Background, Action<bool> Close, Func<string> Describe)? DebugAppearance { get; private set; }
#endif
}
