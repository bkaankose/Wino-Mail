using UIKit;
using Wino.Presentation.UIKit;

namespace Wino.Mail.Controls.UIKit.Settings;

/// <summary>One option of a selection list: its title and, when it needs one, the second line under it.</summary>
public readonly record struct WinoSettingsOption(string Title, string? Subtitle = null);

/// <summary>
/// The detail page for a choice of seven or more options, or options that need a second line (design/components/SelectionList):
/// one group of rows with an accent checkmark on the selected row. Selecting applies at once; there is no Save button.
/// </summary>
public sealed class WinoSettingsSelectionListViewController : UIViewController
{
    private readonly IReadOnlyList<WinoSettingsOption> _options;
    private readonly Action<int> _chosen;
    private readonly string? _footer;
    private readonly List<WinoSettingsRow> _rows = [];
    private int _selected;

    public WinoSettingsSelectionListViewController(string title, IReadOnlyList<WinoSettingsOption> options, int selected, Action<int> chosen, string? footer = null)
    {
        Title = title;
        _options = options;
        _selected = selected;
        _chosen = chosen;
        _footer = footer;
        NavigationItem.LargeTitleDisplayMode = UINavigationItemLargeTitleDisplayMode.Never;
    }

    /// <summary>The checked option.</summary>
    public int SelectedIndex => _selected;

    public override void LoadView()
    {
        var group = new WinoSettingsGroup(null, _footer);
        for (int index = 0; index < _options.Count; index++)
        {
            var option = _options[index];
            var row = new WinoSettingsRow(option.Title)
            {
                Subtitle = option.Subtitle,
                Activates = true,
                IsChecked = index == _selected,
            };
            int captured = index;
            row.Activated += (_, _) => Choose(captured);
            _rows.Add(row);
            group.Add(row);
        }

        var content = WinoLayout.VStack(WinoSettingsStyle.SectionGap, group);
        content.Alignment = UIStackViewAlignment.Fill;
        View = WinoSettingsPageLayout.Scroll(content);
    }

    public override void ViewWillAppear(bool animated)
    {
        base.ViewWillAppear(animated);
        WinoSettingDetailViewController.Appearing?.Invoke(this);
    }

    private void Choose(int index)
    {
        if (index == _selected) return;
        _selected = index;
        for (int row = 0; row < _rows.Count; row++) _rows[row].IsChecked = row == index;
        _chosen(index);
    }
}

/// <summary>The scroll layout of a settings page: the page fill edge to edge, content centred at 836 pt and 16 pt side insets.</summary>
public static class WinoSettingsPageLayout
{
    public const double ContentMaxWidth = 836;
    public const double SidePadding = 16;

    public static UIView Scroll(UIView content)
    {
        var root = new UIView { BackgroundColor = WinoSettingsStyle.PageFill };
        var scroll = new WinoSettingsScrollView();
        WinoLayout.Fill(scroll, root);
        content.TranslatesAutoresizingMaskIntoConstraints = false;
        scroll.AddSubview(content);

        var frame = scroll.FrameLayoutGuide;
        var contentGuide = scroll.ContentLayoutGuide;
        var pad = (nfloat)SidePadding;
        var preferredWidth = content.WidthAnchor.ConstraintEqualTo(frame.WidthAnchor, 1, -2 * pad);
        preferredWidth.Priority = 990;
        NSLayoutConstraint.ActivateConstraints(
        [
            content.TopAnchor.ConstraintEqualTo(contentGuide.TopAnchor, pad),
            content.BottomAnchor.ConstraintEqualTo(contentGuide.BottomAnchor, -28),
            content.CenterXAnchor.ConstraintEqualTo(frame.CenterXAnchor),
            content.WidthAnchor.ConstraintLessThanOrEqualTo((nfloat)ContentMaxWidth),
            content.LeadingAnchor.ConstraintGreaterThanOrEqualTo(frame.LeadingAnchor, pad),
            preferredWidth,
        ]);
        return root;
    }
}
