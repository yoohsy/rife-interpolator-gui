using Microsoft.Win32;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using DataFormats = System.Windows.DataFormats;
using DragDropEffects = System.Windows.DragDropEffects;
using DragEventArgs = System.Windows.DragEventArgs;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;

namespace VideoFPSPlus;

public partial class MainWindow : Window
{
    private readonly VideoInterpolator _interpolator = new();
    private readonly List<string> _imagePaths = new();
    private string? _videoPath;
    private string? _outputPath;
    private string? _pngFolder;

    private static string RifeSettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VideoFPSPlus", "rife-path.txt");

    public MainWindow()
    {
        InitializeComponent();
        SubModeCombo.SelectedIndex = 0;
        RifePathBox.Text = LoadRifePath();
        RefreshModels();
        UpdateToolStatus();
    }

    private static string LoadRifePath()
    {
        try
        {
            return File.Exists(RifeSettingsPath) ? File.ReadAllText(RifeSettingsPath).Trim() : string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static void SaveRifePath(string path)
    {
        try
        {
            var directory = Path.GetDirectoryName(RifeSettingsPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
            File.WriteAllText(RifeSettingsPath, path);
        }
        catch (Exception)
        {
        }
    }

    private static string? ResolveRife(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return VideoInterpolator.FindRife();
        }

        try
        {
            var path = input.Trim().Trim('"');
            if (File.Exists(path))
            {
                return Path.GetFullPath(path);
            }

            var executable = Path.Combine(path, "rife-ncnn-vulkan.exe");
            return File.Exists(executable) ? Path.GetFullPath(executable) : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private void RefreshModels()
    {
        var names = new List<string>();
        var rife = ResolveRife(RifePathBox.Text);
        var directory = rife is null ? null : Path.GetDirectoryName(rife);
        if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
        {
            names.AddRange(Directory.GetDirectories(directory)
                .Select(Path.GetFileName)
                .Where(name => name is not null && name.StartsWith("rife", StringComparison.OrdinalIgnoreCase))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)!);
        }

        var previous = ModelCombo.SelectedItem as string;
        ModelCombo.ItemsSource = names;
        ModelCombo.SelectedItem = names.Contains(previous ?? string.Empty)
            ? previous
            : names.FirstOrDefault(name => name.Equals("rife-v4", StringComparison.OrdinalIgnoreCase))
              ?? (names.Count > 0 ? names[0] : null);
    }

    private void UpdateToolStatus()
    {
        var ffmpeg = VideoInterpolator.FindTool("ffmpeg.exe");
        var ffprobe = VideoInterpolator.FindTool("ffprobe.exe");
        var rife = ResolveRife(RifePathBox.Text);

        var allFound = ffmpeg is not null && ffprobe is not null && rife is not null;
        FfmpegStatusRun.Text = allFound
            ? "FFmpeg ✓ · RIFE ✓"
            : $"FFmpeg {(ffmpeg is not null && ffprobe is not null ? "✓" : "✕")} · RIFE {(rife is not null ? "✓" : "✕ — выберите папку RIFE")}";
        FfmpegStatusRun.Foreground = (Brush)FindResource(allFound ? "GreenBrush" : "RedBrush");
    }

    private void RifePathBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SaveRifePath(RifePathBox.Text);
        RefreshModels();
        UpdateToolStatus();
    }

    private void PickRifeButton_Click(object sender, RoutedEventArgs e)
    {
        var current = RifePathBox.Text.Trim().Trim('"');
        var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Выберите папку rife-ncnn-vulkan-20221029-windows",
            SelectedPath = Directory.Exists(current)
                ? current
                : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            ShowNewFolderButton = false
        };

        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            RifePathBox.Text = dialog.SelectedPath;
            SaveRifePath(dialog.SelectedPath);
            RefreshModels();
            UpdateToolStatus();
        }
    }

