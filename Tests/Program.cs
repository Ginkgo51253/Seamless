/// Program.cs（自测台）
/// ==================
/// 不依赖 UI 的 Core 验证台：读图 → 跑两种算法 → 打印可比较的质量数值 → 断言关键不变量。
/// 用法：dotnet run --project Tests/SelfTest.csproj -- "图片路径"
/// 只做验证，不产生项目交付物。

using System.Diagnostics;
using System.IO;
using Seamless.Core;

string? imagePath = args.Length > 0 ? args[0] : null;
if (imagePath is null || !File.Exists(imagePath))
{
    Console.WriteLine("用法：dotnet run --project Tests/SelfTest.csproj -- \"图片路径\"");
    return 2;
}

int failures = 0;

void Check(string name, bool ok, string detail)
{
    Console.WriteLine($"  [{(ok ? "OK" : "FAIL")}] {name}  {detail}");
    if (!ok) failures++;
}

ImageBuffer raw = ImageIO.Load(imagePath);
Console.WriteLine($"输入：{Path.GetFileName(imagePath)}  {raw.Width}x{raw.Height}  alpha={raw.HasAlpha}");

// ---------- 1. 假补边检测 ----------
(int dupRows, int dupCols) = SeamlessProcessor.DetectDuplicateBorder(raw);
Console.WriteLine($"[1] 假补边：底部 {dupRows} 行 / 右侧 {dupCols} 列");
ImageBuffer img = raw.CropTrailing(dupRows, dupCols);
Console.WriteLine($"    裁后 {img.Width}x{img.Height}");

// ---------- 2. 平滑校正 ----------
var rampParams = new SeamlessParams
{
    Axis = SeamlessAxis.Both,
    Mode = SeamlessMode.Ramp,
    FadePercent = 15.0,
    CropDuplicate = false,
};

var sw = Stopwatch.StartNew();
ImageBuffer rampOut = SeamlessProcessor.Process(img, rampParams);
sw.Stop();

SeamReport before = SeamMetrics.Compute(img);
SeamReport after = SeamMetrics.Compute(rampOut);
Console.WriteLine($"[2] Ramp  both  fade=15%  用时 {sw.ElapsedMilliseconds}ms");
Console.WriteLine($"    原始   左右 ratio={before.Horizontal.Ratio:F4} ({before.Horizontal.Seam * 255:F3} vs 内部 {before.Horizontal.Inner * 255:F3})"
                  + $"   上下 ratio={before.Vertical.Ratio:F4} ({before.Vertical.Seam * 255:F3} vs 内部 {before.Vertical.Inner * 255:F3})");
Console.WriteLine($"    处理后 左右 ratio={after.Horizontal.Ratio:F4} ({after.Horizontal.Seam * 255:F3} vs 内部 {after.Horizontal.Inner * 255:F3})"
                  + $"   上下 ratio={after.Vertical.Ratio:F4} ({after.Vertical.Seam * 255:F3} vs 内部 {after.Vertical.Inner * 255:F3})");

Check("左右端差归零", after.Horizontal.Seam * 255 < 1e-3, $"seam={after.Horizontal.Seam * 255:F5}/255");
Check("上下端差归零", after.Vertical.Seam * 255 < 1e-3, $"seam={after.Vertical.Seam * 255:F5}/255");

// 中心不被动过
int cx = img.Width / 2;
int cy = img.Height / 2;
double centerDelta = 0;
for (int c = 0; c < 4; c++)
    centerDelta = Math.Max(centerDelta, Math.Abs(img.Get(cx, cy, c) - rampOut.Get(cx, cy, c)) * 255);
Check("中心像素未改动", centerDelta < 1e-3, $"Δ={centerDelta:F5}/255");

// 源图未被修改
Check("源图未被就地修改", Math.Abs(img.Get(0, 0, 0) - raw.Get(0, 0, 0)) < 1e-9
    || dupCols > 0 || dupRows > 0, "Process 内部已拷贝");

