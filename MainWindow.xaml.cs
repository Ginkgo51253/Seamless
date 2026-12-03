/// MainWindow.xaml.cs
/// ==================
/// 主窗口的交互编排层。职责只有三件：读控件值 → 调 Core → 把结果显示回界面。
/// 这里**不写**任何图像算法；算法全在 Core/ 下。
/// 数据流：图片文件 → ImageBuffer（全尺寸 + 预览副本）→ SeamlessProcessor → BitmapSource → 画布

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using Seamless.Core;
using Path = System.IO.Path;

namespace Seamless;

/// <summary>主窗口：加载图片、实时预览 3×3 平铺、调参数、导出。</summary>
public partial class MainWindow : Window
{
    // ======================================================================
    // 常量（改行为先看这里）
    // ======================================================================

    /// <summary>平铺份数：一块 3×3，即「一张图渲染 9 遍」。</summary>
    private const int TileRepeat = 3;

    /// <summary>参数变更后的防抖延迟（毫秒）。</summary>
    private const int DebounceMs = 150;

    /// <summary>画布最小 / 最大缩放。</summary>
    private const double MinScale = 0.02;
    private const double MaxScale = 16.0;

    /// <summary>「最佳」缩放时四周留白（px）。</summary>
    private const double FitMargin = 32.0;

    /// <summary>预览质量比内部相邻差超过这个倍数时提示用户（结构性不连续）。</summary>
    private const double RatioWarnThreshold = 3.0;

    /// <summary>边界线颜色（深浅背景上都可见）。</summary>
    private static readonly Brush EdgeStroke = new SolidColorBrush(Color.FromArgb(210, 59, 130, 246));

    // ======================================================================
    // 状态
    // ======================================================================

    /// <summary>当前图片路径；null 表示尚未加载。</summary>
    private string? _imagePath;

    /// <summary>原图像素尺寸（导出与状态栏显示用；全分辨率像素不常驻内存）。</summary>
    private int _sourceWidth;
    private int _sourceHeight;

    /// <summary>预览用副本（长边 ≤ PreviewMaxSide，未裁补边）。</summary>
    private ImageBuffer? _previewImage;

    /// <summary>预览用副本、已裁掉假补边。</summary>
    private ImageBuffer? _previewCropped;

    /// <summary>检测到的假补边行数 / 列数。</summary>
    private int _dupRows;
    private int _dupCols;

    /// <summary>当前缩放比例。</summary>
    private double _scale = 1.0;

    /// <summary>当前平移量（DIU）。</summary>
    private double _translateX;
    private double _translateY;

    /// <summary>是否处于中键拖拽中。</summary>
    private bool _isPanning;

    /// <summary>拖拽起点与起始平移量。</summary>
    private Point _panOrigin;
    private double _panBaseX;
    private double _panBaseY;

    /// <summary>平铺面当前尺寸（= 3 × 图像尺寸）。</summary>
    private double _contentWidth;
    private double _contentHeight;

    /// <summary>下一次预览结果出来后是否自动「最佳」缩放（加载新图时为 true）。</summary>
    private bool _pendingFit = true;

    /// <summary>是否处于自动适配状态（用户手动缩放/平移后置 false，窗口尺寸变化时不再强行改造视图）。</summary>
    private bool _autoFit = true;

    /// <summary>当前预览任务，用于取消上一个。</summary>
    private CancellationTokenSource? _processCts;

    /// <summary>控件初始化完成前，控件事件里的逻辑一律跳过。</summary>
    private bool _uiReady;

    // ======================================================================
    // 初始化
    // ======================================================================

    public MainWindow()
    {
        InitializeComponent();

        // 边界线画刷预留为可冻结的静态资源
        if (EdgeStroke.CanFreeze)
            EdgeStroke.Freeze();

        _uiReady = true;
        UpdateParamEnabling();
        UpdateFadeValueText();
        SetStatus("准备就绪");

        TryLoadFromCommandLine();
    }

