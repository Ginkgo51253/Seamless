/// SeamlessProcessor.cs
/// ===================
/// 接缝修正的全部算法。两种模式：
///   · Ramp（平滑校正）：逐行/列的加性修正，接缝精确归零，画面内容一字不动。
///   · Roll（重定位）：环绕平移 + 差异场分频羽化，靠搬内容换结构性衔接。
/// 数值口径与上级目录的 Python 参考实现（seamless_addfix.py / seamless_tiler.py）一致。
/// 本文件不做任何 I/O，也不引用任何 WPF 类型。
///
/// 性能取向：内层循环全部去掉了取模（环面下标预计算成表），行/列之间互不依赖，
/// 因此外层按行（或列）并行——实时预览需要这个。

using System.Threading.Tasks;

namespace Seamless.Core;

/// <summary>接缝修正算法入口。所有公开方法都是纯函数（不改动传入的缓冲）。</summary>
public static class SeamlessProcessor
{
    /// <summary>假补边检测的最大裁切条宽（px），防止把正常图误裁。</summary>
    public const int MaxCropStrip = 4;

    /// <summary>裁切后允许的最小边长，低于此值不再继续裁。</summary>
    public const int MinSide = 16;

    /// <summary>重定位：贴边全替换带的最小宽度（px）。</summary>
    private const double MinBandPx = 1.0;

    /// <summary>重定位：用几遍盒式模糊近似高斯，总方差匹配目标 sigma。</summary>
    private const int BlurPasses = 3;

    /// <summary>低于这个像素数的图不做并行，避免线程调度开销大于收益。</summary>
    private const int ParallelThresholdPixels = 65536;

    // ======================================================================
    // 假补边检测
    // ======================================================================

    /// <summary>
    /// 检测「末尾行/列是对首行/列的整行复制」这种假无缝边。
    /// 这种边会让端差恒为 0，骗过所有质量判断，所以默认裁掉。
    /// </summary>
    /// <param name="img">待检测图像。</param>
    /// <returns>需要从底部裁掉的行数、从右侧裁掉的列数。</returns>
    public static (int Rows, int Cols) DetectDuplicateBorder(ImageBuffer img)
    {
        ArgumentNullException.ThrowIfNull(img);

        int h = img.Height;
        int w = img.Width;
        int rows = 0;
        int cols = 0;

        while (cols < MaxCropStrip && w - cols > MinSide)
        {
            if (!ColumnEquals(img, 0, w - 1 - cols))
                break;
            cols++;
        }

        while (rows < MaxCropStrip && h - rows > MinSide)
        {
            if (!RowEquals(img, 0, h - 1 - rows))
                break;
            rows++;
        }

        return (rows, cols);
    }

    /// <summary>比较两列是否逐像素完全相同（含 alpha）。</summary>
    private static bool ColumnEquals(ImageBuffer img, int colA, int colB)
    {
        int channels = ImageBuffer.Channels;
        for (int y = 0; y < img.Height; y++)
        {
            int rowBase = y * img.Width * channels;
            for (int c = 0; c < channels; c++)
            {
                if (img.Data[rowBase + (colA * channels) + c] != img.Data[rowBase + (colB * channels) + c])
                    return false;
            }
        }
        return true;
    }

    /// <summary>比较两行是否逐像素完全相同（含 alpha）。</summary>
    private static bool RowEquals(ImageBuffer img, int rowA, int rowB)
    {
        int length = img.Width * ImageBuffer.Channels;
        int baseA = rowA * length;
        int baseB = rowB * length;
        for (int i = 0; i < length; i++)
        {
            if (img.Data[baseA + i] != img.Data[baseB + i])
                return false;
        }
        return true;
    }

    // ======================================================================
    // 主流程
    // ======================================================================

    /// <summary>
    /// 按参数做接缝修正，返回新缓冲（传入的 src 不会被修改）。
    /// 注意：本方法**不**处理假补边裁切——裁切由调用方先做
    /// （DetectDuplicateBorder + CropTrailing），这样预览与导出可各自复用已裁好的缓存。
    /// </summary>
    /// <param name="src">源图。</param>
    /// <param name="p">参数。</param>
    /// <param name="token">取消令牌，用于长任务中断。</param>
    public static ImageBuffer Process(ImageBuffer src, SeamlessParams p, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(src);
        ArgumentNullException.ThrowIfNull(p);

        var work = src.Clone();
        if (work.Width < MinSide || work.Height < MinSide)
            return work;

        if (p.Mode == SeamlessMode.Ramp)
        {
            // 与 Python 版一致：Both 先修上下再修左右（AXES["both"] == (0, 1)）
            if (p.Axis != SeamlessAxis.Horizontal)
                ApplyRampY(work, FadePixels(work.Height, p.FadePercent), token);
            if (p.Axis != SeamlessAxis.Vertical)
                ApplyRampX(work, FadePixels(work.Width, p.FadePercent), token);
        }
        else
        {
            ApplyRoll(work, p, token);
        }

        return work;
    }

