/// SeamMetrics.cs
/// ==============
/// 接缝质量量化：把「肉眼看不看得见接缝」变成一个可比较的数。
/// 本文件只做统计，不修改图像。
///
/// 核心指标 ratio = 跨边界的相邻差 / 画面内部的相邻差。
///   ratio ≈ 0  ：接缝处完全连续（平滑校正的目标）
///   ratio ≈ 1  ：接缝的跳变与画面内部任意一条相邻线一样，看不出异常
///   ratio  > 1 ：接缝比画面内部更跳，肉眼可见
/// 只统计 B/G/R 三通道；alpha 恒定不参与，否则会稀释数值。

namespace Seamless.Core;

/// <summary>一个方向的接缝统计结果。</summary>
public readonly record struct SeamStat(double Seam, double Inner, double Ratio);

/// <summary>整图接缝报告（左右 + 上下）。</summary>
public readonly record struct SeamReport(SeamStat Horizontal, SeamStat Vertical)
{
    /// <summary>两个方向里更差的那个 ratio，用于「警告用户」的单一判据。</summary>
    public double WorstRatio => Math.Max(Horizontal.Ratio, Vertical.Ratio);
}

/// <summary>接缝质量统计。</summary>
public static class SeamMetrics
{
    /// <summary>计算整图接缝报告。</summary>
    /// <param name="img">待统计图像。</param>
    public static SeamReport Compute(ImageBuffer img)
    {
        ArgumentNullException.ThrowIfNull(img);

        int h = img.Height;
        int w = img.Width;

        double hSeam = 0;
        double vSeam = 0;
        double hInner = 0;
        double vInner = 0;

        // 左右接缝：第 0 列与第 w-1 列的差
        for (int y = 0; y < h; y++)
            hSeam += ChannelAbsDiff(img, 0, y, w - 1, y);

        // 上下接缝：第 0 行与第 h-1 行的差
        for (int x = 0; x < w; x++)
            vSeam += ChannelAbsDiff(img, x, 0, x, h - 1);

        // 画面内部相邻列 / 相邻行的平均差
        for (int y = 0; y < h; y++)
        {
            for (int x = 1; x < w; x++)
                hInner += ChannelAbsDiff(img, x, y, x - 1, y);
        }

        for (int y = 1; y < h; y++)
        {
            for (int x = 0; x < w; x++)
                vInner += ChannelAbsDiff(img, x, y, x, y - 1);
        }

        // ChannelAbsDiff 返回的已经是三通道平均差，这里只按像素计数归一
        hSeam /= h;
        vSeam /= w;
        hInner /= h * (w - 1);
        vInner /= (h - 1) * w;

        return new SeamReport(
            new SeamStat(hSeam, hInner, Ratio(hSeam, hInner)),
            new SeamStat(vSeam, vInner, Ratio(vSeam, vInner)));
    }

    /// <summary>两像素在 B/G/R 三通道上的平均绝对差。</summary>
    private static double ChannelAbsDiff(ImageBuffer img, int x1, int y1, int x2, int y2)
    {
        double sum = Math.Abs(img.Get(x1, y1, ImageBuffer.ChB) - img.Get(x2, y2, ImageBuffer.ChB))
                     + Math.Abs(img.Get(x1, y1, ImageBuffer.ChG) - img.Get(x2, y2, ImageBuffer.ChG))
                     + Math.Abs(img.Get(x1, y1, ImageBuffer.ChR) - img.Get(x2, y2, ImageBuffer.ChR));
        return sum / 3.0;
    }

    /// <summary>比值的退化保护：内部毫无差异（纯色图）时，接缝无差异即完美。</summary>
    private static double Ratio(double seam, double inner)
    {
        if (inner > 1e-9)
            return seam / inner;
        return seam <= 1e-9 ? 1.0 : double.PositiveInfinity;
    }
}