    /// <summary>
    /// 支持「用本程序打开图片」：命令行带一个存在的文件参数时自动加载。
    /// 无参数启动时不做任何事，不影响正常使用。
    /// </summary>
    private void TryLoadFromCommandLine()
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args.Length < 2)
            return;

        string candidate = args[1];
        if (!File.Exists(candidate))
            return;

        PathBox.Text = candidate;
        LoadImage(candidate);
    }

    // ======================================================================
    // ① 加载
    // ======================================================================

    private void LoadButton_Click(object sender, RoutedEventArgs e)
    {
        string path = PathBox.Text.Trim();
        if (path.Length == 0)
        {
            SetStatus("请先输入或拖入图片路径", isError: true);
            return;
        }
        LoadImage(path);
    }

    private void PathBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        LoadImage(PathBox.Text.Trim());
        e.Handled = true;
    }

    private void PathBox_PreviewDragOver(object sender, DragEventArgs e)
    {
        e.Effects = TryGetDroppedPath(e.Data, out _) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void PathBox_PreviewDrop(object sender, DragEventArgs e)
    {
        if (TryGetDroppedPath(e.Data, out string path))
            LoadImage(path);
        e.Handled = true;
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = TryGetDroppedPath(e.Data, out _) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (TryGetDroppedPath(e.Data, out string path))
            LoadImage(path);
        e.Handled = true;
    }

    /// <summary>从拖放数据里取出第一个存在的文件路径。窗口只接受单文件。</summary>
    private static bool TryGetDroppedPath(IDataObject data, out string path)
    {
        path = string.Empty;
        if (!data.GetDataPresent(DataFormats.FileDrop))
            return false;
        if (data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0)
            return false;
        path = files[0];
        return File.Exists(path);
    }

    /// <summary>
    /// 加载图片并准备预览副本：假补边检测在全分辨率上做（降采样后检测不可靠），
    /// 检测完只保留降采样副本——全分辨率像素不常驻内存，导出时按需重新解码。
    /// </summary>
    private void LoadImage(string path)
    {
        try
        {
            ImageBuffer image = ImageIO.Load(path);
            _sourceWidth = image.Width;
            _sourceHeight = image.Height;

            (int rows, int cols) = SeamlessProcessor.DetectDuplicateBorder(image);
            _dupRows = rows;
            _dupCols = cols;

            ImageBuffer preview = ImageIO.Downscale(image, ImageIO.PreviewMaxSide);
            if (ReferenceEquals(preview, image))
            {
                // 小图：预览就是原图，裁好的副本单独做一份
                _previewImage = image;
                _previewCropped = rows > 0 || cols > 0 ? image.CropTrailing(rows, cols) : image;
            }
            else
            {
                _previewImage = preview;
                _previewCropped = rows > 0 || cols > 0 ? preview.CropTrailing(rows, cols) : preview;
            }

            _imagePath = path;
            PathBox.Text = path;
            EmptyHintText.Visibility = Visibility.Collapsed;
            _pendingFit = true;
            _autoFit = true;

            RequestPreview(immediate: true);
        }
        catch (Exception ex)
        {
            SetStatus($"加载失败：{ex.Message}", isError: true);
        }
    }

    // ======================================================================
    // ② 预览处理（防抖 + 后台线程）
    // ======================================================================

    /// <summary>参数变化后请求一次预览。会取消上一次未完成的任务。</summary>
    /// <param name="immediate">true 时不做防抖，立刻开始（加载新图时用）。</param>
    private void RequestPreview(bool immediate = false)
    {
        if (_previewImage is null)
            return;

        // 上一个任务取消后不再复用；CancellationTokenSource 不显式 Dispose（无定时器，交给 GC 即可，
        // 避免取消与释放竞争导致的 ObjectDisposedException）
        _processCts?.Cancel();
        var cts = new CancellationTokenSource();
        _processCts = cts;
        _ = RunPreviewAsync(cts.Token, immediate);
    }

    /// <summary>后台跑一次修正并统计接缝质量，完成后回 UI 线程刷新画布。</summary>
    private async Task RunPreviewAsync(CancellationToken token, bool immediate)
    {
        try
        {
            if (!immediate)
                await Task.Delay(DebounceMs, token);

            SeamlessParams p = ReadParams();
            ImageBuffer source = SelectPreviewSource(p.CropDuplicate);
            bool cropApplied = p.CropDuplicate && (_dupRows > 0 || _dupCols > 0);

            var stopwatch = Stopwatch.StartNew();
            (ImageBuffer result, SeamReport before, SeamReport after) = await Task.Run(() =>
            {
                SeamReport b = SeamMetrics.Compute(source);
                ImageBuffer r = SeamlessProcessor.Process(source, p, token);
                SeamReport a = SeamMetrics.Compute(r);
                return (r, b, a);
            }, token);
            stopwatch.Stop();

            if (token.IsCancellationRequested)
                return;

            ApplyPreview(result, before, after, stopwatch.ElapsedMilliseconds, cropApplied);
        }
        catch (OperationCanceledException)
        {
            // 预期路径：用户又改了参数，本次结果已作废
        }
        catch (Exception ex)
        {
            SetStatus($"预览失败：{ex.Message}", isError: true);
        }
    }

    /// <summary>把处理结果贴到画布上，并刷新状态栏。</summary>
    private void ApplyPreview(ImageBuffer result, SeamReport before, SeamReport after, long elapsedMs, bool cropApplied)
    {
        BitmapSource bitmap = ImageIO.ToBitmapSource(result);

        RebuildTileSurface(bitmap, result.Width, result.Height);
        RebuildEdgeLines(result.Width, result.Height);

        if (_pendingFit)
        {
            FitToView();
            _pendingFit = false;
        }

        UpdateStatus(result, before, after, elapsedMs, cropApplied);
    }

    /// <summary>
    /// 重建 3×3 平铺面：9 个 Image 共享同一张 BitmapSource。
    /// 用元素摆放而不是 ImageBrush 平铺——brush 的 Viewport 在各版本上表现不一致，
    /// 元素定位可以保证第 2、3 块正好贴在第 1 块的整数像素边界上。
    /// </summary>
    private void RebuildTileSurface(BitmapSource bitmap, int imageWidth, int imageHeight)
    {
        TileSurfaceLayer.Children.Clear();
        TileSurfaceLayer.Width = imageWidth * TileRepeat;
        TileSurfaceLayer.Height = imageHeight * TileRepeat;

        for (int ty = 0; ty < TileRepeat; ty++)
        {
            for (int tx = 0; tx < TileRepeat; tx++)
            {
                var tile = new Image
                {
                    Source = bitmap,
                    Width = imageWidth,
                    Height = imageHeight,
                    Stretch = Stretch.Fill,
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(tile, tx * imageWidth);
                Canvas.SetTop(tile, ty * imageHeight);
                TileSurfaceLayer.Children.Add(tile);
            }
        }

        _contentWidth = TileSurfaceLayer.Width;
        _contentHeight = TileSurfaceLayer.Height;
    }

    // ======================================================================
    // ③ 画布：平铺边界线 / 缩放 / 平移 / 背景
    // ======================================================================

    /// <summary>重建平铺边界线：内部 4 条 + 外框 1 个，线宽在缩放宽高时统一补偿。</summary>
    private void RebuildEdgeLines(int imageWidth, int imageHeight)
    {
        EdgeLayer.Children.Clear();
        EdgeLayer.Width = imageWidth * TileRepeat;
        EdgeLayer.Height = imageHeight * TileRepeat;

        double totalW = EdgeLayer.Width;
        double totalH = EdgeLayer.Height;

        for (int i = 1; i < TileRepeat; i++)
        {
            var vertical = new Line
            {
                X1 = imageWidth * i,
                Y1 = 0,
                X2 = imageWidth * i,
                Y2 = totalH,
                Stroke = EdgeStroke,
            };
            EdgeLayer.Children.Add(vertical);
        }

        for (int i = 1; i < TileRepeat; i++)
        {
            var horizontal = new Line
            {
                X1 = 0,
                Y1 = imageHeight * i,
                X2 = totalW,
                Y2 = imageHeight * i,
                Stroke = EdgeStroke,
            };
            EdgeLayer.Children.Add(horizontal);
        }

        var outline = new Rectangle
        {
            Width = totalW,
            Height = totalH,
            Stroke = EdgeStroke,
            StrokeDashArray = new DoubleCollection(new[] { 4.0, 4.0 }),
        };
        EdgeLayer.Children.Add(outline);

        EdgeLayer.Visibility = TileEdgeCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ApplyTransform();
    }

    /// <summary>把当前缩放/平移写进渲染变换，并补偿边界线宽度。</summary>
    private void ApplyTransform()
    {
        double tx = _translateX;
        double ty = _translateY;

        // 100% 时把平移取整，保证 1:1 是真正的像素对齐（否则半像素偏移会让画面发虚）
        if (Math.Abs(_scale - 1.0) < 1e-6)
        {
            tx = Math.Round(tx);
            ty = Math.Round(ty);
        }

        ContentScale.ScaleX = _scale;
        ContentScale.ScaleY = _scale;
        ContentTranslate.X = tx;
        ContentTranslate.Y = ty;

        double stroke = 1.0 / Math.Max(_scale, 1e-6);
        foreach (UIElement child in EdgeLayer.Children)
        {
            if (child is Shape shape)
                shape.StrokeThickness = stroke;
        }

        ZoomText.Text = $"{_scale * 100:F0}%";
    }

    /// <summary>缩放到刚好容下整块 3×3 平铺。</summary>
    private void FitToView()
    {
        if (_contentWidth <= 0 || _contentHeight <= 0)
            return;

        double hostW = CanvasHost.ActualWidth;
        double hostH = CanvasHost.ActualHeight;
        if (hostW <= 1 || hostH <= 1)
            return;

        double sx = Math.Max(1.0, hostW - FitMargin) / _contentWidth;
        double sy = Math.Max(1.0, hostH - FitMargin) / _contentHeight;
        _scale = Math.Clamp(Math.Min(sx, sy), MinScale, MaxScale);
        CenterContent();
    }

    /// <summary>保持当前缩放，把内容居中。</summary>
    private void CenterContent()
    {
        _translateX = (CanvasHost.ActualWidth - (_contentWidth * _scale)) / 2.0;
        _translateY = (CanvasHost.ActualHeight - (_contentHeight * _scale)) / 2.0;
        ApplyTransform();
    }

    private void ZoomOneToOneButton_Click(object sender, RoutedEventArgs e)
    {
        _scale = 1.0;
        _autoFit = false;
        CenterContent();
    }

    private void ZoomFitButton_Click(object sender, RoutedEventArgs e)
    {
        _autoFit = true;
        FitToView();
    }

    private void ZoomCenterButton_Click(object sender, RoutedEventArgs e)
    {
        _autoFit = false;
        CenterContent();
    }

    private void CanvasHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_autoFit && _contentWidth > 0)
            FitToView();
    }

    private void CanvasHost_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_contentWidth <= 0)
            return;

        Point anchor = e.GetPosition(CanvasHost);
        double factor = Math.Pow(1.15, e.Delta / 120.0);
        double newScale = Math.Clamp(_scale * factor, MinScale, MaxScale);
        if (Math.Abs(newScale - _scale) < 1e-9)
            return;

        // 以光标为锚点缩放：锚点处的内容坐标保持不变
        double ratio = newScale / _scale;
        _translateX = anchor.X - ((anchor.X - _translateX) * ratio);
        _translateY = anchor.Y - ((anchor.Y - _translateY) * ratio);
        _scale = newScale;
        _autoFit = false;
        ApplyTransform();
        e.Handled = true;
    }

    private void CanvasHost_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle)
            return;

        _isPanning = true;
        _panOrigin = e.GetPosition(CanvasHost);
        _panBaseX = _translateX;
        _panBaseY = _translateY;
        _autoFit = false;
        CanvasHost.CaptureMouse();
        CanvasHost.Cursor = Cursors.ScrollAll;
        e.Handled = true;
    }

    private void CanvasHost_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isPanning)
            return;

        Point now = e.GetPosition(CanvasHost);
        _translateX = _panBaseX + (now.X - _panOrigin.X);
        _translateY = _panBaseY + (now.Y - _panOrigin.Y);
        ApplyTransform();
    }

    private void CanvasHost_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || !_isPanning)
            return;
        EndPan();
        e.Handled = true;
    }

    private void CanvasHost_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_isPanning)
            EndPan();
    }

    private void EndPan()
    {
        _isPanning = false;
        CanvasHost.Cursor = Cursors.Arrow;
        if (Mouse.Captured == CanvasHost)
            CanvasHost.ReleaseMouseCapture();
    }

    private void BackdropCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiReady)
            return;

        CanvasHost.Background = BackdropCombo.SelectedIndex switch
        {
            1 => Brushes.Black,
            2 => Brushes.White,
            _ => (Brush)FindResource("CheckerBrush"),
        };
    }

    private void TileEdgeCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!_uiReady)
            return;
        EdgeLayer.Visibility = TileEdgeCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    // ======================================================================
    // ④ 参数面板
    // ======================================================================

    /// <summary>把界面控件读成参数对象。数值非法时回退到默认值（输入框本身不拦非法字符）。</summary>
    private SeamlessParams ReadParams()
    {
        return new SeamlessParams
        {
            Axis = AxisCombo.SelectedIndex switch
            {
                1 => SeamlessAxis.Horizontal,
                2 => SeamlessAxis.Vertical,
                _ => SeamlessAxis.Both,
            },
            Mode = ModeCombo.SelectedIndex == 1 ? SeamlessMode.Roll : SeamlessMode.Ramp,
            FadePercent = FadeSlider.Value,
            Offset = OffsetCombo.SelectedIndex switch
            {
                1 => OffsetKind.Half,
                2 => OffsetKind.None,
                3 => OffsetKind.Manual,
                _ => OffsetKind.Search,
            },
            ManualDy = ParseInt(DyBox.Text, 0),
            ManualDx = ParseInt(DxBox.Text, 0),
            CorePercent = ParseDouble(CoreBox.Text, 0.6),
            FeatherLoPercent = ParseDouble(FeatherLoBox.Text, 8.0),
            FeatherHiPercent = ParseDouble(FeatherHiBox.Text, 1.8),
            SigmaLoPercent = ParseDouble(SigmaLoBox.Text, 1.0),
            CropDuplicate = CropDupCheck.IsChecked == true,
        };
    }

    /// <summary>任意参数变化统一入口。</summary>
    private void Param_Changed(object sender, RoutedEventArgs e)
    {
        if (!_uiReady)
            return;
        UpdateParamEnabling();
        RequestPreview();
    }

    private void OffsetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiReady)
            return;
        UpdateParamEnabling();
        RequestPreview();
    }

    private void FadeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_uiReady)
            return;
        UpdateFadeValueText();
        RequestPreview();
    }

    private void AdvancedBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_uiReady)
            return;
        RequestPreview();
    }

    /// <summary>过渡宽度显示：0 视为自动。</summary>
    private void UpdateFadeValueText()
    {
        FadeValueText.Text = FadeSlider.Value < 0.5
            ? "自动"
            : $"{FadeSlider.Value:F0}%";
    }

    /// <summary>按修复模式启用/禁用两组参数——避免让用户调一个不生效的旋钮。</summary>
    private void UpdateParamEnabling()
    {
        bool roll = ModeCombo.SelectedIndex == 1;

        // 禁用 + 降透明度：只靠 IsEnabled 的默认模板对 TextBlock 不生效，会看起来仍可操作
        FadeRow.IsEnabled = !roll;
        FadeRow.Opacity = roll ? 0.45 : 1.0;
        OffsetPanel.IsEnabled = roll;
        OffsetPanel.Opacity = roll ? 1.0 : 0.45;
        RollAdvancedPanel.IsEnabled = roll;
        RollAdvancedPanel.Opacity = roll ? 1.0 : 0.45;

        ManualOffsetPanel.Visibility = roll && OffsetCombo.SelectedIndex == 3
            ? Visibility.Visible
            : Visibility.Collapsed;

        AdvancedHintText.Text = roll
            ? "重定位：环绕平移后按频段羽化，会把内容搬到边界上。"
            : "以下仅「重定位」模式生效，当前为平滑校正，这些值不参与计算。";
    }

    private void ResetAdvancedButton_Click(object sender, RoutedEventArgs e)
    {
        AxisCombo.SelectedIndex = 0;
        ModeCombo.SelectedIndex = 0;
        FadeSlider.Value = SeamlessParams.DefaultFadePercent;
        OffsetCombo.SelectedIndex = 0;
        DyBox.Text = "0";
        DxBox.Text = "0";
        CoreBox.Text = "0.6";
        FeatherLoBox.Text = "8";
        FeatherHiBox.Text = "1.8";
        SigmaLoBox.Text = "1";
        CropDupCheck.IsChecked = true;

        UpdateParamEnabling();
        UpdateFadeValueText();
        RequestPreview(immediate: true);
    }

    // ======================================================================
    // ⑤ 导出
    // ======================================================================

    private async void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        if (_imagePath is null)
        {
            SetStatus("请先加载一张图片", isError: true);
            return;
        }

        var dialog = new OpenFolderDialog { Title = "选择导出文件夹" };
        if (dialog.ShowDialog(this) != true)
            return;

        SeamlessParams p = ReadParams();
        string sourcePath = _imagePath;
        string extension = ImageIO.ExportExtensionFor(sourcePath);
        string baseName = Path.GetFileNameWithoutExtension(sourcePath) + "_seamless";
        string targetPath = BuildUniquePath(dialog.FolderName, baseName, extension);

        ExportButton.IsEnabled = false;
        SetStatus("正在按原图分辨率处理…");

        try
        {
            var stopwatch = Stopwatch.StartNew();
            // 导出走全分辨率：重新解码源文件，用完即释放，避免全尺寸浮点缓冲常驻内存
            (int outWidth, int outHeight) = await Task.Run(() =>
            {
                ImageBuffer full = ImageIO.Load(sourcePath);
                ImageBuffer source = p.CropDuplicate && (_dupRows > 0 || _dupCols > 0)
                    ? full.CropTrailing(_dupRows, _dupCols)
                    : full;
                ImageBuffer result = SeamlessProcessor.Process(source, p);
                ImageIO.Save(result, targetPath);
                return (result.Width, result.Height);
            });
            stopwatch.Stop();

            ExportHintText.Text = $"已导出：{Path.GetFileName(targetPath)}";
            SetStatus($"已导出 {Path.GetFileName(targetPath)}"
                      + $"（{outWidth}×{outHeight}，{stopwatch.ElapsedMilliseconds}ms）"
                      + $" → {dialog.FolderName}");
        }
        catch (Exception ex)
        {
            SetStatus($"导出失败：{ex.Message}", isError: true);
        }
        finally
        {
            ExportButton.IsEnabled = true;
        }
    }

    /// <summary>目标文件已存在时追加序号，避免覆盖用户已有文件。</summary>
    private static string BuildUniquePath(string folder, string baseName, string extension)
    {
        string candidate = Path.Combine(folder, baseName + extension);
        int index = 2;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(folder, $"{baseName} ({index}){extension}");
            index++;
        }
        return candidate;
    }

    // ======================================================================
    // ⑥ 辅助
    // ======================================================================

    /// <summary>取预览用的源图（是否裁假补边由参数决定）。</summary>
    private ImageBuffer SelectPreviewSource(bool crop) =>
        crop ? _previewCropped ?? _previewImage! : _previewImage!;

    /// <summary>刷新状态栏：尺寸 + 两个方向的接缝 ratio 变化 + 耗时。</summary>
    private void UpdateStatus(ImageBuffer result, SeamReport before, SeamReport after, long elapsedMs, bool cropApplied)
    {
        string sizeText = $"{result.Width}×{result.Height}";
        if (cropApplied)
            sizeText += $"（原图 {_sourceWidth}×{_sourceHeight}，裁掉复制边 {_dupRows} 行 / {_dupCols} 列）";

        string text = $"{sizeText}   "
                      + $"左右 {before.Horizontal.Ratio:F2} → {after.Horizontal.Ratio:F2}   "
                      + $"上下 {before.Vertical.Ratio:F2} → {after.Vertical.Ratio:F2}   "
                      + $"{elapsedMs}ms";

        double worst = after.WorstRatio;
        bool warn = worst > RatioWarnThreshold;
        if (warn)
            text += $"   ⚠ 接缝仍为画面内部变化 {worst:F1} 倍，建议改用「重定位」";

        SetStatus(text, isError: false, isWarning: warn);
    }

    /// <summary>写状态栏。isError 用红色，isWarning 用普通色但带提示符号。</summary>
    private void SetStatus(string text, bool isError = false, bool isWarning = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = isError
            ? (Brush)FindResource("DangerBrush")
            : isWarning
                ? (Brush)FindResource("TextBrush")
                : (Brush)FindResource("TextMutedBrush");
    }

    /// <summary>解析整数（失败回退默认值）。</summary>
    private static int ParseInt(string text, int fallback) =>
        int.TryParse(text.Trim(), out int value) ? value : fallback;

    /// <summary>解析浮点（失败回退默认值，负数按 0 处理）。必须用固定区域性：中文系统下小数点是「.」但部分区域是「,」。</summary>
    private static double ParseDouble(string text, double fallback)
    {
        if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
            return fallback;
        return value < 0 ? 0 : value;
    }

    /// <summary>窗口关闭时取消后台任务，避免任务在窗口销毁后回写控件。</summary>
    protected override void OnClosed(EventArgs e)
    {
        _processCts?.Cancel();
        base.OnClosed(e);
    }
}
