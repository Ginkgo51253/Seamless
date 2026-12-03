param(
    [Parameter(Mandatory = $true)][int]$ProcessId,
    [Parameter(Mandatory = $true)][string]$OutDir
)

# 通过 UIAutomation 操作真实界面：验证下拉框、按钮、复选框是否真的生效。
# 只做外部操作与截图，不改动被测程序。
# 注意：WPF 的 ComboBoxItem 在折叠时不在 UIA 树里，必须先 Expand 再按名称选。

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing

$sig = @"
using System;
using System.Runtime.InteropServices;
public class W32 {
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
"@
Add-Type -TypeDefinition $sig

$proc = Get-Process -Id $ProcessId -ErrorAction Stop
$hwnd = $proc.MainWindowHandle
if ($hwnd -eq [IntPtr]::Zero) { Write-Error "窗口未就绪"; exit 1 }

[void][W32]::SetForegroundWindow($hwnd)
Start-Sleep -Milliseconds 600

$root = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
$script:fail = 0

function Shot([string]$name) {
    Start-Sleep -Milliseconds 800
    $r = New-Object W32+RECT
    [void][W32]::GetWindowRect($hwnd, [ref]$r)
    $w = $r.Right - $r.Left; $h = $r.Bottom - $r.Top
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($r.Left, $r.Top, 0, 0, (New-Object System.Drawing.Size($w, $h)))
    $g.Dispose()
    $bmp.Save((Join-Path $OutDir "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Output "  shot: $name"
}

function FindById([string]$id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Click-ById([string]$id) {
    $el = FindById $id
    if ($null -eq $el) { Write-Output "  MISSING: $id"; $script:fail++; return }
    $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Write-Output "  click: $id"
}

function Toggle-ById([string]$id) {
    $el = FindById $id
    if ($null -eq $el) { Write-Output "  MISSING: $id"; $script:fail++; return }
    $before = $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
    $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    Start-Sleep -Milliseconds 250
    $el = FindById $id
    $after = $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
    Write-Output "  toggle: $id  $before -> $after"
}

# 展开 → 按名称点选 → 收起；并回读选中项确认真的改掉了
function Select-Combo([string]$id, [string]$itemName) {
    $el = FindById $id
    if ($null -eq $el) { Write-Output "  MISSING: $id"; $script:fail++; return }

    $ec = $el.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $ec.Expand()
    Start-Sleep -Milliseconds 300

    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, $itemName)
    $item = $el.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    if ($null -eq $item) {
        Write-Output "  ITEM-MISSING: $id / $itemName"
        $script:fail++
        $ec.Collapse()
        return
    }
    $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 250
    try { $ec.Collapse() } catch { }

    $el = FindById $id
    $sel = $el.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
    $got = if ($sel.Length -gt 0) { $sel[0].Current.Name } else { "(none)" }
    $mark = if ($got -eq $itemName) { "OK" } else { "MISMATCH"; $script:fail++ }
    Write-Output "  combo: $id -> '$got' [$mark]"
}

function Read-Status { (FindById "StatusText").Current.Name }
function Read-Zoom { (FindById "ZoomText").Current.Name }

Write-Output "== T1 初始态（四方 / 平滑校正）=="
Shot "t1_initial"
Write-Output ("  status: " + (Read-Status))
Write-Output ("  zoom:   " + (Read-Zoom))

Write-Output "== T2 点 1:1 =="
Click-ById "ZoomOneToOneButton"
Shot "t2_zoom_1to1"
Write-Output ("  zoom: " + (Read-Zoom))

Write-Output "== T3 切到「上下（二方）」= =="
Select-Combo "AxisCombo" "上下（二方）"
Shot "t3_axis_vertical"
Write-Output ("  status: " + (Read-Status))

Write-Output "== T4 背景纯黑 =="
Select-Combo "BackdropCombo" "纯黑"
Shot "t4_backdrop_black"

Write-Output "== T5 背景纯白 + 关闭平铺边界 =="
Select-Combo "BackdropCombo" "纯白"
Toggle-ById "TileEdgeCheck"
Shot "t5_white_noborder"

Write-Output "== T6 恢复四方 / 棋盘 / 边界，切「重定位」=="
Select-Combo "AxisCombo" "四方（左右+上下）"
Select-Combo "BackdropCombo" "棋盘"
Toggle-ById "TileEdgeCheck"
Select-Combo "ModeCombo" "重定位"
Shot "t6_mode_roll"
Write-Output ("  status: " + (Read-Status))

Write-Output "== T7 点「最佳」= =="
Click-ById "ZoomFitButton"
Shot "t7_zoom_fit"
Write-Output ("  zoom: " + (Read-Zoom))

Write-Output "== T8 恢复默认 =="
Click-ById "ResetAdvancedButton"
Shot "t8_reset"
Write-Output ("  status: " + (Read-Status))

Write-Output "== T9 左右二方（平滑校正）=="
Select-Combo "AxisCombo" "左右（二方）"
Shot "t9_axis_horizontal"
Write-Output ("  status: " + (Read-Status))

Write-Output "FAIL_COUNT=$script:fail"
Write-Output "DONE"
