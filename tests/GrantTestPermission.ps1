# Accept the browser's own prompt for this isolated Chrome for Testing process only.
param([Parameter(Mandatory)][int] $BrowserId)
$ErrorActionPreference = 'Stop'
$expected = Join-Path $env:ProgramFiles 'ChromeSwitchTest\chrome-win64\chrome.exe'
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or (Get-Process -Id $BrowserId).Path -ne $expected) {
    throw 'Expected disposable test browser'
}
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$desktop = [System.Windows.Automation.AutomationElement]::RootElement
$byProcess = [System.Windows.Automation.PropertyCondition]::new(
    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $BrowserId)
$byButton = [System.Windows.Automation.PropertyCondition]::new(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
$deadline = [DateTime]::UtcNow.AddSeconds(10)
do {
    $windows = $desktop.FindAll([System.Windows.Automation.TreeScope]::Children, $byProcess)
    $labels = @()
    foreach ($window in $windows) {
        $buttons = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $byButton)
        foreach ($button in $buttons) {
            $label = $button.Current.Name
            $labels += $label
            if ($label -eq 'Allow' -and $button.Current.IsEnabled) {
                $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                exit 0
            }
        }
    }
    Start-Sleep -Milliseconds 200
} while ([DateTime]::UtcNow -lt $deadline)
throw "Chrome permission prompt unavailable. Buttons on the test browser: $($labels -join ', ')"