    /// <summary>把 FadePercent 换算成像素宽度；0 视为自动（15%）。</summary>
    /// <param name="axisLength">该轴的长度（左右方向取宽，上下方向取高）。</param>
    /// <param name="fadePercent">参数值；0 = 自动。</param>
    public static double FadePixels(int axisLength, double fadePercent)
    {
        double percent = fadePercent > 0 ? fadePercent : SeamlessParams.AutoFadePercent;
        return axisLength * percent / 100.0;
    }

    // ======================================================================
    // Ramp（平滑校正）
    // ======================================================================

    /// <summary>
    /// 构造长度 n 的修正窗：左端 +0.5 → 内部 0 → 右端 -0.5，两端各用升余弦过渡。
    /// 端点取值保证 out[0] 与 out[n-1] 恰好相等（都等于两端中值）。
    /// </summary>
    /// <param name="n">轴长度。</param>
    /// <param name="feather">过渡带宽度（px），会被夹到 [1, n/2-1]。</param>
    public static double[] BuildRamp(int n, double feather)
    {
        var r = new double[n];
        int limit = (n / 2) - 1;
        if (limit < 1)
            return r;

        double f = Math.Min(Math.Max(feather, 1.0), limit);
        for (int t = 0; t < n; t++)
        {
            if (t < f)
                r[t] = 0.5 * Math.Cos(Math.PI * t / (2.0 * f));
            else if (t >= n - f)
                r[t] = -0.5 * Math.Cos(Math.PI * (n - 1 - t) / (2.0 * f));
        }
        return r;
    }

    /// <summary>沿 X 轴（左右）做加性修正：每行两端列差被摊到该行两端过渡带内。</summary>
    private static void ApplyRampX(ImageBuffer img, double feather, CancellationToken token)
    {
        int h = img.Height;
        int w = img.Width;
        int channels = ImageBuffer.Channels;
        int rowStride = w * channels;
        double[] r = BuildRamp(w, feather);
        float[] d = img.Data;

        RunRange(h, img.PixelCount, token, y =>
        {
            int rowBase = y * rowStride;
            for (int c = 0; c < channels; c++)
            {
                double delta = d[rowBase + ((w - 1) * channels) + c] - d[rowBase + c];
                if (delta == 0.0)
                    continue;

                for (int x = 0; x < w; x++)
                    d[rowBase + (x * channels) + c] += (float)(r[x] * delta);
            }
        });
    }

    /// <summary>沿 Y 轴（上下）做加性修正：每列两端行差被摊到该列两端过渡带内。</summary>
    private static void ApplyRampY(ImageBuffer img, double feather, CancellationToken token)
    {
        int h = img.Height;
        int w = img.Width;
        int channels = ImageBuffer.Channels;
        int rowStride = w * channels;
        double[] r = BuildRamp(h, feather);
        float[] d = img.Data;

        RunRange(w, img.PixelCount, token, x =>
        {
            int colBase = x * channels;
            for (int c = 0; c < channels; c++)
            {
                double delta = d[colBase + ((h - 1) * rowStride) + c] - d[colBase + c];
                if (delta == 0.0)
                    continue;

                for (int y = 0; y < h; y++)
                    d[colBase + (y * rowStride) + c] += (float)(r[y] * delta);
            }
        });
    }

    // ======================================================================
    // Roll（重定位）
    // ======================================================================

