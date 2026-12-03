/// SeamlessParams.cs
/// ================
/// 一次修正所需的全部参数，以及三套默认值。
/// 本文件只描述参数，不含任何算法实现。
///
/// 参数分工：
///   · 推荐给用户调整：Axis / Mode / FadePercent / Offset 相关
///   · 不建议用户调整（高级区）：CorePercent / FeatherLoPercent / FeatherHiPercent / SigmaLoPercent
///   · 开关：CropDuplicate

namespace Seamless.Core;

/// <summary>连续方向。Both = 四方连续，Horizontal / Vertical = 二方连续。</summary>
public enum SeamlessAxis
{
    /// <summary>左右 + 上下都循环（四方连续）。</summary>
    Both,

    /// <summary>只修左右（二方连续，左右可循环）。</summary>
    Horizontal,

    /// <summary>只修上下（二方连续，上下可循环）。</summary>
    Vertical,
}

/// <summary>修复算法。</summary>
public enum SeamlessMode
{
    /// <summary>平滑校正：加性修正量，接缝精确归零，不动画面内容。</summary>
    Ramp,

    /// <summary>重定位：环绕平移 + 分频羽化，会把内容搬到边界上。</summary>
    Roll,
}

/// <summary>重定位模式下的平移来源。</summary>
public enum OffsetKind
{
    /// <summary>自动搜索边界跳变最小的平移（推荐）。</summary>
    Search,

    /// <summary>经典半幅平移。</summary>
    Half,

    /// <summary>不平移，只做边界羽化。</summary>
    None,

    /// <summary>手动指定 dy / dx。</summary>
    Manual,
}

/// <summary>一次修正的参数集合。所有百分比都相对于「该轴长度」或「短边」，见各属性注释。</summary>
public sealed record SeamlessParams
{
    /// <summary>默认过渡宽度百分比（平滑校正）。实测 12% 对各类纹理都安全，只改坡度不改连续性。</summary>
    public const double DefaultFadePercent = 12.0;

    /// <summary>平滑校正 FadePercent = 0 时使用的自动值（百分比）。</summary>
    public const double AutoFadePercent = 15.0;

    /// <summary>连续方向。</summary>
    public SeamlessAxis Axis { get; init; } = SeamlessAxis.Both;

    /// <summary>修复算法。</summary>
    public SeamlessMode Mode { get; init; } = SeamlessMode.Ramp;

    /// <summary>
    /// 平滑校正的修正窗宽度（占该轴长度的百分比）。0 表示自动（{@link AutoFadePercent}）。
    /// 只影响修正量的坡度陡不陡，不影响接缝是否连续。
    /// </summary>
    public double FadePercent { get; init; } = DefaultFadePercent;

    /// <summary>重定位的平移来源。</summary>
    public OffsetKind Offset { get; init; } = OffsetKind.Search;

    /// <summary>手动平移的行偏移（仅 Offset = Manual 时使用）。</summary>
    public int ManualDy { get; init; }

    /// <summary>手动平移的列偏移（仅 Offset = Manual 时使用）。</summary>
    public int ManualDx { get; init; }

    /// <summary>重定位：贴边全替换带宽度（占短边百分比）。</summary>
    public double CorePercent { get; init; } = 0.6;

    /// <summary>重定位：低频分量过渡带宽度（占短边百分比）。</summary>
    public double FeatherLoPercent { get; init; } = 8.0;

    /// <summary>重定位：高频分量过渡带宽度（占短边百分比）。</summary>
    public double FeatherHiPercent { get; init; } = 1.8;

    /// <summary>重定位：低频/高频分界 sigma（占短边百分比）。</summary>
    public double SigmaLoPercent { get; init; } = 1.0;

    /// <summary>重定位：平移搜索容差。1.02 表示在最优值的 102% 以内优先选平移量小的。</summary>
    public double OffsetTolerance { get; init; } = 1.02;

    /// <summary>是否裁掉检测到的假无缝补边（末尾行/列是首行/列的复制）。</summary>
    public bool CropDuplicate { get; init; } = true;

    /// <summary>是否为该参数组合启用「高级」参数区（仅重定位模式用到）。</summary>
    public bool UsesRollParameters => Mode == SeamlessMode.Roll;

    /// <summary>是否为该参数组合启用「偏移」参数区（仅重定位模式用到）。</summary>
    public bool UsesOffset => Mode == SeamlessMode.Roll;
}
