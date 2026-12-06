[CmdletBinding()]
param(
    [string]$ExePath = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if ([string]::IsNullOrWhiteSpace($ExePath)) {
    $ExePath = Join-Path $root 'artifacts\publish\win-x64\ChromeSwitch.exe'
}
$smokeRoot = Join-Path $root 'artifacts\smoke'
$work = Join-Path $smokeRoot ("{0} Chrome 便携" -f [Guid]::NewGuid().ToString('N'))
$copy = Join-Path $work 'ChromeSwitch.exe'
$records = [System.Collections.Generic.List[object]]::new()
New-Item -ItemType Directory -Path $work -Force | Out-Null
Copy-Item -LiteralPath $ExePath -Destination $copy

function Test-RejectedStartup {
    param(
        [string]$Name,
        [string[]]$Arguments
    )

    $process = Start-Process -FilePath $copy -ArgumentList $Arguments -PassThru
    $timer = [Diagnostics.Stopwatch]::StartNew()
    try {
        while (-not $process.HasExited -and $timer.Elapsed -lt [TimeSpan]::FromSeconds(15)) {
            $process.Refresh()
            if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
                break
            }

            Start-Sleep -Milliseconds 100
        }

        if ($process.HasExited) {
            throw "$Name 在出现预期中文错误窗口前退出，退出码 $($process.ExitCode)。"
        }

        if ($process.MainWindowHandle -eq [IntPtr]::Zero) {
            throw "$Name 未在 15 秒内出现可识别的 Win32 主窗口。"
        }

        $title = $process.MainWindowTitle
        $tcpCount = $null
        $udpCount = $null
        $networkNote = ''
        try {
            $tcpCount = @(Get-CimInstance -Namespace 'root/StandardCimv2' -ClassName 'MSFT_NetTCPConnection' -Filter "OwningProcess = $($process.Id)" -ErrorAction Stop).Count
            $udpCount = @(Get-CimInstance -Namespace 'root/StandardCimv2' -ClassName 'MSFT_NetUDPEndpoint' -Filter "OwningProcess = $($process.Id)" -ErrorAction Stop).Count
            $networkNote = '已在错误窗口存活期间读取该 PID 的 TCP/UDP 端点。'
        }
        catch {
            $networkNote = "网络端点读取受阻：$($_.Exception.Message)"
        }

        # CloseMainWindow 向 Win32 主窗口发送 WM_CLOSE；不调用同步 WaitForExit。
        $closeRequested = $process.CloseMainWindow()
        if (-not $closeRequested) {
            throw "$Name 的 WM_CLOSE 请求未被接受。"
        }

        $closeTimer = [Diagnostics.Stopwatch]::StartNew()
        while (-not $process.HasExited -and $closeTimer.Elapsed -lt [TimeSpan]::FromSeconds(5)) {
            Start-Sleep -Milliseconds 100
            $process.Refresh()
        }

        if (-not $process.HasExited) {
            Stop-Process -Id $process.Id -Force
            throw "$Name 在 WM_CLOSE 后 5 秒仍未退出，已执行硬超时清理。"
        }

        $records.Add([ordered]@{
            name = $Name
            processId = $process.Id
            windowTitle = $title
            visibleMilliseconds = $timer.ElapsedMilliseconds
            closeRequested = $closeRequested
            exited = $process.HasExited
            exitCode = $process.ExitCode
            tcpConnectionCount = $tcpCount
            udpEndpointCount = $udpCount
            networkEvidence = $networkNote
            profileDiscoveryExecuted = $false
            result = '非法输入错误窗口出现、WM_CLOSE 后进程退出。'
        })
    }
    finally {
        if (-not $process.HasExited) {
            Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
        }

        $process.Dispose()
    }
}

try {
    Test-RejectedStartup -Name '非HTTP协议拒绝' -Arguments @('file:///C:/test.txt')
    Test-RejectedStartup -Name '多余手工参数拒绝' -Arguments @('https://a.example/', 'https://b.example/')
    if ((Test-Path -LiteralPath (Join-Path $work 'config.json') -PathType Leaf) -or
        (Test-Path -LiteralPath (Join-Path $work 'rules.json') -PathType Leaf)) {
        throw '非法输入路径不应创建 config.json 或 rules.json。'
    }

    $evidence = [ordered]@{
        executedUtc = [DateTime]::UtcNow.ToString('O')
        os = [Runtime.InteropServices.RuntimeInformation]::OSDescription
        executableLength = (Get-Item -LiteralPath $copy).Length
        executableSha256 = (Get-FileHash -LiteralPath $copy -Algorithm SHA256).Hash.ToLowerInvariant()
        isolationDirectoryContainedChineseAndSpaces = $true
        processControl = 'Start-Process -PassThru + Win32 MainWindowHandle 探测 + CloseMainWindow(WM_CLOSE) + Stop-Process 硬超时兜底'
        registryOrDefaultApplicationChanged = $false
        hostNetworkOrProxyChanged = $false
        realChromeDataReadIntentionally = $false
        scope = '仅覆盖在 URL/参数校验失败后显示错误的路径；该分支在任何 JSON、Chrome 或 Profile 发现之前终止。'
        records = $records
        configOrRulesCreated = $false
    }
    $evidencePath = Join-Path $root 'artifacts\smoke-result.json'
    [IO.File]::WriteAllText(
        $evidencePath,
        ($evidence | ConvertTo-Json -Depth 7),
        [Text.UTF8Encoding]::new($false))
    $records | ForEach-Object {
        Write-Host "通过：$($_.name)，窗口“$($_.windowTitle)”，PID $($_.processId) 已退出。"
    }
    Write-Host "安全冒烟证据：$evidencePath"
}
finally {
    if (Test-Path -LiteralPath $work) {
        Remove-Item -LiteralPath $work -Recurse -Force
    }
}
