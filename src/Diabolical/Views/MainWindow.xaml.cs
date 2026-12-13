using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Diabolical.Models;
using Diabolical.Services;
using Diabolical.Services.Mcp;
using Microsoft.Win32;

namespace Diabolical.Views;

/// <summary>
/// One status log line. A class, not a string, so two identical messages are still separate
/// entries and scrolling to the newest one works.
/// </summary>
public sealed class StatusEntry(string text)
{
    public string Text { get; } = text;
    public bool IsError { get; set; }
}

public partial class MainWindow : Window
{
    private static readonly string ExportDirectory = Path.Combine(RepoPaths.FindRepoRoot(), "data", "exports");

    // A free-tier Gemini key is rate-limited, and this poll is just for a status dot — 1 min
    // was ~1,440 list-models calls/day for no real benefit over a slower cadence.
    private static readonly TimeSpan ProviderStatusRefreshInterval = TimeSpan.FromMinutes(10);

    private readonly HotkeyManager? _hotkeyManager;
    private readonly ScreenCaptureService? _captureService;
    private readonly QuickCopyService? _quickCopyService;
    private IVisionService? _visionService;
    private AppSettings? _settings;
    private readonly ItemDatabaseService _databaseService = new();
    private readonly GearTargetService _targetService;
    private readonly DispatcherTimer _providerStatusTimer;
    private readonly ObservableCollection<StatusEntry> _statusMessages = new();

    // Bound once and refilled, so a refresh keeps the sort, grouping and collapsed groups.
    private readonly ObservableCollection<EquipmentRow> _equipmentRows = new();
    private readonly IReadOnlyList<GearGrouping> _groupings = GearListLayout.CreateGroupings();

    // What the gear list is showing, which isn't always the name typed in the character box.
    private string _shownName = "";
    private CharacterEquipment? _shownCharacter;
    private int _targetsLoadVersion;

    // What the class box was last filled with, to tell a class the user typed from a leftover one.
    private string _filledClass = "";
    private bool _refreshingCharacterList;
    private readonly ProviderStatusPresenter _statusPresenter;
    private bool _yoloMode;
    private McpServerHost? _mcpServer;

    private string CurrentCharacterName => CharacterComboBox.Text.Trim();

