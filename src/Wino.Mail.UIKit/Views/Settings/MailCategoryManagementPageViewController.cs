using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Categories (design/pages.js "categories"): one row per category with its colour chip, "Favorite" on the second line when
/// it is one; a tap opens the editor, and a long press offers Favorite, Edit and Delete. Add and Refresh are bar buttons.
/// </summary>
public sealed class MailCategoryManagementPageViewController(MailCategoryManagementPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<MailCategoryManagementPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private readonly WinoSettingsGroup _categories = new();
    private BindingScope? _rowScope;
    private bool _rebuildQueued;

    public string? PageTitle => Translator.MailCategoryManagementPage_Title;
    /// <summary>The title is fixed.</summary>
    public event EventHandler? PageTitleChanged { add { } remove { } }

    protected override void BuildPage()
    {
        var vm = ViewModel;
        BarButton(WinoIconGlyph.Add, Translator.Buttons_Add, vm.AddCategoryCommand);
        var refresh = BarButton(WinoIconGlyph.ArrowClockwise, Translator.Buttons_Refresh, vm.RefreshCategoriesCommand);
        refresh.AccessibilityHint = Translator.MailCategoryManagementPage_RefreshConfirmationMessage;
        Bind.Bind(vm, nameof(vm.CanRefresh), s => s.CanRefresh, visible => SetBarItemVisible(refresh, visible));

        var empty = AddSection(null, null, new WinoSettingsRow(Translator.MailCategoryManagementPage_Empty));
        Bind.Visible(empty, vm, nameof(vm.HasCategories), s => !s.HasCategories);

        Add(_categories);
        // The ViewModel clears and refills the collection; coalesce those changes into one rebuild.
        Bind.Collection(vm.Categories, QueueRebuild);
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
        => ViewModel.InitializeAsync(mode, parameter);

    private void QueueRebuild()
    {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        BeginInvokeOnMainThread(() =>
        {
            _rebuildQueued = false;
            if (!Bindings.IsDisposed) Rebuild();
        });
    }

    private void Rebuild()
    {
        _rowScope?.Dispose();
        _rowScope = Bindings.Own(new BindingScope());
        _categories.Clear();

        foreach (var category in ViewModel.Categories.ToList())
            _categories.Add(CategoryRow(category));

        _categories.Hidden = _categories.RowCount == 0;
    }

    private WinoSettingsRow CategoryRow(MailCategory category)
    {
        var name = category.Name ?? string.Empty;
        var row = new WinoSettingsRow(name, Chip(category))
        {
            Subtitle = category.IsFavorite ? Translator.ContactEditor_Favorite : null,
            Accessory = WinoSettingsAccessory.Chevron,
            Activates = true,
        };
        row.Activated += (_, _) => Run(ViewModel.EditCategoryAsync(category));
        row.AddInteraction(new UIContextMenuInteraction(new CategoryMenuDelegate(
            () => Run(ViewModel.SetFavoriteAsync(category, !category.IsFavorite)),
            () => Run(ViewModel.EditCategoryAsync(category)),
            () => Run(ViewModel.DeleteCategoryAsync(category)))));
        return row;
    }

    /// <summary>The Windows 28pt rounded chip: category background with its text colour as the border.</summary>
    private static UIView Chip(MailCategory category)
    {
        var chip = new WinoSurfaceView
        {
            Fill = WinoStyle.FromHexString(category.BackgroundColorHex) ?? WinoStyle.SubtleFill,
            Stroke = WinoStyle.FromHexString(category.TextColorHex) ?? WinoStyle.GroupStroke,
            StrokeWidth = 1,
            CornerRadius = 8,
        };
        WinoLayout.Size(chip, 28, 28);
        chip.IsAccessibilityElement = false;
        return chip;
    }

    private async void Run(Task operation)
    {
        try { await operation; }
        catch (Exception exception) { ReportError(exception); }
    }

    /// <summary>A long press on a category: Favorite, Edit and Delete.</summary>
    private sealed class CategoryMenuDelegate(Action favorite, Action edit, Action delete) : UIContextMenuInteractionDelegate
    {
        public override UIContextMenuConfiguration? GetConfigurationForMenu(UIContextMenuInteraction interaction, CGPoint location)
            => UIContextMenuConfiguration.Create(null, null, _ =>
            {
                var favoriteAction = UIAction.Create(Translator.ContactEditor_Favorite, WinoIcons.Image(WinoIconGlyph.Star, 17), null, _ => favorite());
                var editAction = UIAction.Create(Translator.Buttons_Edit, WinoIcons.Image(WinoIconGlyph.Edit, 17), null, _ => edit());
                var deleteAction = UIAction.Create(Translator.Buttons_Delete, WinoIcons.Image(WinoIconGlyph.Delete, 17, WinoStyle.Critical), null, _ => delete());
                deleteAction.Attributes = UIMenuElementAttributes.Destructive;
                return UIMenu.Create([favoriteAction, editAction, deleteAction]);
            });
    }
}
