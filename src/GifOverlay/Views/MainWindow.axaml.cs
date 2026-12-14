using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using GifOverlay.Core;
using GifOverlay.Platform;

namespace GifOverlay.Views;

/// <summary>
/// The manager window: pick GIFs, choose the scale, toggle click-through, and show or close
/// overlays. Ported from the original WinForms <c>MainForm</c>.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>GIF files only, expressed for every platform Avalonia can run file pickers on.</summary>
    private static readonly FilePickerFileType GifFileType = new("GIF images")
    {
        Patterns = new[] { "*.gif" },
        MimeTypes = new[] { "image/gif" },
        AppleUniformTypeIdentifiers = new[] { "com.compuserve.gif" },
    };

    private readonly GifManager _manager;
    private readonly ObservableCollection<GifListEntry> _entries = new();
    private bool _warnedAboutClickThrough;
    private bool _allowClose;
    private TrayIcon? _trayIcon;

    public MainWindow()
        : this(new GifManager(new GifOverlayFactory()))
    {
    }

    /// <summary>
    /// Builds the window around an existing manager. Taking the manager as a parameter makes its
    /// ownership explicit and lets tests drive the window against a manager they hold.
    /// </summary>
    public MainWindow(GifManager manager)
    {
        ArgumentNullException.ThrowIfNull(manager);

        _manager = manager;
        InitializeComponent();

        _manager.StateChanged += OnManagerStateChanged;

        LoadedGifsListBox.ItemsSource = _entries;

        // Set the initial control values from the manager, then subscribe: like this the
        // handlers cannot fire while the window is still being built.
        ScaleSlider.Value = _manager.ScalePercent;
        ClickThroughCheckBox.IsChecked = _manager.ClickThroughEnabled;
        OpacitySlider.Value = _manager.OverlayOpacity * 100.0;

        ScaleSlider.ValueChanged += OnScaleChanged;
        ClickThroughCheckBox.IsCheckedChanged += OnClickThroughChanged;
        OpacitySlider.ValueChanged += OnOpacityChanged;

        UpdateScaleLabel();
        UpdateOpacityLabel();
        UpdateStatus();

        CreateTrayIcon();
    }

    /// <summary>Ctrl+Q closes every GIF, matching the original's global shortcut.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Q && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            CloseAllGifs();
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        if (_allowClose)
        {
            SaveState();
            base.OnClosing(e);
            return;
        }

        if (_manager.ActiveOverlays.Count > 0)
        {
            e.Cancel = true;
            var choice = await CloseChoiceDialog.ShowAsync(this,
                $"There are {_manager.ActiveOverlays.Count} GIF(s) currently showing.\n" +
                "Do you want to close all GIFs and exit, or minimize to the tray?");

            if (choice == CloseChoice.CloseAllAndExit)
            {
                _manager.CloseAll();
                _allowClose = true;
                Close();
            }
            else if (choice == CloseChoice.Minimize)
            {
                Hide();
                if (_trayIcon is not null)
                {
                    _trayIcon.IsVisible = true;
                }
            }
            // Cancel: do nothing.
        }
        else
        {
            base.OnClosing(e);
        }
    }

    private async void OnLoadGifClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select GIF files",
                AllowMultiple = true,
                FileTypeFilter = new[] { GifFileType },
            });

            if (files.Count == 0)
            {
                return;
            }

            int? firstAddedIndex = null;
            var skipped = 0;

            foreach (var file in files)
            {
                // Only real on-disk files can be handed to the GIF decoder; a non-file provider
                // (for example a browser-backed picker) has no local path.
                var path = file.TryGetLocalPath();
                if (string.IsNullOrEmpty(path))
                {
                    skipped++;
                    continue;
                }

                if (_manager.AddGifFile(path))
                {
                    firstAddedIndex ??= _entries.Count;
                    _entries.Add(GifListEntry.FromPath(path));
                }
                else
                {
                    skipped++;
                }
            }

            if (firstAddedIndex is { } index)
            {
                LoadedGifsListBox.SelectedIndex = index;
            }

            if (skipped > 0 && firstAddedIndex is null)
            {
                await ShowMessageAsync(
                    "Already loaded",
                    "Every selected GIF is already in the list.",
                    isError: false);
            }
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("Could not load GIF files", ex.Message, isError: true);
        }
    }

    private async void OnShowSelectedClick(object? sender, RoutedEventArgs e)
    {
        if (GetSelectedEntry() is not { } entry)
        {
            await ShowMessageAsync(
                "No GIF selected",
                "Select a GIF from the list first, then choose Show Selected.",
                isError: false);
            return;
        }

        try
        {
            var overlay = _manager.ShowGif(entry.FullPath);

            if (!overlay.SupportsClickThrough && !_warnedAboutClickThrough)
            {
                _warnedAboutClickThrough = true;
                ClickThroughNoticeLabel.Text =
                    "Click-through is unavailable here: " + ClickThroughSupport.DescribePlatformLimitation();
                ClickThroughNoticeLabel.IsVisible = true;
            }
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("Could not display GIF", ex.Message, isError: true);
        }
    }

    private async void OnCloseSelectedClick(object? sender, RoutedEventArgs e)
    {
        if (GetSelectedEntry() is not { } entry)
        {
            await ShowMessageAsync(
                "No GIF selected",
                "Select a GIF from the list first, then choose Close Selected.",
                isError: false);
            return;
        }

        // Deliberately closes every overlay showing this file, not just the newest one.
        _manager.CloseGif(entry.FullPath);
    }

    private void OnCloseAllClick(object? sender, RoutedEventArgs e) => CloseAllGifs();

    private void OnScaleChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        _manager.SetScalePercent(ScaleSlider.Value);
        UpdateScaleLabel();
    }

    private void OnClickThroughChanged(object? sender, RoutedEventArgs e) =>
        _manager.SetClickThroughEnabled(ClickThroughCheckBox.IsChecked == true);

    private void OnOpacityChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        _manager.SetOverlayOpacity(OpacitySlider.Value / 100.0);
        UpdateOpacityLabel();
    }

    private void UpdateOpacityLabel() => OpacityLabel.Text = $"{Math.Round(OpacitySlider.Value)}%";

    private async void OnApplyChromaKeyClick(object? sender, RoutedEventArgs e)
    {
        var text = ChromaKeyTextBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(text))
        {
            _manager.SetMagicWandColor(null);
            return;
        }

        try
        {
            var color = Color.Parse(text);
            _manager.SetMagicWandColor(color);
        }
        catch
        {
            await ShowMessageAsync("Invalid color", "Enter a hex color such as #FF00FF.", isError: true);
        }
    }

    private void OnClearChromaKeyClick(object? sender, RoutedEventArgs e)
    {
        ChromaKeyTextBox.Text = string.Empty;
        _manager.SetMagicWandColor(null);
    }

    public void LoadState()
    {
        try
        {
            var path = GetStatePath();
            if (!File.Exists(path))
            {
                return;
            }

            var json = File.ReadAllText(path);
            var state = JsonSerializer.Deserialize<AppState>(json);
            if (state is null)
            {
                return;
            }

            _manager.SetScalePercent(state.GlobalScale);
            _manager.SetClickThroughEnabled(state.ClickThrough);
            _manager.SetOverlayOpacity(state.Opacity);
            if (state.MagicWandColor is null)
            {
                _manager.SetMagicWandColor(null);
            }
            else
            {
                try { _manager.SetMagicWandColor(Color.Parse(state.MagicWandColor)); }
                catch { _manager.SetMagicWandColor(null); }
            }

            ScaleSlider.Value = _manager.ScalePercent;
            ClickThroughCheckBox.IsChecked = _manager.ClickThroughEnabled;
            OpacitySlider.Value = _manager.OverlayOpacity * 100.0;
            UpdateScaleLabel();
            UpdateOpacityLabel();

            foreach (var p in state.LoadedGifs)
            {
                if (_manager.AddGifFile(p))
                {
                    _entries.Add(GifListEntry.FromPath(p));
                }
            }

            foreach (var os in state.Overlays)
            {
                try
                {
                    var overlay = _manager.ShowGif(os.Path);
                    overlay.ScalePercent = os.ScalePercent;
                    overlay.ClickThroughEnabled = os.ClickThrough;
                    overlay.OverlayOpacity = os.Opacity;
                    overlay.HoverFadeEnabled = os.HoverFade;
                    if (os.MagicWandColor is null)
                    {
                        overlay.MagicWandColor = null;
                    }
                    else
                    {
                        try { overlay.MagicWandColor = Color.Parse(os.MagicWandColor); }
                        catch { overlay.MagicWandColor = null; }
                    }

                    if (overlay is GifOverlayWindow w)
                    {
                        w.Position = new PixelPoint(os.X, os.Y);
                        w.Rotation = os.Rotation;
                    }
                }
                catch
                {
                    // Skip overlays that can no longer be loaded.
                }
            }

            UpdateStatus();
        }
        catch
        {
            // State restore is best-effort.
        }
    }

    public void SaveState()
    {
        try
        {
            var state = new AppState
            {
                LoadedGifs = _manager.LoadedGifPaths.ToList(),
                GlobalScale = _manager.ScalePercent,
                ClickThrough = _manager.ClickThroughEnabled,
                Opacity = _manager.OverlayOpacity,
                MagicWandColor = _manager.MagicWandColor?.ToString(),
            };

            foreach (var overlay in _manager.ActiveOverlays)
            {
                if (overlay is not GifOverlayWindow w)
                {
                    continue;
                }

                state.Overlays.Add(new OverlayState
                {
                    Path = w.GifPath,
                    X = w.Position.X,
                    Y = w.Position.Y,
                    ScalePercent = w.ScalePercent,
                    Rotation = w.Rotation,
                    ClickThrough = w.ClickThroughEnabled,
                    Opacity = w.OverlayOpacity,
                    MagicWandColor = w.MagicWandColor?.ToString(),
                    HoverFade = w.HoverFadeEnabled,
                });
            }

            var dir = Path.GetDirectoryName(GetStatePath());
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(GetStatePath(), json);
        }
        catch
        {
            // State save is best-effort.
        }
    }

    private static string GetStatePath()
    {
        var dir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(dir, "GifOverlay", "state.json");
    }

    private void CreateTrayIcon()
    {
        try
        {
            var iconStream = AssetLoader.Open(new Uri("avares://GifOverlay/Assets/icon.png"));
            var icon = new WindowIcon(iconStream);

            var showItem = new NativeMenuItem("Show");
            showItem.Click += (_, _) => RestoreFromTray();
            var exitItem = new NativeMenuItem("Exit");
            exitItem.Click += (_, _) =>
            {
                SaveState();
                _allowClose = true;
                Close();
            };

            var menu = new NativeMenu();
            menu.Add(showItem);
            menu.Add(exitItem);

            _trayIcon = new TrayIcon
            {
                Icon = icon,
                ToolTipText = "GIF Overlay",
                IsVisible = true,
                Menu = menu,
            };
            _trayIcon.Clicked += (_, _) => RestoreFromTray();

            TrayIcon.SetIcons(Application.Current!, new TrayIcons { _trayIcon });
        }
        catch
        {
            // Tray may be unavailable (headless tests); ignore.
        }
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void OnManagerStateChanged(object? sender, EventArgs e)
    {
        UpdateStatus();
        SaveState();
    }

    private void CloseAllGifs() => _manager.CloseAll();

    private GifListEntry? GetSelectedEntry() => LoadedGifsListBox.SelectedItem as GifListEntry;

    private void UpdateScaleLabel() => ScaleLabel.Text = $"{_manager.ScalePercent:0}%";

    private void UpdateStatus()
    {
        if (_manager.LoadedGifPaths.Count == 0 && _manager.ActiveOverlays.Count == 0)
        {
            StatusLabel.Text = "No GIFs loaded.";
            return;
        }

        StatusLabel.Text =
            $"Loaded: {_manager.LoadedGifPaths.Count} · " +
            $"On screen: {_manager.ActiveOverlays.Count} · " +
            $"Scale: {_manager.ScalePercent:0}% · " +
            $"Click-through: {(_manager.ClickThroughEnabled ? "on" : "off")}";
    }

    private Task ShowMessageAsync(string title, string message, bool isError) =>
        MessageDialog.ShowAsync(this, title, message, isError);
}
