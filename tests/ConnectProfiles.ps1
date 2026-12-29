# On a disposable Windows runner, exercise the packaged WPF registration and pairing UI.
param([Parameter(Mandatory)][string] $Executable)
$ErrorActionPreference = 'Stop'
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'Disposable runner required' }
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$process = Start-Process -FilePath $Executable -PassThru
try {
    $deadline = [DateTime]::UtcNow.AddSeconds(45)
    do {
        Start-Sleep -Milliseconds 200
        $process.Refresh()
        if ($process.HasExited -or [DateTime]::UtcNow -gt $deadline) { throw 'No management window' }
    } until ($process.MainWindowHandle -ne 0)
    $window = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    function Find-ControlByName([string]$name) {
        $filter = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::NameProperty, $name)
        do {
            $control = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $filter)
            if ($null -ne $control) { return $control }
            Start-Sleep -Milliseconds 250
        } while ([DateTime]::UtcNow -lt $deadline)
        throw "Control not found: $name"
    }
    foreach ($label in @('双账号设置','保存并连接 A 和 B')) {
        $button = Find-ControlByName $label
        $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    }
    $filter = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'Status')
    do {
        Start-Sleep -Milliseconds 200
        $status = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $filter).Current.Name
        if ([DateTime]::UtcNow -gt $deadline) { throw "Pairing failed: $status" }
    } until ($status -match 'A 已连接\s+B 已连接')
    Write-Host 'Packaged WPF registration and both profile bindings passed'
} finally {
    if (!$process.HasExited) {
        $null = $process.CloseMainWindow()
        if (!$process.WaitForExit(5000)) { $process.Kill(); throw 'Management window did not exit' }
    }
}
