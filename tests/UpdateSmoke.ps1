# Exercise a running single-file app in an isolated writable directory.
$ErrorActionPreference = 'Stop'
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'Disposable Windows runner required' }
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$root = Join-Path $env:RUNNER_TEMP ("Upgrade 验收 " + [guid]::NewGuid().ToString('N'))
$bin = Join-Path $root 'portable'
$exe = Join-Path $bin 'ChromeSwitch.exe'
$target = (Resolve-Path 'artifacts/publish/win-x64/ChromeSwitch.exe').Path
$version = (Get-Item $target).VersionInfo.FileVersion -replace '\.0$',''
$hash = (Get-FileHash -LiteralPath $target).Hash
# Only the test copy of the old app gets the local HTTP fixture. The update
# target is the unchanged single-file product that will go into the ZIP.
New-Item -ItemType Directory $root | Out-Null
git checkout-index --all --prefix="$($root.Replace('\','/'))/"
if ($LASTEXITCODE) { throw 'Could not export clean test sources' }
Copy-Item tests/UpdateFixture.cs "$root/src/ChromeSwitch/"
$view = Join-Path $root 'src/ChromeSwitch/UI/Views/MainWindow.Updates.cs'
$source = (Get-Content -LiteralPath $view -Raw).Replace('new GitHubReleaseClient()', 'new GitHubReleaseClient(new UpdateFixture())')
if (!$source.Contains('new UpdateFixture()')) { throw 'Fixture injection failed' }
Set-Content -LiteralPath $view -Value $source -Encoding utf8NoBOM
dotnet publish "$root/src/ChromeSwitch/ChromeSwitch.csproj" -c Release -r win-x64 -o $bin -p:Version=1.4.0 -p:PublishReadyToRun=false -p:DebugType=none
if ($LASTEXITCODE -or (Get-Item $exe).VersionInfo.FileVersion -ne '1.4.0.0') { throw 'Old build failed' }
Copy-Item $target "$bin/package.bin"
Set-Content "$bin/version.txt" $version
Set-Content "$bin/sha.txt" $hash
Set-Content "$bin/config.json" '{"schemaVersion":1,"theme":"dark","dual":{"favorites":[{"name":"保留","url":"https://example.org/"}]}}'
Set-Content "$bin/rules.json" '{"schemaVersion":1,"rules":[]}'
$original = (Get-FileHash $exe).Hash
$settings = (Get-FileHash "$bin/config.json","$bin/rules.json").Hash -join ','
function Wait-ForResult([scriptblock]$check, [string]$description) {
    $until = [DateTime]::UtcNow.AddSeconds(65)
    do {
        $value = & $check
        if ($value) { return $value }
        Start-Sleep -Milliseconds 150
    } while ([DateTime]::UtcNow -lt $until)
    throw "Timed out waiting for $description. Last status: $script:lastStatus"
}
function Find-Element($window,[string]$name) {
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $name)
    $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
}
function Press-Update {
    $button = Find-Element $window 'CheckUpdate'
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Wait-ForStatus([string]$match) {
    Wait-ForResult {
        $script:lastStatus = (Find-Element $window 'UpdateStatus').Current.Name
        $script:lastStatus -like "*$match*"
    } $match | Out-Null
    Write-Host $script:lastStatus
}
function Get-AppWindow($app) {
    Wait-ForResult { $app.Refresh(); $app.MainWindowHandle -ne 0 } 'management window' | Out-Null
    [System.Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
}
$old = Start-Process -FilePath $exe -PassThru
try {
    $window = Get-AppWindow $old
    Wait-ForResult { Find-Element $window 'CheckUpdate' } 'check button' | Out-Null
    if (Test-Path "$bin/requests.txt") { throw 'Unexpected startup request' }
    foreach ($mode in 'current','draft','cancel','corrupt','upgrade') {
        if ($mode -eq 'draft') {
            $inputField = (Find-Element $window 'SiteName').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
            $inputField.SetValue('未保存的网站')
        }
        Set-Content "$bin/mode.txt" $mode
        Press-Update
        switch ($mode) {
            current { Wait-ForStatus '暂无更新' }
            draft {
                Wait-ForStatus '请先保存'
                if ($inputField.Current.Value -ne '未保存的网站') { throw 'Draft lost' }
                $inputField.SetValue('')
                if (@(Get-Content "$bin/requests.txt").Count -ne 2) { throw 'Unexpected download before saving edits' }
            }
            cancel  { Wait-ForStatus '正在下载'; Press-Update; Wait-ForStatus '已取消更新' }
            corrupt { Wait-ForStatus 'SHA-256 校验失败' }
            upgrade {
                Wait-ForResult {
                    if (!$old.HasExited) { $script:lastStatus = (Find-Element $window 'UpdateStatus').Current.Name }
                    $old.HasExited
                } 'old process exit' | Out-Null
                $new = Wait-ForResult { Get-Process ChromeSwitch | Where-Object { $_.Path -eq $exe } } 'new process'
                $window = Get-AppWindow $new
                Wait-ForStatus "已更新到 v$version"
                if ((Get-FileHash $exe).Hash -ne $hash) { throw 'Installed bytes do not match published target' }
            }
        }
        if ($mode -ne 'upgrade' -and (Get-FileHash $exe).Hash -ne $original) { throw "Old binary changed in $mode" }
        if (((Get-FileHash "$bin/config.json","$bin/rules.json").Hash -join ',') -ne $settings) { throw "Settings changed in $mode" }
        Wait-ForResult { !(Get-ChildItem "$bin/ChromeSwitch.exe.*") } 'temporary file cleanup' | Out-Null
    }
    Write-Host 'Manual update passed: idle startup, current version, unsaved edits, cancel, corrupt download, live EXE swap, restart and settings preservation.'
} finally {
    if ($old -and !$old.HasExited) { $old.Kill() }
    if ($new -and !$new.HasExited) { $null = $new.CloseMainWindow(); if (!$new.WaitForExit(5000)) { $new.Kill() } }
}
