using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;
using Wino.Presentation.AppKit;
using Wino.Presentation.Bindings;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Settings › Notifications › New mail › Custom notifications (Windows CustomNotificationSoundsPage): the sound rules in
/// order. Rows reorder by drag; the row menu also moves them, for the keyboard and VoiceOver.
/// </summary>
public sealed class CustomNotificationSoundsPageViewController(CustomNotificationSoundsPageViewModel viewModel, INotificationSoundProvider sounds,
    IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<CustomNotificationSoundsPageViewModel>(viewModel, dispatcher, logger)
{
    private const double RowHeight = 52;

    private readonly SettingsDragGroup _group = new();

    protected override void BuildPage()
    {
        var vm = ViewModel;

        AddGroup(null, NavigationCard(Translator.NotificationSettings_Mail_Custom_Add, null, WinoIconGlyph.Add, () => vm.AddRuleCommand.Execute(null)));

        var empty = Caption(Translator.NotificationSettings_Mail_Custom_Empty);
        Bind.Visible(empty, vm, nameof(vm.IsEmpty), s => s.IsEmpty);
        Add(empty);

        _group.Dropped = (_, from, _, target) =>
        {
            if (from >= vm.Rules.Count || target >= vm.Rules.Count) return;
            vm.Rules.Move(from, target);
            Run(vm.SaveOrderAsync());
        };
        var list = new SettingsDragList<CustomNotificationSoundRuleViewModel>("rules", vm.Rules, _group, RuleRow, RowHeight, WinoSettingsStyle.CardSpacing);
        WinoAccessibility.Label(list.Table, Translator.NotificationSettings_Mail_Custom_Title);
        Bindings.Own(list.Observe(vm.Rules, Dispatcher));
        Add(list);
    }

    private NSView RuleRow(CustomNotificationSoundRuleViewModel item, int index)
    {
        var handle = new WinoIconView(WinoIconGlyph.ReOrderDotsVertical, 14, WinoStyle.TertiaryText);
        var condition = WinoStyle.Label(item.ConditionText, WinoSettingsStyle.CardTitle, WinoStyle.PrimaryText);
        var sound = WinoStyle.Label(SoundText(item), WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText);
        foreach (var label in new[] { condition, sound })
        {
            label.LineBreakMode = NSLineBreakMode.TruncatingTail;
            label.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        }
        var text = WinoLayout.VStack(1, condition, sound);
        text.Alignment = NSLayoutAttribute.Leading;
        text.SetHuggingPriority(1, NSLayoutConstraintOrientation.Horizontal);

        var edit = new SettingsGlyphButton(WinoIconGlyph.Edit, item.EditAutomationName) { ToolTip = Translator.Buttons_Edit };
        edit.Activated += (_, _) => Run(ViewModel.EditRuleAsync(item));
        var delete = new SettingsGlyphButton(WinoIconGlyph.Delete, item.DeleteAutomationName) { ToolTip = Translator.Buttons_Delete };
        delete.Activated += (_, _) => Run(ViewModel.DeleteRuleAsync(item));

        var content = WinoLayout.HStack(WinoStyle.Space3, handle, text, WinoLayout.HStack(2, edit, delete));
        content.Alignment = NSLayoutAttribute.CenterY;
        var surface = new WinoSurfaceView
        {
            Fill = WinoSettingsStyle.CardFill,
            Stroke = WinoSettingsStyle.CardStroke,
            StrokeWidth = 1,
            CornerRadius = WinoSettingsStyle.CardRadius,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoLayout.Fill(content, surface, 0, 12, 0, 12);
        surface.AccessibilityElement = true;
        surface.AccessibilityRole = NSAccessibilityRoles.GroupRole;
        surface.AccessibilityLabel = string.Format(Translator.Accessibility_ItemAction, item.ConditionText, SoundText(item));

        var menu = new NSMenu { AutoEnablesItems = false };
        menu.AddItem(new NSMenuItem(Translator.MailFilters_MoveUp, (_, _) => Run(ViewModel.MoveRuleAsync(item, -1))) { Enabled = index > 0 });
        menu.AddItem(new NSMenuItem(Translator.MailFilters_MoveDown, (_, _) => Run(ViewModel.MoveRuleAsync(item, 1))) { Enabled = index < ViewModel.Rules.Count - 1 });
        surface.Menu = menu;
        return surface;
    }

    /// <summary>The Mac's name of a built-in sound, as in the sound list, or the title of the user's file.</summary>
    private string SoundText(CustomNotificationSoundRuleViewModel item)
    {
        if (item.Rule.Sound is not { } sound) return item.SoundText;
        var id = sounds.MapSoundEvent(sound);
        return sounds.Choices.FirstOrDefault(choice => string.Equals(choice.Id, id, StringComparison.OrdinalIgnoreCase))?.DisplayName ?? id;
    }

    private async void Run(Task operation)
    {
        try { await operation; }
        catch (Exception exception) { ReportError(exception); }
    }
}
