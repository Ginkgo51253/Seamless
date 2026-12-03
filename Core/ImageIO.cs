/// ImageIO.cs
/// ==========
/// 文件 ↔ ImageBuffer ↔ BitmapSource 的唯一转换点。
/// 这是 Core 里唯一允许引用 System.Windows.Media(.Imaging) 的文件：
/// 编解码交给系统内置的 WPF 解码器/编码器，不引第三方库、不碰 GDI+。
/// 本文件不做任何接缝算法。

using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Seamless.Core;

/// <summary>图像读写与格式转换。</summary>
public static class ImageIO
{
    /// <summary>预览用的最大边长。超过这个尺寸的图会被降采样再做实时预览。</summary>
    public const int PreviewMaxSide = 2048;

    /// <summary>JPEG 导出质量（1-100）。设 95 以避免二次压缩痕迹明显。</summary>
    private const int JpegQuality = 95;

    /// <summary>支持的导出扩展名（小写，含点）。</summary>
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff",
    };

    /// <summary>
    /// 读取图片文件为 ImageBuffer。
    /// 一切来源格式（索引色 / 灰度 / CMYK / 16bit）都先统一转成 Bgra32 再进算法。
    /// </summary>
    /// <param name="path">图片路径。</param>
    /// <exception cref="FileNotFoundException">文件不存在。</exception>
    /// <exception cref="NotSupportedException">解码器无法识别该格式。</exception>
    public static ImageBuffer Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"找不到图片文件：{path}", path);

        using FileStream stream = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(
            stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);

        if (decoder.Frames.Count == 0)
            throw new NotSupportedException($"该文件不含图像帧：{path}");

        BitmapSource frame = decoder.Frames[0];
        if (frame.Format != PixelFormats.Bgra32)
        {
            var converted = new FormatConvertedBitmap();
            converted.BeginInit();
            converted.Source = frame;
            converted.DestinationFormat = PixelFormats.Bgra32;
            converted.EndInit();
            converted.Freeze();
            frame = converted;
        }

        int w = frame.PixelWidth;
        int h = frame.PixelHeight;
        int stride = w * ImageBuffer.Channels;
        byte[] bytes = new byte[stride * h];
        frame.CopyPixels(bytes, stride, 0);

        var buffer = new ImageBuffer(w, h, hasAlpha: false);
        float[] data = buffer.Data;
        bool hasAlpha = false;
        for (int i = 0; i < bytes.Length; i += ImageBuffer.Channels)
        {
            data[i + ImageBuffer.ChB] = bytes[i + ImageBuffer.ChB] / 255f;
            data[i + ImageBuffer.ChG] = bytes[i + ImageBuffer.ChG] / 255f;
            data[i + ImageBuffer.ChR] = bytes[i + ImageBuffer.ChR] / 255f;
            byte a = bytes[i + ImageBuffer.ChA];
            data[i + ImageBuffer.ChA] = a / 255f;
            if (a != 255)
                hasAlpha = true;
        }

        return hasAlpha ? CopyWithAlphaFlag(buffer) : buffer;
    }

    /// <summary>HasAlpha 只在构造时赋值，这里做一次带标记的复制。</summary>
    private static ImageBuffer CopyWithAlphaFlag(ImageBuffer source)
    {
        var result = new ImageBuffer(source.Width, source.Height, hasAlpha: true);
        Array.Copy(source.Data, result.Data, source.Data.Length);
        return result;
    }

    /// <summary>
    /// 保存 ImageBuffer 到文件。扩展名决定编码器；不支持的扩展名按 PNG 写出。
    /// 无 alpha 的图自动用 Bgr24 编码（体积小一半）。
    /// </summary>
    /// <param name="buffer">待保存图像。</param>
    /// <param name="path">目标路径（父目录必须已存在）。</param>
    public static void Save(ImageBuffer buffer, string path)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        string ext = Path.GetExtension(path).ToLowerInvariant();

        BitmapSource source = ToBitmapSource(buffer);
        BitmapEncoder encoder;
        switch (ext)
        {
            case ".jpg":
            case ".jpeg":
                var jpeg = new JpegBitmapEncoder { QualityLevel = JpegQuality };
                source = new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0);
                encoder = jpeg;
                break;
            case ".bmp":
                encoder = new BmpBitmapEncoder();
                break;
            case ".tif":
            case ".tiff":
                encoder = new TiffBitmapEncoder();
                break;
            default:
                encoder = new PngBitmapEncoder();
                break;
        }

        encoder.Frames.Add(BitmapFrame.Create(source));
        using FileStream stream = File.Create(path);
        encoder.Save(stream);
    }

    /// <summary>给出与源图扩展名一致的导出扩展名；不支持的格式退回 .png。</summary>
    /// <param name="sourcePath">源图路径。</param>
    public static string ExportExtensionFor(string sourcePath)
    {
        string ext = Path.GetExtension(sourcePath).ToLowerInvariant();
        return SupportedExtensions.Contains(ext) ? ext : ".png";
    }

    /// <summary>
    /// 把 ImageBuffer 转成 WPF 可用的 BitmapSource（Bgra32 / 96 DPI）。
    /// 返回的对象已 Freeze，可安全跨线程交给 UI。
    /// </summary>
    public static BitmapSource ToBitmapSource(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        int w = buffer.Width;
        int h = buffer.Height;
        int stride = w * ImageBuffer.Channels;
        byte[] bytes = new byte[stride * h];
        float[] data = buffer.Data;

        for (int i = 0; i < bytes.Length; i += ImageBuffer.Channels)
        {
            bytes[i + ImageBuffer.ChB] = ToByte(data[i + ImageBuffer.ChB]);
            bytes[i + ImageBuffer.ChG] = ToByte(data[i + ImageBuffer.ChG]);
            bytes[i + ImageBuffer.ChR] = ToByte(data[i + ImageBuffer.ChR]);
            bytes[i + ImageBuffer.ChA] = buffer.HasAlpha ? ToByte(data[i + ImageBuffer.ChA]) : (byte)255;
        }

        BitmapSource bitmap = BitmapSource.Create(
            w, h, 96, 96, PixelFormats.Bgra32, null, bytes, stride);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>浮点 [0,1] 转字节，带四舍五入与钳制。</summary>
    private static byte ToByte(float value)
    {
        int v = (int)Math.Round(value * 255.0);
        if (v < 0) return 0;
        if (v > 255) return 255;
        return (byte)v;
    }

    /// <summary>
    /// 降采样到最大边长不超过 maxSide（面积平均）。用于实时预览，导出不走这里。
    /// 尺寸已达标时直接返回传入实例（调用方只读使用，不得修改）。
    /// </summary>
    /// <param name="source">源图。</param>
    /// <param name="maxSide">目标最大边长。</param>
    public static ImageBuffer Downscale(ImageBuffer source, int maxSide)
    {
        ArgumentNullException.ThrowIfNull(source);
        int longest = Math.Max(source.Width, source.Height);
        if (longest <= maxSide)
            return source;

        double scale = (double)maxSide / longest;
        int nw = Math.Max(1, (int)Math.Round(source.Width * scale));
        int nh = Math.Max(1, (int)Math.Round(source.Height * scale));

        var result = new ImageBuffer(nw, nh, source.HasAlpha);
        double xr = (double)source.Width / nw;
        double yr = (double)source.Height / nh;
        float[] src = source.Data;
        float[] dst = result.Data;
        int channels = ImageBuffer.Channels;

        for (int dy = 0; dy < nh; dy++)
        {
            int sy0 = (int)(dy * yr);
            int sy1 = Math.Min(source.Height, Math.Max(sy0 + 1, (int)Math.Ceiling((dy + 1) * yr)));
            for (int dx = 0; dx < nw; dx++)
            {
                int sx0 = (int)(dx * xr);
                int sx1 = Math.Min(source.Width, Math.Max(sx0 + 1, (int)Math.Ceiling((dx + 1) * xr)));
                double b = 0, g = 0, r = 0, a = 0;
                int count = 0;
                for (int sy = sy0; sy < sy1; sy++)
                {
                    int rowBase = sy * source.Width * channels;
                    for (int sx = sx0; sx < sx1; sx++)
                    {
                        int idx = rowBase + (sx * channels);
                        b += src[idx + ImageBuffer.ChB];
                        g += src[idx + ImageBuffer.ChG];
                        r += src[idx + ImageBuffer.ChR];
                        a += src[idx + ImageBuffer.ChA];
                        count++;
                    }
                }

                int dstIdx = ((dy * nw) + dx) * channels;
                dst[dstIdx + ImageBuffer.ChB] = (float)(b / count);
                dst[dstIdx + ImageBuffer.ChG] = (float)(g / count);
                dst[dstIdx + ImageBuffer.ChR] = (float)(r / count);
                dst[dstIdx + ImageBuffer.ChA] = (float)(a / count);
            }
        }

        return result;
    }
}