    /// <summary>重定位主流程：求平移 → 算差异场 → 分频 → 按环面权重加回去。</summary>
    private static void ApplyRoll(ImageBuffer img, SeamlessParams p, CancellationToken token)
    {
        int h = img.Height;
        int w = img.Width;
        int channels = ImageBuffer.Channels;
        int rowStride = w * channels;
        int s = Math.Min(h, w);

        double band = Math.Max(MinBandPx, s * p.CorePercent / 100.0);
        double featherLo = Math.Max(0.0, s * p.FeatherLoPercent / 100.0);
        double featherHi = Math.Max(0.0, s * p.FeatherHiPercent / 100.0);
        double sigmaLo = Math.Max(0.0, s * p.SigmaLoPercent / 100.0);

        (int dy, int dx) = ResolveOffset(img, p);
        if (p.Axis == SeamlessAxis.Horizontal)
            dy = 0;
        else if (p.Axis == SeamlessAxis.Vertical)
            dx = 0;

        // ---- 差异场 D = roll(I, offset) - I ----
        var srcRowOffset = new int[h];
        var srcColOffset = new int[w];
        for (int y = 0; y < h; y++)
            srcRowOffset[y] = Mod(y - dy, h) * rowStride;
        for (int x = 0; x < w; x++)
            srcColOffset[x] = Mod(x - dx, w) * channels;

        int pixels = img.PixelCount * channels;
        float[] diff = new float[pixels];
        float[] data = img.Data;

        RunRange(h, img.PixelCount, token, y =>
        {
            int srcRow = srcRowOffset[y];
            int dstRow = y * rowStride;
            for (int x = 0; x < w; x++)
            {
                int srcIdx = srcRow + srcColOffset[x];
                int dstIdx = dstRow + (x * channels);
                for (int c = 0; c < channels; c++)
                    diff[dstIdx + c] = data[srcIdx + c] - data[dstIdx + c];
            }
        });

        // ---- 分频：D_lo = 低通(D)， D_hi = D - D_lo ----
        float[] diffLo;
        float[] diffHi;
        if (sigmaLo > 0.5)
        {
            diffLo = BoxBlurPeriodic(diff, h, w, sigmaLo, token);
            diffHi = new float[pixels];
            for (int i = 0; i < pixels; i++)
                diffHi[i] = diff[i] - diffLo[i];
        }
        else
        {
            diffLo = diff;
            diffHi = new float[pixels];
        }

        // ---- 环面权重：低频用宽过渡带，高频用窄过渡带 ----
        double loFeather = ClampFeather(featherLo, h, w, band);
        double hiFeather = ClampFeather(featherHi, h, w, band);
        double[] wxLo = EdgeWeight1D(w, band, loFeather);
        double[] wyLo = EdgeWeight1D(h, band, loFeather);
        double[] wxHi = EdgeWeight1D(w, band, hiFeather);
        double[] wyHi = EdgeWeight1D(h, band, hiFeather);

        bool useX = p.Axis != SeamlessAxis.Vertical;
        bool useY = p.Axis != SeamlessAxis.Horizontal;

        // ---- out = I + M_lo*D_lo + M_hi*D_hi ----
        RunRange(h, img.PixelCount, token, y =>
        {
            double loY = useY ? wyLo[y] : 0.0;
            double hiY = useY ? wyHi[y] : 0.0;
            int rowBase = y * rowStride;
            for (int x = 0; x < w; x++)
            {
                double loX = useX ? wxLo[x] : 0.0;
                double hiX = useX ? wxHi[x] : 0.0;
                double mLo = 1.0 - ((1.0 - loX) * (1.0 - loY));
                double mHi = 1.0 - ((1.0 - hiX) * (1.0 - hiY));
                if (mLo == 0.0 && mHi == 0.0)
                    continue;

                int idx = rowBase + (x * channels);
                for (int c = 0; c < channels; c++)
                    data[idx + c] += (float)((mLo * diffLo[idx + c]) + (mHi * diffHi[idx + c]));
            }
        });
    }

    /// <summary>过渡带不能超过半幅，否则环绕权重会自重叠。</summary>
    private static double ClampFeather(double feather, int h, int w, double band)
    {
        double limit = (Math.Max(h, w) * 0.5) - band - 1.0;
        if (limit < 0)
            limit = 0;
        return Math.Min(feather, limit);
    }

    /// <summary>
    /// 一维环面边界权重：距边界 band 内为 1，再向内用升余弦降到 0。
    /// 距离按环面取 min(i, n-i)，因此两条边对称处理。
    /// </summary>
    /// <param name="n">轴长度。</param>
    /// <param name="band">贴边全权重带宽度（px）。</param>
    /// <param name="feather">向内衰减的过渡宽度（px），0 表示硬切。</param>
    public static double[] EdgeWeight1D(int n, double band, double feather)
    {
        var wgt = new double[n];
        for (int i = 0; i < n; i++)
        {
            int dist = Math.Min(i, n - i);
            if (feather <= 1e-9)
            {
                wgt[i] = dist <= band ? 1.0 : 0.0;
                continue;
            }
            double t = (dist - band) / feather;
            if (t < 0) t = 0;
            if (t > 1) t = 1;
            wgt[i] = 0.5 * (1.0 + Math.Cos(Math.PI * t));
        }
        return wgt;
    }