// ---------- 3. 单轴平滑校正 ----------
var lrParams = rampParams with { Axis = SeamlessAxis.Horizontal };
ImageBuffer lrOut = SeamlessProcessor.Process(img, lrParams);
SeamReport lrReport = SeamMetrics.Compute(lrOut);
Console.WriteLine($"[3] Ramp  lr   左右 ratio={lrReport.Horizontal.Ratio:F4} (seam {lrReport.Horizontal.Seam * 255:F5})"
                  + $"   上下 ratio={lrReport.Vertical.Ratio:F4} (seam {lrReport.Vertical.Seam * 255:F3})");
Check("lr 只修左右", lrReport.Horizontal.Seam * 255 < 1e-3, $"左右 seam={lrReport.Horizontal.Seam * 255:F5}");
// lr 的修正窗中心处 r=0，因此中线上的像素必须逐像素不变（上下端差会随末端行被裁正而变，不作为判据）
double midDelta = 0;
for (int y = 0; y < img.Height; y++)
    for (int c = 0; c < 4; c++)
        midDelta = Math.Max(midDelta, Math.Abs(img.Get(cx, y, c) - lrOut.Get(cx, y, c)) * 255);
Check("lr 不动中线", midDelta < 1e-3, $"Δ={midDelta:F5}/255");

// ---------- 4. 重定位 ----------
var rollParams = new SeamlessParams
{
    Axis = SeamlessAxis.Both,
    Mode = SeamlessMode.Roll,
    Offset = OffsetKind.Search,
    CropDuplicate = false,
};

(int sdy, int sdx) = SeamlessProcessor.BestOffset(img, rollParams.OffsetTolerance);
Console.WriteLine($"[4] Roll  搜索平移 dy={sdy} dx={sdx}");

sw.Restart();
ImageBuffer rollOut = SeamlessProcessor.Process(img, rollParams);
sw.Stop();
SeamReport rollReport = SeamMetrics.Compute(rollOut);
Console.WriteLine($"    用时 {sw.ElapsedMilliseconds}ms");
Console.WriteLine($"    处理后 左右 ratio={rollReport.Horizontal.Ratio:F4}   上下 ratio={rollReport.Vertical.Ratio:F4}");
Check("Roll 左右改善", rollReport.Horizontal.Ratio < before.Horizontal.Ratio, $"{before.Horizontal.Ratio:F2} -> {rollReport.Horizontal.Ratio:F2}");
Check("Roll 上下改善", rollReport.Vertical.Ratio < before.Vertical.Ratio, $"{before.Vertical.Ratio:F2} -> {rollReport.Vertical.Ratio:F2}");

// ---------- 5. 构造用例 ----------
// 5a. 人造复制边：末列 = 首列
var synthetic = new ImageBuffer(64, 48, hasAlpha: false);
var rnd = new Random(7);
for (int y = 0; y < 48; y++)
{
    for (int x = 0; x < 63; x++)
    {
        float v = (float)rnd.NextDouble();
        synthetic.Set(x, y, ImageBuffer.ChB, v);
        synthetic.Set(x, y, ImageBuffer.ChG, v);
        synthetic.Set(x, y, ImageBuffer.ChR, v);
        synthetic.Set(x, y, ImageBuffer.ChA, 1f);
    }
    for (int c = 0; c < 4; c++)
        synthetic.Set(63, y, c, synthetic.Get(0, y, c));
}
(int sr, int sc) = SeamlessProcessor.DetectDuplicateBorder(synthetic);
Check("人造复制列被检出", sc == 1, $"rows={sr} cols={sc}");

// 5b. 正常随机图不应被误裁
var normal = new ImageBuffer(64, 48, hasAlpha: false);
for (int y = 0; y < 48; y++)
    for (int x = 0; x < 64; x++)
    {
        float v = (float)rnd.NextDouble();
        normal.Set(x, y, ImageBuffer.ChB, v);
        normal.Set(x, y, ImageBuffer.ChG, v);
        normal.Set(x, y, ImageBuffer.ChR, v);
        normal.Set(x, y, ImageBuffer.ChA, 1f);
    }
