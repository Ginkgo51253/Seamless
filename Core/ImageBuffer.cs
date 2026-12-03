/// ImageBuffer.cs
/// ===============
/// 全应用唯一的图像数据载体：交错 BGRA、float、值域 [0,1]。
/// 通道顺序刻意与 WPF 的 Bgra32 字节序一致，避免任何解码/编码时再做通道重排。
/// 本文件只负责「装数据」，不含任何算法。

namespace Seamless.Core;

/// <summary>交错 BGRA 浮点图像缓冲。所有算法都在这块 flat 数组上原地或复制运算。</summary>
public sealed class ImageBuffer
{
    /// <summary>通道数量：固定 4（B, G, R, A）。</summary>
    public const int Channels = 4;

    /// <summary>通道下标常量，避免各处写魔数。</summary>
    public const int ChB = 0;
    public const int ChG = 1;
    public const int ChR = 2;
    public const int ChA = 3;

    /// <summary>像素宽度。</summary>
    public int Width { get; }

    /// <summary>像素高度。</summary>
    public int Height { get; }

    /// <summary>原图是否真带透明度（加载后扫描 alpha 通道判定，不是靠格式猜）。</summary>
    public bool HasAlpha { get; }

    /// <summary>交错像素数据，长度 = Width * Height * Channels。</summary>
    public float[] Data { get; }

    /// <summary>创建指定尺寸的空白缓冲（全 0，即全透明黑）。</summary>
    public ImageBuffer(int width, int height, bool hasAlpha)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), $"宽高必须为正：{width}x{height}");

        Width = width;
        Height = height;
        HasAlpha = hasAlpha;
        Data = new float[width * height * Channels];
    }

    /// <summary>像素总数量。</summary>
    public int PixelCount => Width * Height;

    /// <summary>指定像素某通道在 Data 中的下标。调用方负责保证坐标合法。</summary>
    public int Index(int x, int y, int channel) => ((y * Width) + x) * Channels + channel;

    /// <summary>读取像素通道值。</summary>
    public float Get(int x, int y, int channel) => Data[Index(x, y, channel)];

    /// <summary>写入像素通道值（不做钳制，钳制在输出编码阶段统一处理）。</summary>
    public void Set(int x, int y, int channel, float value) => Data[Index(x, y, channel)] = value;

    /// <summary>深拷贝。算法入口一律先拷贝，避免污染调用方缓存的源图。</summary>
    public ImageBuffer Clone()
    {
        var copy = new ImageBuffer(Width, Height, HasAlpha);
        Array.Copy(Data, copy.Data, Data.Length);
        return copy;
    }

    /// <summary>去掉末尾若干行与列（用于裁掉假无缝补边），返回新缓冲。</summary>
    /// <param name="rows">从底部裁掉的行数。</param>
    /// <param name="cols">从右侧裁掉的列数。</param>
    public ImageBuffer CropTrailing(int rows, int cols)
    {
        int newW = Width - cols;
        int newH = Height - rows;
        if (cols <= 0 && rows <= 0)
            return Clone();
        if (newW <= 0 || newH <= 0)
            throw new ArgumentOutOfRangeException(nameof(rows), $"裁切后尺寸非法：{newW}x{newH}");

        var cropped = new ImageBuffer(newW, newH, HasAlpha);
        for (int y = 0; y < newH; y++)
        {
            int srcBase = y * Width * Channels;
            int dstBase = y * newW * Channels;
            Array.Copy(Data, srcBase, cropped.Data, dstBase, newW * Channels);
        }
        return cropped;
    }
}