    private void RootBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (HasAncestor<Button>(e.OriginalSource as DependencyObject))
        {
            return;
        }
        var position = e.GetPosition(RootBorder);
        if (position.Y < 0 || position.Y > 92)
        {
            return;
        }
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }
        if (WindowState == WindowState.Normal)
        {
            DragMove();
        }
    }

    private static bool HasAncestor<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element is not null)
        {
            if (element is T)
            {
                return true;
            }
            element = VisualTreeHelper.GetParent(element);
        }
        return false;
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaximizeButton_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void ToggleMaximize() => WindowState = WindowState == WindowState.Maximized
        ? WindowState.Normal
        : WindowState.Maximized;

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (RootBorder is null || MaximizeButton is null)
        {
            return;
        }
        var maximized = WindowState == WindowState.Maximized;
        RootBorder.Margin = new Thickness(maximized ? 0 : 12);
        RootBorder.CornerRadius = new CornerRadius(maximized ? 0 : 20);
        MaximizeButton.Content = maximized ? "❐" : "□";
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(WindowProc);
    }

    private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_NCHITTEST = 0x0084;
        const int HTLEFT = 10;
        const int HTRIGHT = 11;
        const int HTTOP = 12;
        const int HTTOPLEFT = 13;
        const int HTTOPRIGHT = 14;
        const int HTBOTTOM = 15;
        const int HTBOTTOMLEFT = 16;
        const int HTBOTTOMRIGHT = 17;

        if (msg != WM_NCHITTEST || WindowState != WindowState.Normal)
        {
            return IntPtr.Zero;
        }

        var source = HwndSource.FromHwnd(hwnd);
        if (source?.CompositionTarget is null)
        {
            return IntPtr.Zero;
        }

        var raw = lParam.ToInt64();
        var screen = new Point(raw & 0xffff, (raw >> 16) & 0xffff);
        var local = PointFromScreen(source.CompositionTarget.TransformFromDevice.Transform(screen));

        const double edgeGrip = 8;
        const double topEdgeGrip = 3;
        const double cornerGrip = 22;
        var leftEdge = local.X <= edgeGrip;
        var rightEdge = local.X >= ActualWidth - edgeGrip;
        var topEdge = local.Y <= topEdgeGrip;
        var bottomEdge = local.Y >= ActualHeight - edgeGrip;
        var leftCorner = local.X <= cornerGrip;
        var rightCorner = local.X >= ActualWidth - cornerGrip;
        var topCorner = local.Y <= cornerGrip;
        var bottomCorner = local.Y >= ActualHeight - cornerGrip;

        int? hit = null;
        if (topCorner && leftCorner) hit = HTTOPLEFT;
        else if (topCorner && rightCorner) hit = HTTOPRIGHT;
        else if (bottomCorner && leftCorner) hit = HTBOTTOMLEFT;
        else if (bottomCorner && rightCorner) hit = HTBOTTOMRIGHT;
        else if (topEdge) hit = HTTOP;
        else if (bottomEdge) hit = HTBOTTOM;
        else if (leftEdge) hit = HTLEFT;
        else if (rightEdge) hit = HTRIGHT;

        if (hit.HasValue)
        {
            handled = true;
            return new IntPtr(hit.Value);
        }
        return IntPtr.Zero;
    }

    private void SourceFpsModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SourceFpsBox is not null)
        {
            SourceFpsBox.IsEnabled = SourceFpsModeCombo.SelectedIndex == 1;
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void VideoModeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (VideoPanel is null || ImagesPanel is null)
        {
            return;
        }
        VideoPanel.Visibility = Visibility.Visible;
        ImagesPanel.Visibility = Visibility.Collapsed;
        ResetOutput();
    }

    private void ImagesModeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (VideoPanel is null || ImagesPanel is null)
        {
            return;
        }
        VideoPanel.Visibility = Visibility.Collapsed;
        ImagesPanel.Visibility = Visibility.Visible;
        ResetOutput();
    }

    private void ResetOutput()
    {
        if (OutputPathText is null)
        {
            return;
        }
        _outputPath = null;
        OutputPathText.Text = "Путь запросим при запуске";
    }

    private void PickVideoButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Видео|*.mp4;*.mkv;*.avi;*.mov;*.webm;*.m4v|Все файлы|*.*",
            CheckFileExists = true,
            Title = "Выберите видео"
        };

        if (dialog.ShowDialog() == true)
        {
            _videoPath = dialog.FileName;
            VideoPathText.Text = _videoPath;
            ResetOutput();
        }
    }

    private void VideoCard_DragEnter(object sender, DragEventArgs e)
    {
        e.Effects = DragDropEffects.None;
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0 && File.Exists(files[0]))
        {
            e.Effects = DragDropEffects.Copy;
            VideoCard.BorderBrush = (Brush)FindResource("AccentBrush");
        }
        e.Handled = true;
    }

    private void VideoCard_DragLeave(object sender, DragEventArgs e)
    {
        VideoCard.BorderBrush = (Brush)FindResource("CardBorderBrush");
    }

    private void VideoCard_Drop(object sender, DragEventArgs e)
    {
        VideoCard.BorderBrush = (Brush)FindResource("CardBorderBrush");
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0 && File.Exists(files[0]))
        {
            _videoPath = files[0];
            VideoPathText.Text = _videoPath;
            ResetOutput();
        }
    }

    private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".webp" };

    private static IEnumerable<string> ImageFilesFrom(IEnumerable<string> paths) => paths
        .Where(path => File.Exists(path) && ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
        .OrderBy(path => path, StringComparer.OrdinalIgnoreCase);

    private void SetImages(IEnumerable<string> paths)
    {
        _imagePaths.Clear();
        _imagePaths.AddRange(ImageFilesFrom(paths));
        UpdateImagesText();
        ResetOutput();
    }

    private void UpdateImagesText()
    {
        ImagesList.ItemsSource = _imagePaths.Select(Path.GetFileName).ToList();
    }

    private void PickImagesButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Изображения|*.png;*.jpg;*.jpeg;*.webp|Все файлы|*.*",
            Multiselect = true,
            CheckFileExists = true,
            Title = "Выберите изображения"
        };

        if (dialog.ShowDialog() == true)
        {
            SetImages(dialog.FileNames);
        }
    }

    private void PickImagesFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Выберите папку с изображениями",
            SelectedPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            ShowNewFolderButton = false
        };

        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            SetImages(Directory.GetFiles(dialog.SelectedPath));
        }
    }

    private void ImagesCard_DragEnter(object sender, DragEventArgs e)
    {
        e.Effects = DragDropEffects.None;
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            ImagesCard.BorderBrush = (Brush)FindResource("AccentBrush");
        }
        e.Handled = true;
    }

    private void ImagesCard_DragLeave(object sender, DragEventArgs e)
    {
        ImagesCard.BorderBrush = (Brush)FindResource("CardBorderBrush");
    }

    private void ImagesCard_Drop(object sender, DragEventArgs e)
    {
        ImagesCard.BorderBrush = (Brush)FindResource("CardBorderBrush");
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] dropped)
        {
            return;
        }

        var paths = dropped.SelectMany(path => Directory.Exists(path) ? Directory.GetFiles(path) : new[] { path });
        SetImages(paths);
    }

    private void MoveUpButton_Click(object sender, RoutedEventArgs e) => MoveImage(-1);

    private void MoveDownButton_Click(object sender, RoutedEventArgs e) => MoveImage(1);

    private void MoveImage(int offset)
    {
        if (_imagePaths.Count < 2)
        {
            return;
        }

        var selectedIndex = ImagesList.SelectedIndex;
        if (selectedIndex < 0)
        {
            selectedIndex = 0;
        }
        var target = selectedIndex + offset;
        if (target < 0 || target >= _imagePaths.Count)
        {
            return;
        }
        (_imagePaths[selectedIndex], _imagePaths[target]) = (_imagePaths[target], _imagePaths[selectedIndex]);
        UpdateImagesText();
    }

    private void SubModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FramesBetweenPanel is null || TimeStepPanel is null)
        {
            return;
        }
        FramesBetweenPanel.Visibility = SubModeCombo.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        TimeStepPanel.Visibility = SubModeCombo.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        ResetOutput();
    }

    private void TimeStepSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TimeStepValueText is not null)
        {
            TimeStepValueText.Text = TimeStepSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        }
    }

    private bool IsPngOutput => ImagesModeRadio.IsChecked == true && SubModeCombo.SelectedIndex == 0;

    private SaveFileDialog CreateSaveDialog()
    {
        var imagesMode = ImagesModeRadio.IsChecked == true;
        var factor = (imagesMode ? ImagesFactorCombo.SelectedIndex : ModeCombo.SelectedIndex) == 0 ? "2x" : "4x";
        var suffix = imagesMode
            ? SubModeCombo.SelectedIndex switch { 0 => "_mid", 1 => "_interp", _ => "_" + factor }
            : "_" + factor;
        var source = imagesMode ? _imagePaths.FirstOrDefault() : _videoPath;
        var name = source is not null
            ? Path.GetFileNameWithoutExtension(source) + suffix
            : "video" + suffix;
        var directory = source is not null
            ? Path.GetDirectoryName(source)
            : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

        return new SaveFileDialog
        {
            Filter = IsPngOutput ? "PNG (*.png)|*.png" : "MP4 (*.mp4)|*.mp4",
            DefaultExt = IsPngOutput ? "png" : "mp4",
            AddExtension = true,
            FileName = name + (IsPngOutput ? ".png" : ".mp4"),
            InitialDirectory = string.IsNullOrEmpty(directory)
                ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
                : directory,
            Title = IsPngOutput ? "Сохранить кадр PNG" : "Сохранить результат"
        };
    }

    private void PickOutputButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = CreateSaveDialog();
        if (dialog.ShowDialog() == true)
        {
            _outputPath = dialog.FileName;
            OutputPathText.Text = _outputPath;
        }
    }

    private void PickPngFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Папка для PNG-кадров",
            SelectedPath = _pngFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            ShowNewFolderButton = false
        };

        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            _pngFolder = dialog.SelectedPath;
            PngFolderText.Text = _pngFolder;
            SavePngCheck.IsChecked = true;
        }
    }

    private static bool TryParseNumber(string text, int min, int max, out int value)
    {
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
               && value >= min && value <= max;
    }

    private static bool TryParseFps(string text, out double value)
    {
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
               || double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value);
    }

    private void SetBusy(bool busy)
    {
        foreach (var control in new FrameworkElement[]
                 {
                     StartButton, PickVideoButton, PickImagesButton, PickImagesFolderButton,
                     PickOutputButton, PickPngFolderButton, PickRifeButton, RifePathBox,
                       ModeCombo, SubModeCombo, ImagesFactorCombo, ModelCombo, GpuCombo, FramesBetweenBox,
                      TimeStepSlider, SavePngCheck, TtaXCheck, TtaZCheck, UhdCheck,
                      OutputFpsBox, SourceFpsModeCombo, SourceFpsBox, MoveUpButton,
                      MoveDownButton, VideoModeRadio, ImagesModeRadio
                 })
        {
            control.IsEnabled = !busy;
        }
        VideoCard.AllowDrop = !busy;
        ImagesCard.AllowDrop = !busy;
    }

    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        var imagesMode = ImagesModeRadio.IsChecked == true;
        InterpolationOptions options;

        if (!imagesMode)
        {
            if (_videoPath is null)
            {
                MessageBox.Show("Сначала выберите видео.", "VideoFPS+", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            double? manualSourceFps = null;
            if (SourceFpsModeCombo.SelectedIndex == 1)
            {
                if (!TryParseFps(SourceFpsBox.Text, out var parsedFps) || parsedFps <= 0 || parsedFps > 240)
                {
                    MessageBox.Show("Исходный FPS должен быть от 0,01 до 240.", "VideoFPS+",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                manualSourceFps = parsedFps;
            }
            options = new InterpolationOptions
            {
                VideoPath = _videoPath,
                Factor = ModeCombo.SelectedIndex == 0 ? 2 : 4,
                ManualSourceFps = manualSourceFps
            };
        }
        else
        {
            if (_imagePaths.Count < 2)
            {
                MessageBox.Show("Нужны минимум две картинки.", "VideoFPS+", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (SubModeCombo.SelectedIndex == 0 && _imagePaths.Count != 2)
            {
                MessageBox.Show("Для режима «Один кадр» выберите ровно две картинки.", "VideoFPS+", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (SubModeCombo.SelectedIndex == 1 && !TryParseNumber(FramesBetweenBox.Text, 1, 60, out var framesBetween))
            {
                MessageBox.Show("Количество кадров K должно быть от 1 до 60.", "VideoFPS+", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!TryParseNumber(OutputFpsBox.Text, 1, 240, out var fps))
            {
                MessageBox.Show("FPS должен быть от 1 до 240.", "VideoFPS+", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            TryParseNumber(FramesBetweenBox.Text, 1, 60, out framesBetween);
            options = new InterpolationOptions
            {
                ImagePaths = _imagePaths.ToArray(),
                ImageSubMode = (ImageSubMode)SubModeCombo.SelectedIndex,
                Factor = ImagesFactorCombo.SelectedIndex == 0 ? 2 : 4,
                FramesBetween = framesBetween,
                TimeStep = TimeStepSlider.Value,
                OutputFps = fps,
                Model = ModelCombo.SelectedItem as string,
                GpuId = GpuCombo.SelectedIndex switch { 1 => 0, 2 => 1, 3 => -1, _ => null },
                SpatialTta = TtaXCheck.IsChecked == true,
                TemporalTta = TtaZCheck.IsChecked == true,
                Uhd = UhdCheck.IsChecked == true,
                SavePngs = SavePngCheck.IsChecked == true && !string.IsNullOrEmpty(_pngFolder),
                PngFolder = _pngFolder
            };
        }

        var rifeExecutable = ResolveRife(RifePathBox.Text);
        if (rifeExecutable is null)
        {
            MessageBox.Show(
                "RIFE не найден. Выберите папку rife-ncnn-vulkan-20221029-windows в блоке «4 · RIFE» " +
                "или оставьте поле пустым для автоматического поиска.",
                "VideoFPS+", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var outputPath = _outputPath;
        if (outputPath is null)
        {
            var dialog = CreateSaveDialog();
            if (dialog.ShowDialog() != true)
            {
                return;
            }
            outputPath = dialog.FileName;
            _outputPath = outputPath;
            OutputPathText.Text = outputPath;
        }
        outputPath = Path.ChangeExtension(outputPath, IsPngOutput ? ".png" : ".mp4")!;

        if (options.VideoPath is not null
            && string.Equals(Path.GetFullPath(options.VideoPath), Path.GetFullPath(outputPath), StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show("Выходной файл должен отличаться от исходного.", "VideoFPS+", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (options.SavePngs && !string.IsNullOrEmpty(options.PngFolder)
            && string.Equals(Path.GetFullPath(options.PngFolder), Path.GetDirectoryName(Path.GetFullPath(outputPath)), StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show("Папка PNG должна отличаться от папки выходного файла.", "VideoFPS+", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var progress = new Progress<InterpolationProgress>(p =>
        {
            ProgressBar.Value = p.Value;
            PercentText.Text = $"{p.Value:0}%";
            StatusText.Text = p.Message;
            StatusText.Foreground = (Brush)FindResource("TextBrush");
        });

        SetBusy(true);
        try
        {
            await _interpolator.RunAsync(outputPath, rifeExecutable, options, progress);
            StatusText.Text = "Готово";
            MessageBox.Show($"Готово!\n\n{outputPath}", "VideoFPS+", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            StatusText.Text = "Ошибка";
            StatusText.Foreground = (Brush)FindResource("RedBrush");
            MessageBox.Show(ex.Message, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }
}
