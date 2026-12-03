param(
    [Parameter(Mandatory = $true)][int]$ProcessId,
    [Parameter(Mandatory = $true)][string]$TargetFolder
)

# 端到端验证导出：点「导出…」→ 文件夹对话框 → 地址栏输入目标目录 → 点「选择文件夹」→ 检查产物。
# OpenFolderDialog 是 COM 对话框（类名 #32770），UIA 的桌面子窗口枚举抓不到，用 EnumWindows 按进程找。

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Windows.Forms

$sig = @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public class WinEnum {
    public delegate bool EnumProc(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr p);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    public static List<IntPtr> WindowsOf(uint target) {
        var list = new List<IntPtr>();
        EnumWindows((h, p) => {
            uint pid; GetWindowThreadProcessId(h, out pid);
            if (pid == target && IsWindowVisible(h)) list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }
    public static string Cls(IntPtr h) {
        var sb = new StringBuilder(256); GetClassName(h, sb, 256); return sb.ToString();
    }
}
"@
Add-Type -TypeDefinition $sig

$proc = Get-Process -Id $ProcessId -ErrorAction Stop
$root = [System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)

function FindById([string]$id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function FindDialog {
    foreach ($h in [WinEnum]::WindowsOf([uint32]$ProcessId)) {
        if ([WinEnum]::Cls($h) -eq "#32770") { return $h }
    }
    return [IntPtr]::Zero
}

Write-Output "== 点击导出按钮 =="
[void][WinEnum]::SetForegroundWindow($proc.MainWindowHandle)
Start-Sleep -Milliseconds 500
(FindById "ExportButton").GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep -Seconds 2

$dlgHwnd = FindDialog
if ($dlgHwnd -eq [IntPtr]::Zero) { Write-Output "RESULT: NO_DIALOG"; exit 1 }
Write-Output "对话框已打开 hwnd=$dlgHwnd"

[void][WinEnum]::SetForegroundWindow($dlgHwnd)
Start-Sleep -Milliseconds 800
[System.Windows.Forms.SendKeys]::SendWait("^l")
Start-Sleep -Milliseconds 400
[System.Windows.Forms.SendKeys]::SendWait($TargetFolder)
Start-Sleep -Milliseconds 300
[System.Windows.Forms.SendKeys]::SendWait("{ENTER}")
Start-Sleep -Seconds 2

# 点「选择文件夹」按钮（Win11 的 IFileDialog 确认键名为「选择文件夹」）
$dialog = [System.Windows.Automation.AutomationElement]::FromHandle($dlgHwnd)
$clicked = $false
foreach ($label in @("选择文件夹", "Select Folder", "确定", "OK")) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, $label)
    $btn = $dialog.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    if ($null -ne $btn) {
        try {
            $btn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            Write-Output "已点击：$label"
            $clicked = $true
            break
        } catch { Write-Output "点击失败：$label" }
    }
}
if (-not $clicked) {
    Write-Output "未找到确认按钮，回退 SendKeys Alt+S"
    [System.Windows.Forms.SendKeys]::SendWait("%s")
}
Start-Sleep -Seconds 5

$files = @(Get-ChildItem -Path $TargetFolder -File -ErrorAction SilentlyContinue)
if ($files.Count -eq 0) {
    Write-Output "RESULT: NO_FILE"
    Write-Output ("STATUS: " + (FindById "StatusText").Current.Name)
    exit 1
}
foreach ($f in $files) {
    Write-Output ("RESULT: FILE " + $f.Name + "  " + [math]::Round($f.Length / 1KB, 1) + " KB")
}
Write-Output ("STATUS: " + (FindById "StatusText").Current.Name)
Write-Output ("HINT:   " + (FindById "ExportHintText").Current.Name)
