using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using Diabolical.Models;
using Diabolical.Services;

namespace Diabolical.Views;

/// <summary>
/// Read-only popup showing a single equipped item's full stats, opened from the equipment
/// list's "View" button. "Copy JSON" serializes just this item (with its slot inlined) via
/// ItemDatabaseService.SerializeItem, for handing a single piece of gear to an AI assistant
/// without exporting the whole character. The Target panel shows the upgrade goals saved over
/// MCP for the item's category, read fresh each time the dialog opens.
/// </summary>
public partial class ItemDetailsDialog : Window
{
    private readonly string _slot;
    private readonly EquipmentItem _item;

    public ItemDetailsDialog(string slot, EquipmentItem item, string characterName, GearTargetService targetService)
    {
        InitializeComponent();

        _slot = slot;
        _item = item;

        SlotText.Text = slot;
        NameText.Text = item.Name;
        ItemTypeText.Text = item.ItemType;
        RarityText.Text = item.Rarity.ToString();
        QualityText.Text = item.Quality.ToString();
        ItemPowerText.Text = item.ItemPower.ToString();
        MasterworkingQualityText.Text = item.MasterworkingQuality.ToString();
        FlagsText.Text = string.Join(" · ", new[]
            {
                item.Transfigured ? "Transfigured" : null,
                item.Modifiable ? "Modifiable" : "Not Modifiable",
                item.Horadric ? "Horadric" : null
            }.Where(flag => flag is not null));
        TalismanSetText.Text = item.TalismanSet;

        AffixesDataGrid.ItemsSource = item.Affixes;
        SpecialEffectsTextBox.Text = string.Join(Environment.NewLine, item.SpecialEffects);
        SocketsTextBox.Text = string.Join(Environment.NewLine, item.Sockets);

        Loaded += async (_, _) => await ShowTargetsAsync(characterName, targetService);
    }

    private async Task ShowTargetsAsync(string characterName, GearTargetService targetService)
    {
        try
        {
            var targets = (await targetService.LoadAsync(characterName)).Targets.GetValueOrDefault(_slot.ToLowerInvariant());
            TargetTextBox.Text = GearTargetFormatter.Format(targets ?? []);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            TargetTextBox.Text = $"Targets file can't be read: {ex.Message}";
        }
    }

    private void CopyJsonButton_Click(object sender, RoutedEventArgs e)
    {
        ClipboardHelper.SetTextWithRetry(ItemDatabaseService.SerializeItem(_slot, _item));
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