    /// <summary>按参数决定平移量。单轴方向另一分量由调用方清零。</summary>
    private static (int Dy, int Dx) ResolveOffset(ImageBuffer img, SeamlessParams p)
    {
        switch (p.Offset)
        {
            case OffsetKind.None:
                return (0, 0);
            case OffsetKind.Half:
                return (img.Height / 2, img.Width / 2);
            case OffsetKind.Manual:
                return (p.ManualDy, p.ManualDx);
            default:
                return BestOffset(img, p.OffsetTolerance);
        }
    }

    /// <summary>
    /// 搜索边界跳变最小的环绕平移。两个方向可分离（总代价 = 行代价 + 列代价），
    /// 因此只需各算一次相邻差表即可拿到全局最优。
    /// </summary>
    /// <param name="img">源图。</param>
    /// <param name="tolerance">在最优值的多少倍以内算「接近最优」，这些候选里挑平移量最小的。</param>
    public static (int Dy, int Dx) BestOffset(ImageBuffer img, double tolerance)
    {
        ArgumentNullException.ThrowIfNull(img);
        (double[] hcol, double[] vrow) = OffsetCurves(img);
        int dx = PickIndex(hcol, tolerance);
        int dy = PickIndex(vrow, tolerance);
        return (dy, dx);
    }

    /// <summary>
    /// 计算每个 dx / dy 对应的边界跳变量。
    /// hcol[dx] = 平移 dx 后新接缝两侧的平均绝对差；vrow 同理。
    /// </summary>
    public static (double[] HCol, double[] VRow) OffsetCurves(ImageBuffer img)
    {
        ArgumentNullException.ThrowIfNull(img);

        int h = img.Height;
        int w = img.Width;
        int channels = ImageBuffer.Channels;
        int rowStride = w * channels;
        float[] d = img.Data;

        var adjCol = new double[w];
        var adjRow = new double[h];

        // 每列与其左邻列的平均绝对差（环绕）
        for (int y = 0; y < h; y++)
        {
            int rowBase = y * rowStride;
            for (int x = 0; x < w; x++)
            {
                int prevX = x == 0 ? (w - 1) * channels : (x - 1) * channels;
                double sum = 0;
                for (int c = 0; c < channels; c++)
                    sum += Math.Abs(d[rowBase + (x * channels) + c] - d[rowBase + prevX + c]);
                adjCol[x] += sum / channels;
            }
        }

        // 每行与其上一行的平均绝对差（环绕）
        for (int y = 0; y < h; y++)
        {
            int rowBase = y * rowStride;
            int prevRow = (y == 0 ? h - 1 : y - 1) * rowStride;
            double sum = 0;
            for (int i = 0; i < rowStride; i++)
                sum += Math.Abs(d[rowBase + i] - d[prevRow + i]);
            adjRow[y] = sum / rowStride;
        }

        var hcol = new double[w];
        for (int dx = 0; dx < w; dx++)
            hcol[dx] = adjCol[Mod(-dx, w)] / h;

        var vrow = new double[h];
        for (int dy = 0; dy < h; dy++)
            vrow[dy] = adjRow[Mod(-dy, h)];

        return (hcol, vrow);
    }

    /// <summary>在代价曲线上取最优下标：先筛出「接近最优」的候选，再挑平移量最小的。</summary>
    private static int PickIndex(double[] curve, double tolerance)
    {
        int n = curve.Length;
        double lo = double.MaxValue;
        for (int i = 0; i < n; i++)
            lo = Math.Min(lo, curve[i]);

        double tol = Math.Max(tolerance, 1.0);
        double threshold = (lo * tol) + 1e-9;
        int best = 0;
        double bestDist = double.MaxValue;
        for (int i = 0; i < n; i++)
        {
            if (curve[i] > threshold)
                continue;
            double dist = Math.Abs(i - (n / 2.0));
            if (dist < bestDist)
            {
                bestDist = dist;
                best = i;
            }
        }
        return best;
    }