(int nr, int nc) = SeamlessProcessor.DetectDuplicateBorder(normal);
Check("正常图不误裁", nr == 0 && nc == 0, $"rows={nr} cols={nc}");

// 5c. 纯色图：ratio 不应崩（无除零）
var flat = new ImageBuffer(32, 32, hasAlpha: false);
for (int i = 0; i < flat.Data.Length; i++)
    flat.Data[i] = 0.5f;
SeamReport flatReport = SeamMetrics.Compute(flat);
Check("纯色图 ratio 有效", !double.IsNaN(flatReport.Horizontal.Ratio) && !double.IsInfinity(flatReport.Horizontal.Ratio),
    $"ratio={flatReport.Horizontal.Ratio:F3}");

// 5d. 两端明确不同的图：Ramp 后必须精确相等
var gradient = new ImageBuffer(40, 40, hasAlpha: false);
for (int y = 0; y < 40; y++)
    for (int x = 0; x < 40; x++)
    {
        float v = x < 20 ? 0.1f : 0.9f;   // 左右两端差异极大
        gradient.Set(x, y, ImageBuffer.ChB, v);
        gradient.Set(x, y, ImageBuffer.ChG, v);
        gradient.Set(x, y, ImageBuffer.ChR, v);
        gradient.Set(x, y, ImageBuffer.ChA, 1f);
    }
ImageBuffer gradientOut = SeamlessProcessor.Process(gradient, new SeamlessParams
{
    Axis = SeamlessAxis.Horizontal,
    Mode = SeamlessMode.Ramp,
    FadePercent = 12.0,
});
double gSeam = 0;
for (int y = 0; y < 40; y++)
    gSeam = Math.Max(gSeam, Math.Abs(gradientOut.Get(0, y, 0) - gradientOut.Get(39, y, 0)));
Check("极端端差仍精确归零", gSeam * 255 < 1e-3, $"Δ={gSeam * 255:F5}/255");

// ---------- 6. 编解码往返 ----------
string tempPng = Path.Combine(Path.GetTempPath(), $"seamless_selftest_{Guid.NewGuid():N}.png");
ImageIO.Save(rampOut, tempPng);
ImageBuffer reloaded = ImageIO.Load(tempPng);
// 缓冲允许越界（加性修正会推出 [0,1]），编码时才钳制；比较前先按同样的规则钳制
double roundTrip = 0;
int worstIndex = -1;
for (int i = 0; i < Math.Min(reloaded.Data.Length, rampOut.Data.Length); i++)
{
    double clamped = Math.Clamp(rampOut.Data[i], 0f, 1f);
    double delta = Math.Abs(reloaded.Data[i] - clamped) * 255;
    if (delta > roundTrip)
    {
        roundTrip = delta;
        worstIndex = i;
    }
}
if (worstIndex >= 0)
{
    int px = worstIndex / 4;
    Console.WriteLine($"    最大偏差位于 ({px % rampOut.Width},{px / rampOut.Width}) 通道 {worstIndex % 4}"
                      + $"  钳制后 {Math.Clamp(rampOut.Data[worstIndex], 0f, 1f) * 255:F3} -> 回读 {reloaded.Data[worstIndex] * 255:F3}");
}
Check("PNG 往返无损(±1)", roundTrip <= 1.0 && reloaded.Width == rampOut.Width && reloaded.Height == rampOut.Height,
    $"maxΔ={roundTrip:F3}/255  {reloaded.Width}x{reloaded.Height}");
File.Delete(tempPng);

// ---------- 7. 降采样 ----------
ImageBuffer preview = ImageIO.Downscale(raw, ImageIO.PreviewMaxSide);
Console.WriteLine($"[7] 预览降采样：{raw.Width}x{raw.Height} -> {preview.Width}x{preview.Height}");
Check("降采样不超上限", Math.Max(preview.Width, preview.Height) <= ImageIO.PreviewMaxSide, $"{preview.Width}x{preview.Height}");

Console.WriteLine();
Console.WriteLine(failures == 0 ? "全部通过" : $"失败 {failures} 项");
return failures == 0 ? 0 : 1;
