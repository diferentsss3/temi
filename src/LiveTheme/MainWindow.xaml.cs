using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace LiveTheme;

public class WallItem : INotifyPropertyChanged
{
    public string FilePath { get; }
    public string Name => System.IO.Path.GetFileNameWithoutExtension(FilePath);

    ImageSource? _thumb;
    public ImageSource? Thumb
    {
        get => _thumb;
        set { _thumb = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumb))); }
    }

    public WallItem(string path) => FilePath = path;
    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class MainWindow : Window
{
    readonly AppSettings _s;
    readonly WallpaperHost _host = new();
    readonly ObservableCollection<WallItem> _items = new();
    readonly WF.NotifyIcon _tray;
    readonly DispatcherTimer _timer;
    CancellationTokenSource? _cts;
    bool _ready, _reallyExit, _userPaused, _autoPaused;
    string _quality = "22", _codec = "h265";
    int _fps = 30;
    bool _dark = true;
    SD.Color _accent = SD.Color.FromArgb(157, 78, 221);

    public MainWindow(AppSettings s)
    {
        _s = s;
        InitializeComponent();
        Gallery.ItemsSource = _items;

        BuildMonitors();
        BuildPresets();
        LoadLibrary();
        LoadUiFromSettings();
        _tray = BuildTray();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => CheckFullscreen();
        _timer.Start();

        UpdateAccentPreview();
        FfmpegStatus.Text = Ffmpeg.Available
            ? "FFmpeg найден ✓ — конвертация в 4K доступна"
            : "FFmpeg не найден — конвертация в 4K недоступна (в установленной версии он есть)";
        _ready = true;
    }

    // ---------- Запуск / выход ----------

    public void RestoreWallpaperOnStart()
    {
        if (_s.WallpaperEnabled && !string.IsNullOrEmpty(_s.Current) && File.Exists(_s.Current))
            StartWallpaper(_s.Current, setStaticFrame: false);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_reallyExit)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    void ExitApp()
    {
        _reallyExit = true;
        _cts?.Cancel();
        _timer.Stop();
        _host.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        Application.Current.Shutdown();
    }

    void ShowFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    WF.NotifyIcon BuildTray()
    {
        var menu = new WF.ContextMenuStrip();
        menu.Items.Add("Открыть LiveTheme", null, (_, _) => ShowFromTray());
        menu.Items.Add("Пауза / продолжить", null, (_, _) => { _userPaused = !_userPaused; ApplyPause(); });
        menu.Items.Add("Остановить обои", null, (_, _) => StopWallpaper());
        menu.Items.Add("-");
        menu.Items.Add("Выход", null, (_, _) => ExitApp());

        SD.Icon icon;
        try { icon = SD.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SD.SystemIcons.Application; }
        catch { icon = SD.SystemIcons.Application; }

        var ni = new WF.NotifyIcon { Text = "LiveTheme", Visible = true, ContextMenuStrip = menu, Icon = icon };
        ni.DoubleClick += (_, _) => ShowFromTray();
        return ni;
    }

    // ---------- Навигация / статус ----------

    void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PageWall == null || PageTheme == null || PageSettings == null) return;
        var tag = (sender as RadioButton)?.Tag?.ToString();
        PageWall.Visibility = tag == "Wall" ? Visibility.Visible : Visibility.Collapsed;
        PageTheme.Visibility = tag == "Theme" ? Visibility.Visible : Visibility.Collapsed;
        PageSettings.Visibility = tag == "Settings" ? Visibility.Visible : Visibility.Collapsed;
    }

    void SetStatus(string text) => StatusText.Text = text;

    // ---------- Библиотека видео ----------

    static string ThumbPath(string video)
    {
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(video)))[..12];
        var dir = System.IO.Path.Combine(AppSettings.DataDir, "thumbs");
        Directory.CreateDirectory(dir);
        return System.IO.Path.Combine(dir, hash + ".jpg");
    }

    static ImageSource? LoadImage(string path)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.UriSource = new Uri(path);
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch { return null; }
    }

    async Task FillThumbAsync(WallItem item)
    {
        var tp = ThumbPath(item.FilePath);
        if (!File.Exists(tp))
            await Ffmpeg.FrameAsync(item.FilePath, tp, 356, 200, 1);
        if (File.Exists(tp)) item.Thumb = LoadImage(tp);
    }

    void LoadLibrary()
    {
        foreach (var path in _s.Library.Where(File.Exists).ToList())
        {
            var item = new WallItem(path);
            _items.Add(item);
            _ = FillThumbAsync(item);
        }
    }

    WallItem? AddToLibrary(string path)
    {
        if (_items.Any(i => i.FilePath.Equals(path, StringComparison.OrdinalIgnoreCase)))
            return _items.First(i => i.FilePath.Equals(path, StringComparison.OrdinalIgnoreCase));
        var item = new WallItem(path);
        _items.Add(item);
        _s.Library = _items.Select(i => i.FilePath).ToList();
        _s.Save();
        _ = FillThumbAsync(item);
        return item;
    }

    void AddVideo_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Выберите видео для обоев",
            Filter = "Видео|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.wmv;*.m4v;*.gif|Все файлы|*.*",
            Multiselect = true
        };
        if (dlg.ShowDialog() != true) return;
        WallItem? last = null;
        foreach (var f in dlg.FileNames) last = AddToLibrary(f);
        if (last != null) Gallery.SelectedItem = last;
    }

    void RemoveVideo_Click(object sender, RoutedEventArgs e)
    {
        if (Gallery.SelectedItem is not WallItem item) return;
        _items.Remove(item);
        _s.Library = _items.Select(i => i.FilePath).ToList();
        _s.Save();
    }

    // ---------- Обои ----------

    void Gallery_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (Gallery.SelectedItem is WallItem) SetWallpaper_Click(sender, e);
    }

    void SetWallpaper_Click(object sender, RoutedEventArgs e)
    {
        if (Gallery.SelectedItem is not WallItem item)
        {
            MessageBox.Show("Сначала выберите видео в списке (или добавьте его кнопкой «Добавить видео»).", "LiveTheme");
            return;
        }
        StartWallpaper(item.FilePath, setStaticFrame: true);
    }

    void StopWallpaper_Click(object sender, RoutedEventArgs e) => StopWallpaper();

    void StartWallpaper(string path, bool setStaticFrame)
    {
        try
        {
            _host.Start(path, _s);
            _s.Current = path;
            _s.WallpaperEnabled = true;
            _s.Save();
            _userPaused = false; _autoPaused = false;
            SetStatus("Обои играют: " + System.IO.Path.GetFileNameWithoutExtension(path));
            if (setStaticFrame) _ = SetStaticFrameAsync(path);
        }
        catch (Exception ex)
        {
            _host.Stop();
            SetStatus("Ошибка запуска обоев");
            MessageBox.Show("Не удалось запустить обои:\n" + ex.Message, "LiveTheme");
        }
    }

    // Статичный кадр в 4K — запасной вариант, если программа закрыта
    async Task SetStaticFrameAsync(string video)
    {
        var frame = System.IO.Path.Combine(AppSettings.DataDir, "frame.png");
        if (await Ffmpeg.FrameAsync(video, frame, 3840, 2160, 1))
            Native.SetStaticWallpaper(frame);
    }

    void StopWallpaper()
    {
        _host.Stop();
        _s.WallpaperEnabled = false;
        _s.Save();
        SetStatus("Обои остановлены");
    }

    void RestartWallpaperIfRunning()
    {
        if (_host.IsRunning && !string.IsNullOrEmpty(_s.Current))
            StartWallpaper(_s.Current, setStaticFrame: false);
    }

    void CheckFullscreen()
    {
        if (!_host.IsRunning) return;
        _autoPaused = _s.PauseOnFullscreen && Native.IsFullscreenAppRunning();
        ApplyPause();
    }

    void ApplyPause() => _host.SetPaused(_userPaused || _autoPaused);

    // ---------- Опции ----------

    void BuildMonitors()
    {
        var screens = WF.Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            var b = screens[i].Bounds;
            var rb = new RadioButton
            {
                Style = (Style)FindResource("Chip"),
                Content = $"{i + 1}: {b.Width}×{b.Height}",
                GroupName = "mon",
                Tag = i.ToString()
            };
            rb.Checked += Chip_Checked;
            MonitorPanel.Children.Add(rb);
        }
    }

    void LoadUiFromSettings()
    {
        SoundCheck.IsChecked = _s.Sound;
        VolumeSlider.Value = _s.Volume;
        PauseFsCheck.IsChecked = _s.PauseOnFullscreen;
        AutoStartCheck.IsChecked = _s.AutoStart;
        TaskbarCheck.IsChecked = _s.TaskbarAccent;
        FitFill.IsChecked = _s.Fit == "fill";
        FitFit.IsChecked = _s.Fit != "fill";

        var idx = Math.Clamp(_s.Monitor, 0, MonitorPanel.Children.Count - 1);
        if (MonitorPanel.Children.Count > 0 && MonitorPanel.Children[idx] is RadioButton rb) rb.IsChecked = true;
    }

    void Chip_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not RadioButton rb) return;
        var tag = rb.Tag?.ToString() ?? "";
        switch (rb.GroupName)
        {
            case "mon": _s.Monitor = int.Parse(tag); break;
            case "fit": _s.Fit = tag; break;
            case "quality": _quality = tag; break;
            case "codec": _codec = tag; break;
            case "fps": _fps = int.Parse(tag); break;
            case "mode": _dark = tag == "dark"; break;
        }
        _s.Save();
        if (rb.GroupName is "mon" or "fit") RestartWallpaperIfRunning();
    }

    void Options_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _s.Sound = SoundCheck.IsChecked == true;
        _s.PauseOnFullscreen = PauseFsCheck.IsChecked == true;
        _s.AutoStart = AutoStartCheck.IsChecked == true;
        _s.Save();
        _host.ApplyAudio(_s);
        try { Autostart.Set(_s.AutoStart); } catch { }
        if (!_s.PauseOnFullscreen) { _autoPaused = false; ApplyPause(); }
    }

    void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready) return;
        _s.Volume = (int)VolumeSlider.Value;
        _s.Save();
        _host.ApplyAudio(_s);
    }

    void OpenData_Click(object sender, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppSettings.DataDir}\"") { UseShellExecute = true });

    // ---------- Конвертация в 4K ----------

    async void Convert_Click(object sender, RoutedEventArgs e)
    {
        if (Gallery.SelectedItem is not WallItem item)
        {
            MessageBox.Show("Выберите видео в списке слева.", "LiveTheme");
            return;
        }
        if (!Ffmpeg.Available)
        {
            MessageBox.Show("ffmpeg.exe не найден. Установите программу через LiveTheme-Setup.exe.", "LiveTheme");
            return;
        }

        var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "LiveTheme");
        Directory.CreateDirectory(dir);
        var baseName = System.IO.Path.GetFileNameWithoutExtension(item.FilePath) + "_4K";
        var output = System.IO.Path.Combine(dir, baseName + ".mp4");
        for (int n = 2; File.Exists(output); n++) output = System.IO.Path.Combine(dir, $"{baseName}_{n}.mp4");

        _cts = new CancellationTokenSource();
        ConvBtn.IsEnabled = false;
        CancelBtn.Visibility = Visibility.Visible;
        ConvProgress.Visibility = Visibility.Visible;
        ConvProgress.Value = 0;
        ConvText.Text = "Конвертация… 0%";
        SetStatus("Конвертация в 4K…");

        var progress = new Progress<double>(p =>
        {
            ConvProgress.Value = p;
            ConvText.Text = $"Конвертация… {(int)(p * 100)}%";
        });

        try
        {
            await Ffmpeg.ConvertTo4KAsync(item.FilePath, output, _codec, int.Parse(_quality), _fps,
                keepAudio: SoundCheck.IsChecked == true, progress, _cts.Token);
            var added = AddToLibrary(output);
            if (added != null) Gallery.SelectedItem = added;
            ConvText.Text = "Готово! 4K-копия добавлена в список: " + output;
            SetStatus("4K-копия готова");
        }
        catch (OperationCanceledException)
        {
            try { if (File.Exists(output)) File.Delete(output); } catch { }
            ConvText.Text = "Отменено";
            SetStatus("Конвертация отменена");
        }
        catch (Exception ex)
        {
            try { if (File.Exists(output)) File.Delete(output); } catch { }
            ConvText.Text = "Ошибка конвертации";
            MessageBox.Show(ex.Message, "LiveTheme");
        }
        finally
        {
            ConvBtn.IsEnabled = true;
            CancelBtn.Visibility = Visibility.Collapsed;
            ConvProgress.Visibility = Visibility.Collapsed;
            _cts?.Dispose();
            _cts = null;
        }
    }

    void CancelConvert_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    // ---------- Темы ----------

    void BuildPresets()
    {
        foreach (var p in ThemeService.Presets)
        {
            var c1 = (Color)ColorConverter.ConvertFromString(p.Grad1);
            var c2 = (Color)ColorConverter.ConvertFromString(p.Grad2);
            var text = new TextBlock
            {
                Text = p.Name,
                FontWeight = FontWeights.SemiBold,
                FontSize = 15,
                Foreground = p.Dark ? Brushes.White : new SolidColorBrush(Color.FromRgb(30, 30, 40)),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom
            };
            var btn = new Button
            {
                Width = 160,
                Height = 96,
                Margin = new Thickness(0, 0, 14, 14),
                Padding = new Thickness(14),
                Tag = p,
                Background = new LinearGradientBrush(c1, c2, 35),
                Content = new Grid { Width = 130, Height = 66, Children = { text } }
            };
            btn.Click += Preset_Click;
            PresetPanel.Children.Add(btn);
        }
    }

    void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).Tag is not ThemePreset p) return;
        _accent = SD.ColorTranslator.FromHtml(p.Accent);
        (p.Dark ? ModeDark : ModeLight).IsChecked = true;
        _dark = p.Dark;
        UpdateAccentPreview();
        ApplyTheme_Click(sender, e);
    }

    void UpdateAccentPreview()
    {
        AccentPreview.Background = new SolidColorBrush(Color.FromRgb(_accent.R, _accent.G, _accent.B));
        AccentHex.Text = $"#{_accent.R:X2}{_accent.G:X2}{_accent.B:X2}";
    }

    void PickColor_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new WF.ColorDialog { Color = _accent, FullOpen = true };
        if (dlg.ShowDialog() != WF.DialogResult.OK) return;
        _accent = dlg.Color;
        UpdateAccentPreview();
    }

    async void AccentFromWallpaper_Click(object sender, RoutedEventArgs e)
    {
        var video = (Gallery.SelectedItem as WallItem)?.FilePath ?? _s.Current;
        if (string.IsNullOrEmpty(video) || !File.Exists(video))
        {
            MessageBox.Show("Сначала выберите видео на вкладке «Живые обои».", "LiveTheme");
            return;
        }
        var tmp = System.IO.Path.Combine(AppSettings.DataDir, "accent_probe.png");
        if (!await Ffmpeg.FrameAsync(video, tmp, 480, 270, 1))
        {
            MessageBox.Show("Не удалось взять кадр из видео.", "LiveTheme");
            return;
        }
        _accent = ThemeService.DominantColor(tmp);
        UpdateAccentPreview();
        SetStatus("Цвет взят из видео — нажмите «Применить тему»");
    }

    void ApplyTheme_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_s.OriginalAccent == null)
            {
                _s.OriginalAccent = ThemeService.ReadAccentRaw();
                _s.OriginalDark = ThemeService.ReadDark();
                _s.OriginalTaskbar = ThemeService.ReadTaskbar();
            }
            _s.TaskbarAccent = TaskbarCheck.IsChecked == true;
            _s.Save();
            ThemeService.Apply(_dark, _accent, _s.TaskbarAccent);
            SetStatus("Тема применена. Если что-то не обновилось — перезайдите в Windows.");
        }
        catch (Exception ex)
        {
            MessageBox.Show("Не удалось применить тему:\n" + ex.Message, "LiveTheme");
        }
    }

    void ResetTheme_Click(object sender, RoutedEventArgs e)
    {
        if (_s.OriginalAccent == null)
        {
            MessageBox.Show("Прежняя тема ещё не сохранялась — вы пока ничего не меняли.", "LiveTheme");
            return;
        }
        try
        {
            ThemeService.Apply(_s.OriginalDark ?? true, ThemeService.FromAbgr(_s.OriginalAccent.Value), _s.OriginalTaskbar ?? false);
            SetStatus("Прежняя тема возвращена");
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "LiveTheme");
        }
    }
}
