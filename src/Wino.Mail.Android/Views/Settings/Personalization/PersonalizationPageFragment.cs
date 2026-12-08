using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Personalization;
using Wino.Mail.Android.Infrastructure;
using Wino.Presentation.Android;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.Android.Views.Settings.Personalization;

/// <summary>
/// Personalization (Windows PersonalizationPage, iOS PersonalizationPageViewController): the accent (the Windows palette
/// or the system accent), light, dark or system appearance, the icon style, the Wino theme gallery entry with the current
/// theme, the wallpaper backdrop switch and the account menu options. Android has no window material, so the Windows
/// backdrop material card is absent.
/// </summary>
/// <remarks>
/// As on iOS and the Mac, the shared ViewModel's navigation work drives the Windows pickers, so the route does not run
/// OnNavigatedTo: this page reads and writes the theme service through <see cref="AndroidAppearanceModel"/> and keeps the
/// ViewModel for preferences and commands.
/// </remarks>
public sealed class PersonalizationPageFragment : SettingsPageFragment<PersonalizationPageViewModel>
{
    protected override void BuildPage()
    {
        var vm = VM;
        var p = vm.PreferencesService;
        if (MainApplication.Services?.GetService<AndroidThemeService>() is not { } themes) return;
        var appearance = Bindings.Own(new AndroidAppearanceModel(themes));

        var swatches = new AccentSwatchRow(Ctx, AppearanceSettingsModel.AccentPalette);
        Bind.Bind(appearance, nameof(AndroidAppearanceModel.AccentHex), s => s.AccentHex, hex => swatches.SelectedHex = hex);
        swatches.Picked += (_, hex) => appearance.AccentHex = hex;
        Bind.Enabled(swatches, appearance, nameof(AndroidAppearanceModel.UseSystemAccent), s => !s.UseSystemAccent);

        // The accent page: the palette (disabled while the system accent is used), then the system accent switch.
        var accent = Expander(Translator.Mobile_Personalization_AccentColor, null, WinoIconGlyph.Color, null,
            swatches,
            Card(Translator.SettingsAccentColor_UseSystemAccentColor, null, WinoIconGlyph.None,
                Bind.Switch(appearance, nameof(AndroidAppearanceModel.UseSystemAccent), s => s.UseSystemAccent, (s, v) => s.UseSystemAccent = v,
                    Translator.SettingsAccentColor_UseSystemAccentColor)));
        accent.OpensPage = true;
        Bind.Bind(appearance, nameof(AndroidAppearanceModel.AccentHex), s => s.AccentHex, hex => accent.HeaderCard.Description = hex);

        // Element theme: the segmented control is the row (no title; the segments say it).
        var themeSegments = Bind.Segmented(appearance, [Translator.Android_Appearance_System, Translator.Android_Appearance_Light, Translator.Android_Appearance_Dark],
            nameof(AndroidAppearanceModel.ThemeIndex), s => s.ThemeIndex, (s, v) => s.ThemeIndex = v);

        var iconStyle = Card(Translator.SettingsIconStyle_Title, null, WinoIconGlyph.IconStyle,
            Bind.PopUp(p, vm.IconStyles.Select(style => style.Title).ToList(), nameof(p.IconStyle),
                s => vm.IconStyles.FindIndex(style => style.IconStyle == s.IconStyle),
                (s, v) => { if (v >= 0 && v < vm.IconStyles.Count) s.IconStyle = vm.IconStyles[v].IconStyle; }));

        AddGroup(Translator.Mobile_Personalization_Appearance, themeSegments, accent, iconStyle);

        // Wino themes: one entry point into the theme gallery; the current theme is the row's value.
        var currentName = Caption(string.Empty);
        async void Refresh()
        {
            try
            {
                var all = await themes.GetAvailableThemesAsync();
                var currentId = themes.CurrentApplicationThemeId ?? WinoThemeCatalog.DefaultThemeId;
                var current = all.FirstOrDefault(theme => theme.Id == currentId) ?? all.FirstOrDefault();
                await Dispatcher.ExecuteOnUIThread(() =>
                {
                    if (Bindings.IsDisposed) return;
                    currentName.Text = current?.ThemeName ?? string.Empty;
                });
            }
            catch (Exception exception) { ReportError(exception); }
        }
        Refresh();
        var themeGroup = AddGroup(Translator.Mobile_Personalization_Theme, NavigationCard(Translator.ApplicationThemeGallery_Title, null, WinoIconGlyph.PaintBrush,
            () => vm.NavigateApplicationThemesCommand.Execute(null), currentName),
            Card(Translator.Mobile_Personalization_ThemeBackdrop, null, WinoIconGlyph.Image,
                Bind.Switch(appearance, nameof(AndroidAppearanceModel.IsBackdropEnabled), s => s.IsBackdropEnabled, (s, v) => s.IsBackdropEnabled = v,
                    Translator.Mobile_Personalization_ThemeBackdrop)));
        themeGroup.Footer = Translator.Mobile_Personalization_ThemeFooter;

        // App modes (Windows PersonalizationPage): the modes the bottom bar, rail or switcher card offers; a mode no account provides stays off.
        var modes = Expander(Translator.SettingsPersonalization_AppModes_Title, null, WinoIconGlyph.Grid, null,
            vm.AppModeOptions.Select(AppModeCard).ToArray());
        modes.OpensPage = true;
        modes.Footer = Translator.Mobile_AppModes_Footer;
        // The options load after the page is built (ActivateAppModeOptionsAsync): the count follows each option.
        void RefreshModesCount() => modes.HeaderCard.Description = string.Format(System.Globalization.CultureInfo.CurrentCulture, Translator.Mobile_Personalization_ModesCount,
            vm.AppModeOptions.Count(option => option.IsShown), vm.AppModeOptions.Count);
        foreach (var option in vm.AppModeOptions)
            Bind.Bind(option, nameof(option.IsShown), s => s.IsShown, _ => RefreshModesCount());
        RefreshModesCount();
        AddGroup(Translator.Mobile_Personalization_Navigation, modes,
            Card(Translator.SettingsModeSwitcherStyle_Title, null, WinoIconGlyph.ToggleLeft,
                Bind.PopUp(p, vm.ModeSwitcherStyles.Select(style => style.Title).ToList(), nameof(p.ModeSwitcherStyle),
                    s => vm.ModeSwitcherStyles.FindIndex(style => style.Style == s.ModeSwitcherStyle),
                    (s, v) => { if (v >= 0 && v < vm.ModeSwitcherStyles.Count) s.ModeSwitcherStyle = vm.ModeSwitcherStyles[v].Style; })),
            FolderNavigationExpander(p),
            Card(Translator.Mobile_Personalization_HideWinoAccount, null, WinoIconGlyph.Person,
                Bind.Switch(p, nameof(p.IsWinoAccountButtonHidden), s => s.IsWinoAccountButtonHidden, (s, v) => s.IsWinoAccountButtonHidden = v, Translator.Mobile_Personalization_HideWinoAccount)));
    }

