[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

try {
    if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
        throw 'ChromeSwitch 首版只能在 Windows 上构建。'
    }

    $buildArchitecture = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture
    if ($buildArchitecture -ne [System.Runtime.InteropServices.Architecture]::X64) {
        throw "当前构建机架构为 $buildArchitecture，首版发布要求 Windows x64。"
    }

    $sdk = (& dotnet --version).Trim()
    if ($LASTEXITCODE -ne 0) {
        throw '无法调用 dotnet，请先安装 .NET 10 SDK。'
    }

    if ($sdk -notmatch '^10\.') {
        throw "当前 SDK 为 $sdk，ChromeSwitch 要求 .NET 10 SDK。"
    }

    $root = $PSScriptRoot
    $project = Join-Path $root 'src\ChromeSwitch\ChromeSwitch.csproj'
    $artifacts = Join-Path $root 'artifacts'
    $output = Join-Path $artifacts 'publish\win-x64'
    if (-not (Test-Path -LiteralPath $project -PathType Leaf)) {
        throw "找不到生产项目：$project"
    }

    if (Test-Path -LiteralPath $output) {
        $personalFiles = Get-ChildItem -LiteralPath $output -File -Recurse |
            Where-Object { $_.Name -in @('config.json', 'rules.json', 'Local State') }
        if ($personalFiles) {
            throw '发布目录含便携配置或 Chrome 数据，已停止清理，请改用干净构建目录。'
        }

        Remove-Item -LiteralPath $output -Recurse -Force
    }

    New-Item -ItemType Directory -Path $output -Force | Out-Null
    Write-Host "使用 .NET SDK $sdk 发布 Release win-x64 单文件……"
    & dotnet publish $project `
        --configuration Release `
        --runtime win-x64 `
        --self-contained true `
        --output $output `
        --nologo `
        -p:SelfContained=true `
        -p:PublishSingleFile=true `
        -p:PublishReadyToRun=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:PublishTrimmed=false `
        -p:PublishAot=false `
        -p:EnableCompressionInSingleFile=false `
        -p:InvariantGlobalization=false `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -p:ContinuousIntegrationBuild=true `
        -p:PathMap="$root=/src"
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish 失败，退出码 $LASTEXITCODE。"
    }

    $exe = Join-Path $output 'ChromeSwitch.exe'
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
        throw '发布完成但未找到 ChromeSwitch.exe。'
    }

    $files = Get-ChildItem -LiteralPath $output -File -Recurse
    $forbidden = $files | Where-Object {
        $_.Name -match '(?i)tests|electron|webview|sqlite|cookie|login data|history|bookmarks' -or
        $_.Name -in @('config.json', 'rules.json', 'Local State')
    }
    if ($forbidden) {
        throw "发布目录包含禁止文件：$($forbidden.Name -join '、')"
    }

    $sideBySideDlls = $files | Where-Object { $_.Extension -eq '.dll' }
    if ($sideBySideDlls) {
        throw "发布目录仍含旁置 DLL：$($sideBySideDlls.Name -join '、')"
    }

    # 直接读取 PE 头验证 x64，不依赖可能随 SDK 变化的 bundle 签名常量。
    $exeStream = [System.IO.File]::OpenRead($exe)
    $reader = [System.IO.BinaryReader]::new($exeStream)
    try {
        $exeStream.Position = 0x3c
        $peOffset = $reader.ReadInt32()
        if ($peOffset -le 0 -or $peOffset + 6 -gt $exeStream.Length) {
            throw 'ChromeSwitch.exe 的 PE 头偏移无效。'
        }

        $exeStream.Position = $peOffset + 4
        $peMachine = $reader.ReadUInt16()
        if ($peMachine -ne 0x8664) {
            throw ("ChromeSwitch.exe 的 PE Machine 为 0x{0:X4}，不是 x64。" -f $peMachine)
        }
    }
    finally {
        $reader.Dispose()
    }

    $depsPath = Join-Path $root 'src\ChromeSwitch\bin\Release\net10.0-windows\win-x64\ChromeSwitch.deps.json'
    if (-not (Test-Path -LiteralPath $depsPath -PathType Leaf)) {
        throw '找不到 ChromeSwitch.deps.json，无法核验依赖清单。'
    }

    $deps = Get-Content -LiteralPath $depsPath -Raw | ConvertFrom-Json
    $dependencyNames = @($deps.libraries.PSObject.Properties.Name)
    $forbiddenDependencies = $dependencyNames | Where-Object {
        $_ -match '(?i)tests|electron|webview|sqlite|httpclient|telemetry|sentry|newtonsoft'
    }
    if ($forbiddenDependencies) {
        throw "依赖清单包含禁止项：$($forbiddenDependencies -join '、')"
    }

    $fileRecords = $files | ForEach-Object {
        [ordered]@{
            path = $_.FullName.Substring($output.Length).TrimStart('\')
            length = $_.Length
            sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    }
    $exeItem = Get-Item -LiteralPath $exe
    $buildInfo = [ordered]@{
        sdk = $sdk
        os = [System.Runtime.InteropServices.RuntimeInformation]::OSDescription
        osVersion = [Environment]::OSVersion.Version.ToString()
        buildArchitecture = $buildArchitecture.ToString()
        architecture = 'X64'
        peMachine = ('0x{0:X4}' -f [int]$peMachine)
        configuration = 'Release'
        runtimeIdentifier = 'win-x64'
        selfContained = $true
        singleFile = $true
        readyToRun = $true
        includeNativeLibrariesForSelfExtract = $true
        trimmed = $false
        nativeAot = $false
        singleFileCompression = $false
        invariantGlobalization = $false
        publishParametersVerified = $true
        singleFileLayoutVerified = $true
        dependencyManifest = 'src/ChromeSwitch/bin/Release/net10.0-windows/win-x64/ChromeSwitch.deps.json'
        dependencies = $dependencyNames
        publishedUtc = [DateTime]::UtcNow.ToString('O')
        executableLength = $exeItem.Length
        executableSha256 = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
        files = @($fileRecords)
        runtimeVerification = '未验证：未在无 .NET 干净 VM 中运行。'
        performanceVerification = '未验证：未执行冷/热启动计时。'
    }
    $json = $buildInfo | ConvertTo-Json -Depth 6
    New-Item -ItemType Directory -Path $artifacts -Force | Out-Null
    [System.IO.File]::WriteAllText(
        (Join-Path $artifacts 'build-info.json'),
        $json,
        [System.Text.UTF8Encoding]::new($false))

    Write-Host "发布成功：$exe"
    Write-Host "大小：$($exeItem.Length) 字节"
    Write-Host "SHA-256：$($buildInfo.executableSha256)"
    Write-Host "PE Machine：$($buildInfo.peMachine)；发布参数、无旁置 DLL 与文件清单已核验。"
    Write-Host "静态构建信息：$(Join-Path $artifacts 'build-info.json')"
    Write-Host '未执行 GUI、浏览器、注册表、默认应用、干净 VM 或性能实测。'
    exit 0
}
catch {
    Write-Error "ChromeSwitch 发布失败：$($_.Exception.Message)"
    exit 1
}