    /// <summary>
    /// 周期性盒式模糊（多遍叠加近似高斯），用于把差异场拆成低频/高频两部分。
    /// 用盒式而非真高斯：环面下盒式是 O(1)/像素的滑窗，大图不会卡住。
    /// </summary>
    /// <param name="src">交错像素数据。</param>
    /// <param name="h">高度。</param>
    /// <param name="w">宽度。</param>
    /// <param name="sigma">目标高斯 sigma（px）。</param>
    /// <param name="token">取消令牌。</param>
    public static float[] BoxBlurPeriodic(float[] src, int h, int w, double sigma, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(src);

        // 3 遍长度为 k 的盒式模糊，总方差 = 3*(k²-1)/12，令其等于 sigma²
        int size = (int)Math.Round(Math.Sqrt((4.0 * sigma * sigma) + 1.0));
        if (size % 2 == 0)
            size++;
        if (size < 3)
            size = 3;

        var current = (float[])src.Clone();
        var temp = new float[src.Length];
        for (int pass = 0; pass < BlurPasses; pass++)
        {
            BoxBlurHorizontal(current, temp, h, w, size, token);
            BoxBlurVertical(temp, current, h, w, size, token);
        }
        return current;
    }

    /// <summary>水平方向环面盒式模糊（滑窗和，下标表预计算避免逐像素取模）。</summary>
    private static void BoxBlurHorizontal(float[] src, float[] dst, int h, int w, int size, CancellationToken token)
    {
        int half = size / 2;
        int channels = ImageBuffer.Channels;
        int rowStride = w * channels;

        var prevIdx = new int[w];
        var nextIdx = new int[w];
        for (int x = 0; x < w; x++)
        {
            prevIdx[x] = Mod(x - half, w) * channels;
            nextIdx[x] = Mod(x + half + 1, w) * channels;
        }

        var headIdx = new int[size];
        for (int k = 0; k < size; k++)
            headIdx[k] = Mod(k - half, w) * channels;

        RunRange(h, (long)h * w * channels, token, y =>
        {
            int rowBase = y * rowStride;
            for (int c = 0; c < channels; c++)
            {
                double sum = 0;
                for (int k = 0; k < size; k++)
                    sum += src[rowBase + headIdx[k] + c];

                for (int x = 0; x < w; x++)
                {
                    dst[rowBase + (x * channels) + c] = (float)(sum / size);
                    sum -= src[rowBase + prevIdx[x] + c];
                    sum += src[rowBase + nextIdx[x] + c];
                }
            }
        });
    }

    /// <summary>垂直方向环面盒式模糊（滑窗和，行下标表预计算）。</summary>
    private static void BoxBlurVertical(float[] src, float[] dst, int h, int w, int size, CancellationToken token)
    {
        int half = size / 2;
        int channels = ImageBuffer.Channels;
        int rowStride = w * channels;

        var prevRow = new int[h];
        var nextRow = new int[h];
        for (int y = 0; y < h; y++)
        {
            prevRow[y] = Mod(y - half, h) * rowStride;
            nextRow[y] = Mod(y + half + 1, h) * rowStride;
        }

        var headRow = new int[size];
        for (int k = 0; k < size; k++)
            headRow[k] = Mod(k - half, h) * rowStride;

        RunRange(w, (long)h * w * channels, token, x =>
        {
            int colBase = x * channels;
            for (int c = 0; c < channels; c++)
            {
                double sum = 0;
                for (int k = 0; k < size; k++)
                    sum += src[headRow[k] + colBase + c];

                for (int y = 0; y < h; y++)
                {
                    dst[(y * rowStride) + colBase + c] = (float)(sum / size);
                    sum -= src[prevRow[y] + colBase + c];
                    sum += src[nextRow[y] + colBase + c];
                }
            }
        });
    }

    /// <summary>非负取模（C# 的 % 对负数返回负值，环面运算必须用这个）。</summary>
    private static int Mod(int value, int modulus)
    {
        int m = value % modulus;
        return m < 0 ? m + modulus : m;
    }

    /// <summary>
    /// 遍历 0..count-1 的下标；工作量足够大时并行，否则顺序执行。
    /// 每个下标必须只写自己的那一块数据（当前所有调用点都满足）。
    /// </summary>
    /// <param name="count">下标上限。</param>
    /// <param name="workHint">总工作量估算（像素数 × 通道），用于决定是否并行。</param>
    /// <param name="token">取消令牌。</param>
    /// <param name="body">对单个下标的处理。</param>
    private static void RunRange(int count, long workHint, CancellationToken token, Action<int> body)
    {
        if (workHint < ParallelThresholdPixels)
        {
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                body(i);
            }
            return;
        }

        var options = new ParallelOptions { CancellationToken = token };
        Parallel.For(0, count, options, body);
    }
}