    public MainWindow()
    {
        InitializeComponent();
        _targetService = new GearTargetService(GearTargetService.DefaultDirectory, _databaseService);

        StatusList.ItemsSource = _statusMessages;
        EquipmentDataGrid.ItemsSource = _equipmentRows;
        GroupByComboBox.ItemsSource = _groupings;
        GroupByComboBox.SelectedItem = _groupings.Single(grouping => grouping.Label == GearListLayout.DefaultGrouping);
        _databaseService.Warning += message => AppendStatus(message, isError: true);
        RefreshCharacterList();

        var visionProviderName = "";

        try
        {
            var settings = AppSettingsLoader.Load();
            _settings = settings;
            _yoloMode = settings.YoloMode;
            visionProviderName = settings.VisionProvider;
            _hotkeyManager = new HotkeyManager();
            _captureService = new ScreenCaptureService(_hotkeyManager, settings.Hotkey);
            _captureService.CaptureCompleted += OnCaptureCompleted;
            _captureService.CaptureCancelled += OnCaptureCancelled;
            _captureService.ActivityChanged += SetActivity;
            _visionService = VisionServiceFactory.Create(settings);
            _quickCopyService = new QuickCopyService(_hotkeyManager, settings.QuickCopyHotkey, _visionService);
            _quickCopyService.StatusChanged += message => AppendStatus(message);
            _quickCopyService.ActivityChanged += SetActivity;
            _quickCopyService.ItemCopied += PlaySuccessSound;
            AppendStatus(
                $"Hotkey {settings.Hotkey.Modifiers}+{settings.Hotkey.Key} registered. " +
                $"Quick Copy hotkey {settings.QuickCopyHotkey.Modifiers}+{settings.QuickCopyHotkey.Key} registered. " +
                "Ready to capture.");

            VisionProviderComboBox.ItemsSource = new[] { "Gemini", "Ollama", "Grok", "Mistral" };
            VisionProviderComboBox.SelectedItem = settings.VisionProvider;
            VisionProviderComboBox.IsEnabled = true;

            if (settings.Mcp.Enabled)
            {
                // Callbacks arrive on Kestrel threads; hop to the UI thread.
                _mcpServer = new McpServerHost(settings.Mcp, ItemDatabaseService.DefaultDataDirectory, GearTargetService.DefaultDirectory,
                    status: message => Dispatcher.BeginInvoke(() => AppendStatus(message)),
                    error: message => Dispatcher.BeginInvoke(() => AppendStatus(message, isError: true)),
                    targetsChanged: name => Dispatcher.BeginInvoke(() => OnTargetsChanged(name)));
                var server = _mcpServer;
                _ = Task.Run(server.StartAsync);
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or InvalidOperationException)
        {
            AppendStatus($"Capture unavailable: {ex.Message}", isError: true);
        }

        _statusPresenter = new ProviderStatusPresenter(_visionService, visionProviderName);
        _statusPresenter.Changed += UpdateProviderStatusUi;

        _providerStatusTimer = new DispatcherTimer { Interval = ProviderStatusRefreshInterval };
        _providerStatusTimer.Tick += async (_, _) => await _statusPresenter.RefreshAsync();

        _ = _statusPresenter.RefreshAsync();
        _providerStatusTimer.Start();
    }

    private void UpdateProviderStatusUi()
    {
        ProviderStatusDot.Fill = _statusPresenter.IsAvailable switch
        {
            true => Brushes.LimeGreen,
            false => Brushes.Red,
            null => Brushes.Gray
        };
        ProviderStatusText.Text = _statusPresenter.StatusText;
    }

    private async void RecheckProviderButton_Click(object sender, RoutedEventArgs e) => await _statusPresenter.RefreshAsync();

    /// <summary>
    /// Runtime provider switch — rebuilds the vision service from the already-loaded settings
    /// and repoints every consumer (the main capture pipeline's own field, Quick Copy, and the
    /// status presenter) at the new instance. No fallback between providers per CLAUDE.md;
    /// this is the user manually choosing, same as editing appsettings.local.json but without
    /// a restart.
    /// </summary>
    private async void VisionProviderComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settings is null || VisionProviderComboBox.SelectedItem is not string providerName
            || providerName == _settings.VisionProvider)
        {
            return;
        }

        _settings.VisionProvider = providerName;

        try
        {
            _visionService = VisionServiceFactory.Create(_settings);
        }
        catch (Exception ex)
        {
            AppendStatus($"Failed to switch vision provider: {ex.Message}", isError: true);
            return;
        }

