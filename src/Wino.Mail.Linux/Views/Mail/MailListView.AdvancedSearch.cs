using System.Globalization;
using Wino.Core.Domain;
using Wino.Mail.Controls.Linux.MailList;
using Wino.Mail.ViewModels;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// What Advanced Search understood in the query (Windows <c>AdvancedSearchChipsList</c>): each chip of
/// <see cref="MailListPageViewModel.AdvancedSearchChips"/> is a removable token of the scope bar, after the filter
/// tokens. Removing one searches again with the query the ViewModel gives without it.
/// </summary>
internal sealed partial class MailListView
{
    // Scope bar tags are ints; filter kinds are small, so the chip's index into AdvancedSearchChips is offset past them.
    private const int AdvancedSearchChipTag = 1000;

    partial void SetUpAdvancedSearch()
        => Bind.Bind(nameof(MailListPageViewModel.HasAdvancedSearchChips), static vm => vm.HasAdvancedSearchChips, _ => UpdateScopeBar());

    private void AppendAdvancedSearchChips(List<WinoSearchChip> chips)
    {
        var items = ViewModel.AdvancedSearchChips;
        for (var index = 0; index < items.Count; index++)
        {
            var label = items[index].Label;
            chips.Add(new WinoSearchChip(AdvancedSearchChipTag + index, label, IsActive: true, IsRemovable: true,
                RemoveLabel: string.Format(CultureInfo.CurrentCulture, Translator.AdvancedSearch_RemoveChip, label)));
        }
    }

    private static bool IsAdvancedSearchChip(WinoSearchChip chip) => chip.Tag >= AdvancedSearchChipTag;

    private Task RemoveAdvancedSearchChipAsync(WinoSearchChip chip)
    {
        var index = chip.Tag - AdvancedSearchChipTag;
        var items = ViewModel.AdvancedSearchChips;
        if (index < 0 || index >= items.Count || !string.Equals(items[index].Label, chip.Text, StringComparison.Ordinal)) return Task.CompletedTask;

        var query = ViewModel.GetQueryWithoutAdvancedSearchChip(items[index]);
        _searchText = query;
        ViewModel.SearchQuery = query;
        _navigation.Shell?.SetSearchText(query);
        UpdateScopeBar();
        return RunSearchOrCloseAsync(query);
    }
}