    /// <summary>
    /// Folder navigation (issue #1300; Windows: the Folder navigation expander): one account at a time, or every account as
    /// a tree, with "Compact account menu" under it, because the account rows of both layouts follow it. Like the other
    /// expanders here it opens its page: the choice as a radio section, then the switch. The row shows the choice.
    /// </summary>
    private View FolderNavigationExpander(IPreferencesService p)
    {
        string[] styles = [Translator.SettingsFolderNavigation_OneAccount, Translator.SettingsFolderNavigation_Tree];
        static int Index(IPreferencesService s) => s.MailFolderNavigationStyle == MailFolderNavigationStyle.Tree ? 1 : 0;
        var choice = Bind.PopUp(p, styles, nameof(p.MailFolderNavigationStyle), Index,
            (s, v) => s.MailFolderNavigationStyle = v == 1 ? MailFolderNavigationStyle.Tree : MailFolderNavigationStyle.OneAccount);
        var compact = Card(Translator.SettingsCompactAccountMenuItem_Title, Translator.SettingsCompactAccountMenuItem_Description, WinoIconGlyph.List,
            Bind.Switch(p, nameof(p.IsCompactAccountMenuItemEnabled), s => s.IsCompactAccountMenuItemEnabled,
                (s, v) => s.IsCompactAccountMenuItemEnabled = v, Translator.SettingsCompactAccountMenuItem_Title));
        var expander = Expander(Translator.SettingsFolderNavigation_Title, null, WinoIconGlyph.Folder, choice, compact);
        expander.OpensPage = true;
        expander.Footer = Translator.SettingsFolderNavigation_Description;
        Bind.Bind(p, nameof(p.MailFolderNavigationStyle), Index, index => expander.HeaderCard.Description = styles[index]);
        return expander;
    }