        _quickCopyService?.SetVisionService(_visionService);
        _statusPresenter.UpdateProvider(_visionService, providerName);
        AppendStatus($"Switched vision provider to {providerName}.");
        await _statusPresenter.RefreshAsync();
    }

    /// <summary>
    /// Layers app activity (Idle/Capturing/Processing/Error) on top of the connectivity text
    /// so the status box also doubles as a "something's happening" indicator for both the
    /// main capture flow and Quick Copy, without disturbing the periodic connectivity check.
    /// Also the single point every flow's transitions pass through (directly here for the main
    /// capture pipeline, via ActivityChanged for both services' Capturing/cancel and Quick
    /// Copy's own extract/clipboard steps), so it's where OverlayCaptureSession's reentrancy
    /// guard gets released once a flow reaches Idle/Error, letting the next hotkey press start
    /// a new capture instead of being ignored as still-in-flight.
    /// </summary>
    private void SetActivity(ActivityState state)
    {
        if (state is ActivityState.Idle or ActivityState.Error)
        {
            OverlayCaptureSession.EndCapture();
        }

        // Every flow logs why it failed right before reporting Error, so that line is the newest.
        if (state is ActivityState.Error && _statusMessages.Count > 0)
        {
            _statusMessages[^1].IsError = true;
            UpdateLatestStatus();
        }

        _statusPresenter.SetActivity(state);
    }

    /// <summary>Gentle success cue on a saved/copied item only — nothing on failure or cancel.</summary>
    private static void PlaySuccessSound() => SystemSounds.Asterisk.Play();

    /// <summary>
    /// Last-resort handler for exceptions that escape an `async void` handler — invoked by
    /// App.xaml.cs's DispatcherUnhandledException hook instead of letting them crash the
    /// process. Surfaces the error like any other status message rather than a silent death.
    /// </summary>
    public void ReportUnhandledException(Exception ex)
    {
        AppendStatus($"Unexpected error: {ex.Message}");
        SetActivity(ActivityState.Error);
    }

    /// <summary>Appends a message to the status log, collapsed or not.</summary>
    private void AppendStatus(string message, bool isError = false)
    {
        var entry = new StatusEntry(message) { IsError = isError };
        _statusMessages.Add(entry);
        StatusList.ScrollIntoView(entry);
        UpdateLatestStatus();
    }

    /// <summary>The one-line view of the log: newest event, tinted when it was a failure.</summary>
    private void UpdateLatestStatus()
    {
        var expanded = StatusList.Visibility == Visibility.Visible;
        ToggleLogButton.Content = expanded ? "Hide log" : $"Show log ({_statusMessages.Count})";
        if (_statusMessages.Count == 0)
        {
            return;
        }

        var latest = _statusMessages[^1];
        LatestStatusText.Text = latest.Text.ReplaceLineEndings(" ");
        LatestStatusText.ToolTip = latest.Text;
        LatestStatusText.Foreground = latest.IsError ? Brushes.Salmon : (Brush)FindResource("TextBrush");
    }

    private void ToggleLogButton_Click(object sender, RoutedEventArgs e)
    {
        var expand = StatusList.Visibility != Visibility.Visible;
        StatusList.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
        UpdateLatestStatus();
        if (expand && _statusMessages.Count > 0)
        {
            StatusList.UpdateLayout();
            StatusList.ScrollIntoView(_statusMessages[^1]);
        }
    }

    private void RefreshCharacterList()
    {
        var selected = CharacterComboBox.Text;

        // Replacing the list deselects and reselects; that isn't the user switching character.
        _refreshingCharacterList = true;
        CharacterComboBox.ItemsSource = _databaseService.ListCharacterNames();
        CharacterComboBox.Text = selected;
        _refreshingCharacterList = false;
    }

    private void FillClass(string characterClass)
    {
        _filledClass = characterClass;
        ClassTextBox.Text = characterClass;
    }

    private async void OnCaptureCompleted(byte[] imageBytes) => await ProcessCaptureAsync(imageBytes);

    /// <summary>
    /// The capture-completed pipeline (validate → extract → review → upsert), pulled out of
    /// the `async void` event handler so the handler itself is a trivial one-liner and any
    /// exception thrown here has a single, well-known await point rather than being buried in
    /// event-handler plumbing.
    /// </summary>
    private async Task ProcessCaptureAsync(byte[] imageBytes)
    {
        if (_visionService is null)
        {
            AppendStatus("Capture succeeded, but the vision provider isn't configured — see appsettings.local.json.");
            SetActivity(ActivityState.Idle);
            return;
        }

        if (string.IsNullOrWhiteSpace(CurrentCharacterName))
        {
            AppendStatus("Set a character name before capturing.");
            SetActivity(ActivityState.Idle);
            return;
        }

        SetActivity(ActivityState.Processing);
        AppendStatus("Sending capture to the vision model...");
        var result = await _visionService.ExtractItemAsync(imageBytes);

        if (!result.Success || result.Item is null)
        {
            AppendStatus($"Extraction failed: {result.ErrorMessage}");
            SetActivity(ActivityState.Error);
            return;
        }

        string slot;
        EquipmentItem item;

        if (_yoloMode)
        {
            slot = result.Item.Slot;
            item = result.Item.ToEquipmentItem();
        }
        else
        {
            var dialog = new ReviewEditDialog(result.Item) { Owner = this };
            if (dialog.ShowDialog() != true)
            {
                AppendStatus("Item discarded.");
                SetActivity(ActivityState.Idle);
                return;
            }

            slot = dialog.Slot;
            item = dialog.Item;
        }

        var characterName = CurrentCharacterName;
        var characterClass = string.IsNullOrWhiteSpace(ClassTextBox.Text) ? null : ClassTextBox.Text.Trim();
        var character = await _databaseService.UpsertItemAsync(characterName, slot, item, characterClass);

        RefreshCharacterList();
        FillClass(character.Class);
        await ShowCharacterAsync(characterName, character);
        AppendStatus($"Saved '{item.Name}' to {characterName}'s {slot} slot.");
        SetActivity(ActivityState.Idle);
        PlaySuccessSound();
    }

    private Task ShowCharacterAsync(string name, CharacterEquipment character)
    {
        _shownName = name;
        _shownCharacter = character;
        return RefreshEquipmentListAsync();
    }

    /// <summary>Fills the gear list from the shown character plus its targets, read fresh from disk.</summary>
    private async Task RefreshEquipmentListAsync()
    {
        if (_shownCharacter is not { } character)
        {
            return;
        }

        var version = ++_targetsLoadVersion;
        CharacterTargets targets;
        string? error = null;
        try
        {
            targets = await _targetService.LoadAsync(_shownName);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            targets = new CharacterTargets();
            error = $"'{_shownName}'s targets file can't be read, so priorities are blank. {ex.Message}";
        }

        // A newer refresh (another character, another MCP write) started meanwhile and will fill the list.
        if (version != _targetsLoadVersion)
        {
            return;
        }

        _equipmentRows.Clear();
        foreach (var row in EquipmentRow.Build(character, targets))
        {
            _equipmentRows.Add(row);
        }

        // Rows added one by one don't reliably land in the right group order and tie order.
        EquipmentDataGrid.Items.Refresh();

        if (error is not null)
        {
            AppendStatus(error, isError: true);
        }
    }

    /// <summary>An assistant wrote a target over MCP: keep the Priority column current.</summary>
    private async void OnTargetsChanged(string characterName)
    {
        if (string.Equals(characterName, _shownName, StringComparison.OrdinalIgnoreCase))
        {
            await RefreshEquipmentListAsync();
        }
    }

    private void GroupByComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var groups = EquipmentDataGrid.Items.GroupDescriptions;
        groups.Clear();
        if (GroupByComboBox.SelectedItem is GearGrouping { Label: not "None" } grouping)
        {
            groups.Add(grouping);
        }
    }

    /// <summary>
    /// Sorts by a column, within each group if the list is grouped. Priority keeps blank rows last
    /// in both directions, and Slot sorts in game order, which is also the way back to the default.
    /// </summary>
    private void EquipmentDataGrid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        var direction = e.Column.SortDirection == ListSortDirection.Ascending
            ? ListSortDirection.Descending
            : ListSortDirection.Ascending;
        foreach (var column in EquipmentDataGrid.Columns)
        {
            column.SortDirection = null;
        }

        var sorts = EquipmentDataGrid.Items.SortDescriptions;
        sorts.Clear();
        if (e.Column == PriorityColumn)
        {
            sorts.Add(new SortDescription(nameof(EquipmentRow.HasNoPriority), ListSortDirection.Ascending));
        }

        sorts.Add(new SortDescription(e.Column.SortMemberPath, direction));
        // WPF's sort isn't stable: without a last key, equal rows would swap places on every refresh.
        sorts.Add(new SortDescription(nameof(EquipmentRow.Position), ListSortDirection.Ascending));
        e.Column.SortDirection = direction;
    }

    private void ViewEquipmentButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: EquipmentRow row })
        {
            return;
        }

        var dialog = new ItemDetailsDialog(row.Slot, row.Item, _shownName, _targetService) { Owner = this };
        dialog.ShowDialog();
    }

    private async void RemoveEquipmentButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: EquipmentRow row })
        {
            return;
        }

        var characterName = CurrentCharacterName;
        if (string.IsNullOrWhiteSpace(characterName))
        {
            return;
        }

        if (!_yoloMode)
        {
            var confirm = MessageBox.Show(
                this,
                $"Remove '{row.Name}' from {characterName}'s {row.Slot} slot? This cannot be undone.",
                "Remove Item",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes)
            {
                return;
            }
        }

        var character = await _databaseService.RemoveItemAsync(characterName, row.Slot, row.Name);
        await ShowCharacterAsync(characterName, character);
        AppendStatus($"Removed '{row.Name}' from {characterName}'s {row.Slot} slot.");
    }

    private void OnCaptureCancelled()
    {
        AppendStatus("Capture cancelled.");
    }

    private async void CharacterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshingCharacterList)
        {
            return;
        }

        if (CharacterComboBox.SelectedItem is not string name)
        {
            // A new name is being typed: the previous character's class doesn't belong to it.
            FillClass("");
            return;
        }

        var character = await _databaseService.LoadAsync(name);
        if (!Equals(CharacterComboBox.SelectedItem, name))
        {
            return;
        }

        FillClass(character.Class);
        await ShowCharacterAsync(name, character);
    }

    private async void SwitchCharacterButton_Click(object sender, RoutedEventArgs e)
    {
        var name = CurrentCharacterName;
        if (string.IsNullOrWhiteSpace(name))
        {
            AppendStatus("Enter a character name first.");
            return;
        }

        var typedClass = ClassTextBox.Text.Trim();
        if (typedClass == _filledClass)
        {
            typedClass = "";
        }

        try
        {
            await _databaseService.SetClassAsync(name, typedClass);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            AppendStatus($"Couldn't save the class for '{name}': {ex.Message}", isError: true);
        }

        var character = await _databaseService.LoadAsync(name);
        FillClass(character.Class);
        if (typedClass.Length > 0 && character.Class.Length == 0)
        {
            // A new character has no file until its first item is saved, which stores this too.
            ClassTextBox.Text = typedClass;
        }

        RefreshCharacterList();
        CharacterComboBox.Text = name;
        await ShowCharacterAsync(name, character);
        AppendStatus($"Switched to '{name}'.");
    }

    private async void CopyJsonButton_Click(object sender, RoutedEventArgs e)
    {
        var json = await GetCurrentCharacterJsonAsync();
        if (json is null)
        {
            return;
        }

        ClipboardHelper.SetTextWithRetry(json);
        AppendStatus("Copied JSON to clipboard.");
    }

    private async void ExportFileButton_Click(object sender, RoutedEventArgs e)
    {
        var json = await GetCurrentCharacterJsonAsync();
        if (json is null)
        {
            return;
        }

        Directory.CreateDirectory(ExportDirectory);
        var dialog = new SaveFileDialog
        {
            FileName = $"{CurrentCharacterName}.json",
            InitialDirectory = ExportDirectory,
            Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*",
            DefaultExt = ".json"
        };

        if (dialog.ShowDialog(this) == true)
        {
            await File.WriteAllTextAsync(dialog.FileName, json);
            AppendStatus($"Exported to {dialog.FileName}.");
        }
    }

    private async Task<string?> GetCurrentCharacterJsonAsync()
    {
        var name = CurrentCharacterName;
        if (string.IsNullOrWhiteSpace(name))
        {
            AppendStatus("Select a character to export.");
            return null;
        }

        var character = await _databaseService.LoadAsync(name);
        try
        {
            return await _targetService.SerializeWithTargetsAsync(name, character);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            AppendStatus($"Export failed: '{name}'s targets file can't be read. Fix or delete it in data/targets. {ex.Message}", isError: true);
            return null;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _providerStatusTimer.Stop();
        _hotkeyManager?.Dispose();

        // Off the UI thread, bounded, so a stuck request can't hang shutdown.
        if (_mcpServer is { } server)
        {
            Task.Run(() => server.DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(3));
        }

        base.OnClosed(e);
    }
}
