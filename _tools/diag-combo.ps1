param(
    [Parameter(Mandatory = $true)][int]$ProcessId
)

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$proc = Get-Process -Id $ProcessId -ErrorAction Stop
$root = [System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)

function FindById([string]$id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

foreach ($id in @("AxisCombo", "ModeCombo", "OffsetCombo", "BackdropCombo")) {
    $el = FindById $id
    if ($null -eq $el) { Write-Output "$id : MISSING"; continue }
    $sel = $el.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern)
    $cur = $sel.Current.GetSelection()
    $names = @()
    foreach ($c in $cur) { $names += $c.Current.Name }
    Write-Output ("{0,-14} value='{1}'  selected=[{2}]" -f $id, $el.Current.Name, ($names -join " | "))

    $items = $el.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::ListItem)))
    Write-Output ("{0,-14} items({1}): {2}" -f "", $items.Count,
        (($items | ForEach-Object { $_.Current.Name }) -join " / "))
}