    /// <summary>
    /// A wrapping row of round accent swatches (canvas ThemeGallery "Accent"; iOS WinoColorSwatchPicker): 40 dp circles
    /// 12 dp apart, the selected one in a 2 dp on-surface ring.
    /// </summary>
    /// <summary>One app mode row: its switch, and the description and enabled state that follow the accounts.</summary>
    private View AppModeCard(AppModeOptionViewModel option)
    {
        var card = Card(option.Title, null, option.Icon,
            Bind.Switch(option, nameof(option.IsShown), s => s.IsShown, (s, v) => s.IsShown = v, option.Title));
        Bind.Bind(option, nameof(option.Description), s => s.Description, description => card.Description = description);
        Bind.Bind(option, nameof(option.CanToggle), s => s.CanToggle, canToggle => card.IsEnabled = canToggle);
        return card;
    }

    private sealed class AccentSwatchRow : ViewGroup
    {
        private readonly List<(string Hex, View View, GradientDrawable Ring)> _items = [];
        private readonly int _size;
        private readonly int _gap;
        private string? _selected;

        public AccentSwatchRow(Context context, IReadOnlyList<string> colors) : base(context)
        {
            _size = WinoTokens.Px(context, Resource.Dimension.wino_m3_swatch);
            _gap = WinoTokens.Px(context, Resource.Dimension.wino_m3_swatch_gap);
            foreach (var hex in colors)
            {
                var fill = new GradientDrawable();
                fill.SetShape(ShapeType.Oval);
                fill.SetColor(WinoColors.FromHexString(hex) ?? WinoTokens.Color(context, Resource.Color.wino_swatch_fallback));
                var ring = new GradientDrawable();
                ring.SetShape(ShapeType.Oval);
                ring.SetColor(Color.Transparent);
                var swatch = new View(context) { Background = fill, Foreground = ring, Clickable = true, Focusable = true };
                swatch.ContentDescription = string.Format(System.Globalization.CultureInfo.CurrentCulture, Translator.Accessibility_ColorOption, hex);
                swatch.Click += (_, _) =>
                {
                    if (!Enabled) return;
                    SelectedHex = hex;
                    Picked?.Invoke(this, hex);
                };
                AddView(swatch, new LayoutParams(_size, _size));
                _items.Add((hex, swatch, ring));
            }
        }

        public event EventHandler<string>? Picked;

        private int Columns(int width) => Math.Max(1, (width + _gap) / (_size + _gap));

        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            int width = MeasureSpec.GetSize(widthMeasureSpec);
            var cell = MeasureSpec.MakeMeasureSpec(_size, MeasureSpecMode.Exactly);
            for (int index = 0; index < ChildCount; index++) GetChildAt(index)?.Measure(cell, cell);
            int rows = (ChildCount + Columns(width) - 1) / Columns(width);
            SetMeasuredDimension(width, rows == 0 ? 0 : rows * _size + (rows - 1) * _gap);
        }

        protected override void OnLayout(bool changed, int l, int t, int r, int b)
        {
            int columns = Columns(r - l);
            bool rtl = LayoutDirection == global::Android.Views.LayoutDirection.Rtl;
            for (int index = 0; index < ChildCount; index++)
            {
                int x = (index % columns) * (_size + _gap);
                int y = (index / columns) * (_size + _gap);
                if (rtl) x = r - l - x - _size;
                GetChildAt(index)?.Layout(x, y, x + _size, y + _size);
            }
        }

        public string? SelectedHex
        {
            get => _selected;
            set
            {
                _selected = value;
                var context = this.RequireContext();
                foreach (var (hex, view, ring) in _items)
                {
                    bool selected = string.Equals(hex, value, StringComparison.OrdinalIgnoreCase);
                    ring.SetStroke(selected ? WinoTokens.Px(context, Resource.Dimension.wino_m3_swatch_ring) : 0, WinoColors.PrimaryText(context));
                    view.Selected = selected;
                }
            }
        }

        public override bool Enabled
        {
            get => base.Enabled;
            set
            {
                base.Enabled = value;
                Alpha = value ? 1f : WinoColors.Fraction(this.RequireContext(), Resource.Fraction.wino_m3_disabled_alpha);
            }
        }
    }
}
