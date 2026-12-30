# ChromeSwitch 架构与实现契约

## 1.4.1 手动更新

- 仅管理中心的「检查更新」会创建联网客户端。独立的 ChromeSwitch.Updates 项目随单文件发布，使用 .NET 内置 HTTP 客户端，不接收用户自定义源。原有主程序集仍禁止直接网络调用。
- 按钮请求固定 GitHub 仓库的 latest 正式版记录。本地比较三段数字版本，不跟随元数据重定向。仅下载同仓库同标签的 ChromeSwitch.exe，最多允许一次指向 GitHub 资源域名的 HTTPS 重定向。请求不附加用户配置、账号、网址、令牌或 Cookie。
- 同目录独占更新锁。临时文件必须符合大小、GitHub 提供的 SHA-256、x64 GUI 格式及版本要求。替换后再次验证磁盘文件，启动成功以新管理窗口实际渲染的事件为准。失败则尝试恢复原文件。无需常驻程序或公开更新协议。
- 发布资产及其摘要都来自 GitHub。摘要用于校验传输完整性，信任边界是仓库发布权限与 GitHub HTTPS 服务。扩展和用户配置不在替换范围内。

## 1.4.0 增量说明

- config.json 的 dual 字段保存两个逻辑 ID、开关、七个窗口按键、滑动参数、分屏与查重策略和常用网站。沿用原互斥、合并、验证和原子写入流程。缺失该字段时保持旧版行为。
- 快捷换号限定两个 Chrome 稳定版配置。用户点击连接时，在 EXE 旁创建 ChromeSwitch.Native.json 和 ChromeSwitch.Connect.html，并登记 HKCU 下的 Software\\Google\\Chrome\\NativeMessagingHosts\\app.chromeswitch.companion。检查已有内容冲突，清理时只删除指向当前清单的值和内容一致的文件。桌面端不轮询、不监听网络端口。
- 本机消息只允许固定扩展 ID。目标 Chrome 打开固定本地页，片段中只有一次性随机编号。目标扩展通过浏览器启动新的本机消息进程，再由同用户命名管道接收任务并回传结果。工作完成或超时后退出。连接失败且未下发任务时可确认普通打开，已下发而回执丢失时停止自动重试。
- 可选的 tabs 权限用于目标配置内的标签页查重和传送，system.display 用于分屏。扩展不访问 Cookie、浏览历史或网页 DOM。查重只比较最终完整网址。不会跨无痕与普通窗口复用。普通网页调用的 chromeswitch:// 入口仍只允许弹窗。
- 传送确认使用配对状态返回的目标 Profile ID。桌面程序处理批量请求时复核目标，配对变化则停止。接收页使用扩展来源内的 Web Locks 串行处理同一配置的任务，按接收窗口 ID 新建普通标签。连接断开会结束排队或等待确认的操作。
- 绑定必须收到明确的绑定回执。换号及传送即使只有一页也必须有接收端回执，新开、复用和失败的合计必须等于下发数量。未取得完整回执时提示先检查窗口，仅在明确未执行时提供重试或普通打开选项。双开分别记录两端结果。
- 以下为基础版契约，涉及新字段、权限和入口的扩展以本节为准。

## 1. 当前范围与运行边界

ChromeSwitch 是一个 Windows x64、.NET 10、WPF 绿色便携程序，在本机稳定版 Chrome Profile 与其他已登记浏览器之间分流 `http`/`https` 链接。

- 配置和规则只位于真实 `ChromeSwitch.exe` 同目录的 `config.json`、`rules.json`。
- 不使用数据库、Electron、WebView2、云配置、遥测、在线头像或定时更新。
- 仅用户点击「检查更新」时访问 GitHub。用户启动的浏览器访问目标网页时可能联网。
- 不读取 Chrome Cookie、密码、历史、书签、会话或缓存，不修改 Local State。
- 注册仅使用约定的 HKCU 白名单；是否成为默认浏览器始终由用户在 Windows 设置中决定。
- 无托盘、后台服务、文件/注册表监控、计划任务、开机自启或常驻更新进程。

## 2. 项目树与模块职责

```text
ChromeSwitch.sln
build.ps1
ARCHITECTURE.md
HOW_TO_TEST.md
DELIVERY_AUDIT.md
src/ChromeSwitch.Updates/
  GitHubReleaseClient.cs
src/ChromeSwitch/
  ChromeSwitch.csproj
  app.manifest
  Program.cs
  App.xaml
  App.xaml.cs
  Core/
    Models/
    Abstractions/
    Services/
    Persistence/
  System/
    Files/
    Paths/
    Input/
    Browsers/
    Chrome/
    Icons/
    Processes/
    Registration/
    Registry/
    Settings/
  UI/
    ViewModels/
    Views/
    Services/
    Input/
    Placement/
    Imaging/
    Styles/
tests/ChromeSwitch.Tests/
  Architecture/
  Core/
  Persistence/
  System/
  UI/
  Program.cs（仅测试工程识别 --concurrency-probe）
tests/SafeSmoke.ps1（仅非法输入拒绝路径的非阻塞安全冒烟）
artifacts/
  build-info.json
  publish/win-x64/
```

| 模块 | 职责 |
|---|---|
| `Program` | 在任何 WPF/异步发现前采集原始命令行、args 和左右 Shift 快照。 |
| `App` | 唯一生产组合根；执行启动计划，管理主窗口和外部链接进程的显式关闭。 |
| `Core/Models` | 不可变 URL、目标、目录、配置、规则、会话、结果与注册状态模型。 |
| `Core/Abstractions` | 输入、发现、持久化、注册、启动和 UI 可调用端口。 |
| `Core/Services` | 严格解析、主机规范化、规则匹配、目录编排、目标重解析、启动计划与选号事务。 |
| `Core/Persistence` | 严格 JSON、锁内重读合并、原子改名、scoped 配置合并、原子替换与恢复。 |
| `System/Files` | 本地路径、文件存在性、驱动器、大小、属性、重解析目标和只读流。 |
| `System/Paths` | 从 `Environment.ProcessPath` 定位 exe 及同目录 JSON。 |
| `System/Input` | `GetAsyncKeyState` 的左右 Shift 瞬时状态。 |
| `System/Browsers` | 登记命令安全提取、四视图 StartMenuInternet 枚举和显示名回退。 |
| `System/Chrome` | 七级 chrome.exe 定位、固定 Local State 只读解析与 Profile/头像边界。 |
| `System/Icons` | 本地 HICON 提取及受控句柄所有权。 |
| `System/Processes` | 唯一直接浏览器进程启动后端，使用 `ArgumentList`。 |
| `System/Registry` | 真实注册表后端与可测试的最小读/写抽象。 |
| `System/Registration` | HKCU 白名单注册、状态、内存变更日志、回滚与所有权清理。 |
| `System/Settings` | 固定无参 `ms-settings:defaultapps` 的唯一 Shell 入口。 |
| `UI/ViewModels` | 选号状态机、管理编辑、dirty/版本门控和可绑定展示属性。 |
| `UI/Views` | PickerWindow 与 MainWindow；代码后置只转发输入、焦点和窗口事件。 |
| `UI/Services` | 中文提示、持久剪贴板、外部/预览弹窗生命周期。 |
| `UI/Input` | 主键盘、小键盘、方向、Tab、Enter、Esc 与 Ctrl 映射。 |
| `UI/Placement` | 光标屏定位、当前监视器 DPI、工作区夹取与同 DPI 跨屏处理。 |
| `UI/Imaging` | 头像有界解码、图标转换释放、稳定首字降级。 |
| `UI/Styles` | 两个窗口共用 `GlassSurface` 背景模板与深浅色资源。亚克力不可用时保留渐变、微颗粒和实色底板。 |

### 依赖方向

```text
Program → App → Core + SystemLayer + UI
Core 仅依赖 BCL；不得引用 SystemLayer 或 UI。
SystemLayer 依赖 Core + Windows/BCL；不得引用 UI。
UI 依赖 Core 抽象和 SystemLayer 公开适配；View 不组合注册表、进程或 Chrome 业务。
```

生产程序集只有一个 `ChromeSwitch.dll`；层边界通过目录、命名空间、可见性和架构测试维护。物理目录 `System/` 对应 C# 命名空间 `ChromeSwitch.SystemLayer`，禁止使用会遮蔽 `global::System` 的 `ChromeSwitch.System`。

## 3. 公开数据模型

### 3.1 URL、目标和目录

| 类型 | 公开内容 |
|---|---|
| `ValidatedUrl` | `OriginalText`、`ParsedUri`、`DisplayHost`、`NormalizedHost`。打开和复制只使用 `OriginalText`。 |
| `OpenTargetKind` | `ChromeProfile`、`OtherBrowser`。 |
| `LaunchMode` | `Normal`、`Incognito`。 |
| `OpenTarget` | `Kind`、`Id`；只存逻辑 ID，不含 exe 或命令。 |
| `ResolvedLaunchTarget` | `Target`、`ExecutablePath`；只能由当前发现源重解析产生。 |
| `LaunchRequest` | `Target`、`Url`、`Mode`；构造时拒绝 OtherBrowser + Incognito。 |
| `ChromeInstallation` | `ExecutablePath`。 |
| `ChromeProfile` | `ProfileId`、`DisplayName`、`Subtitle`、`AvatarFilePath`。 |
| `OtherBrowser` | `RegistrationId`、`DisplayName`、`ExecutablePath`。 |
| `CatalogSnapshot` | 完整 Chrome/其他浏览器列表、两类可见列表、统一 `VisibleTargets`、`HasVisibleTargets`、`Empty`。 |
| `CatalogServiceResult` | `Catalog`、只读 `Warnings`。 |
| `IconHandle` | `Value` 和 `Dispose()`；调用方取得 HICON 所有权。 |

### 3.2 配置、规则与结果

| 类型 | 公开内容 |
|---|---|
| `ChromeDisplayPreferences` | 只读 `Order`、`Hidden`，静态 `Empty`。 |
| `OtherBrowserDisplayPreferences` | 同上，独立类别。 |
| `AppConfig` | `ChromeProfiles`、`OtherBrowsers`，静态 `Empty`。 |
| `DomainRule` | 规范化 `Host`、单一 `Target`。 |
| `RuleIssue` | `Index`、`Code`、`UserMessage`。 |
| `UserError` | 内部 `Code` 与面向用户的中文 `UserMessage` 分离。 |
| `OperationResult<T>` | `IsSuccess`、`Value`、`Error`，静态 `Success`/`Failure`；规则未命中使用成功空值而非异常。 |
| `CatalogReadResult<T>` | `Items`、`Warnings`、`FatalError`、`IsSuccess`。 |
| `ConfigReadResult` | `Config`、`Warnings`、`FatalError`、`IsSuccess`。 |
| `RuleReadResult` | `Rules`、`Issues`、`FatalError`、`IsSuccess`。 |
| `ProcessLaunchResult` | `ProcessId`；只表示创建请求被接受。 |
| `LinkCompletion` | `Origin`、`RuleSaved`、`LaunchResult`。 |

### 3.3 启动与会话

| 类型 | 公开内容 |
|---|---|
| `StartupSource` | `Management`、`ManualUrl`、`RegisteredUrl`、`ManagementPreview`。 |
| `StartupInputKind` | `Management`、`Url`、`Invalid`。 |
| `StartupInput` | `Kind`、`Source`、`RawUrl`、`Error`；静态 `Management()`、`Url()`、`Invalid()`。 |
| `PickerOrigin` | `ExternalUrl`、`ManagementPreview`。 |
| `PickerSession` | 独立 `SessionId`、不可变 `Url`、`Origin`、`ForcedByShift`；通过 `Create()` 生成 Guid。 |
| `StartupPlanKind` | `ShowManagement`、`ShowPicker`、`SilentLaunch`、`Reject`。 |
| `StartupPlan` | `Kind`、`Session`、`LaunchRequest`、`Catalog`、只读 `Warnings`、`CanRememberHost`、`Error`。 |

### 3.4 注册状态

- `RegistrationState`：`NotRegistered`、`RegisteredCurrent`、`RegisteredDifferentPath`、`IncompleteOrConflict`、`ReadFailed`。
- `RegistrationStatus`：`State`、可空 `UserMessage`。
- `RegistrationSummary`：`Changed`、`UserMessage`。
- `RegisteredCurrent` 仅表示候选注册完整，不表示已成为系统默认浏览器。

## 4. 公开端口契约

| 接口 | 方法/属性 |
|---|---|
| `ICommandLineParser` | `StartupInput Parse(string rawCommandLine, IReadOnlyList<string> arguments)`。 |
| `IUrlValidator` | `OperationResult<ValidatedUrl> Validate(string? rawUrl)`。 |
| `IHostNameNormalizer` | `NormalizeFromUri(Uri)`、`NormalizeRuleHost(string?)`，均返回 `OperationResult<string>`。 |
| `IChromeLocator` | `Task<OperationResult<ChromeInstallation>> LocateAsync(CancellationToken)`。 |
| `IChromeProfileReader` | `Task<CatalogReadResult<ChromeProfile>> ReadAsync(ChromeInstallation, CancellationToken)`。 |
| `IOtherBrowserDiscovery` | `Task<CatalogReadResult<OtherBrowser>> DiscoverAsync(CancellationToken)`。 |
| `IOpenTargetResolver` | `Task<OperationResult<ResolvedLaunchTarget>> ResolveAsync(OpenTarget, CancellationToken)`。 |
| `IRuleMatcher` | `OperationResult<DomainRule?> Match(string normalizedHost, IReadOnlyList<DomainRule> rules)`。 |
| `IConfigRepository` | `LoadAsync`、两类 `Save...PreferencesAsync`，均使用 CancellationToken。 |
| `IRuleRepository` | `LoadAsync`、`UpsertAsync(hostText,target,ct)`、`DeleteAsync(hostText,ct)`。 |
| `IStartupCoordinator` | `Task<StartupPlan> CreatePlanAsync(StartupInput input, bool shiftPressed, CancellationToken)`。 |
| `ILinkHandlingService` | `CompleteSelectionAsync(session,target,rememberHost,mode,ct)`。 |
| `IBrowserLauncher` | `OperationResult<ProcessLaunchResult> Launch(LaunchRequest request)`。 |
| `IRegistrationService` | `GetStatus(currentExecutablePath)`、`Register(currentExecutablePath)`、无参 `Cleanup()`。 |
| `IWindowsSettingsOpener` | 无参 `OperationResult<bool> OpenDefaultApps()`。 |
| `IKeyboardState` | `bool IsShiftPressed()`。 |
| `IPortablePathProvider` | `ExecutablePath`、`ConfigPath`、`RulesPath`。 |
| `IIconExtractor` | `OperationResult<IconHandle> Extract(string executablePath, int preferredSize)`。 |

公开生产实现 `CommandLineParser`、`UrlValidator`、`HostNameNormalizer`、`RuleMatcher`、`OpenTargetResolver`、`LinkHandlingService`、`JsonConfigRepository`、`JsonRuleRepository` 按上述端口工作。`StartupCoordinator` 和 `CatalogService` 是 App 同程序集内使用的内部组合服务。

SystemLayer 公开适配均提供真实 Windows 参数less构造：`PortablePathProvider`、`WindowsKeyboardState`、`ChromeLocator`、`LocalStateProfileReader`、`RegistryBrowserDiscovery`、`NativeIconExtractor`、`BrowserLauncher`、`WindowsRegistrationService`、`WindowsSettingsOpener`。测试专用 internal 构造只用于假后端，不是生产命令或路径入口。

### 4.1 当前新增的内部扩展

```csharp
internal interface IRuleRenameRepository
{
    Task<OperationResult<DomainRule>> RenameAsync(
        string originalHost,
        string newHost,
        OpenTarget target,
        CancellationToken cancellationToken);
}

internal interface IScopedConfigRepository
{
    Task<OperationResult<AppConfig>> SaveChromePreferencesAsync(
        ChromeDisplayPreferences preferences,
        IReadOnlyCollection<string> discoveredIds,
        CancellationToken cancellationToken);

    Task<OperationResult<AppConfig>> SaveOtherBrowserPreferencesAsync(
        OtherBrowserDisplayPreferences preferences,
        IReadOnlyCollection<string> discoveredIds,
        CancellationToken cancellationToken);
}
```

- 原子改名在一个锁内重读、移除旧 host 与新 host 的冲突项、写入唯一新映射并校验；不使用先 Delete 后 Upsert。
- scoped 保存在一个锁内重读最新 config；当前发现项采用提交偏好，不属于发现集合的 ID 从最新文件保留，防止跨实例或暂时不可读造成过期 ID 丢失。
- 这些扩展不改变已有公开 `IRuleRepository`、`IConfigRepository` 的方法签名。

UI 的 `IUserDialogService`、`IClipboardService`、`IPickerDialogService` 为内部端口，分别负责中文提示、持久复制和弹窗关闭。ViewModel 类为 internal，但参与 WPF 普通 Binding 的属性为 public。

## 5. config.json 精确契约

### 字段表

| 路径 | 类型 | 必填/缺省 | 说明 |
|---|---|---|---|
| `schemaVersion` | 整数 | 可省略；按 `1` 读取；规范写入始终为 `1` | 大于 1 或非法值致命。 |
| `chromeProfiles` | 对象 | 可省略；默认空对象 | Chrome 显示偏好。 |
| `chromeProfiles.order` | 字符串数组 | 可省略；默认 `[]` | 元素为 `profile.info_cache` 键名。 |
| `chromeProfiles.hidden` | 字符串数组 | 可省略；默认 `[]` | 同上，隐藏不等于删除。 |
| `otherBrowsers` | 对象 | 可省略；默认空对象 | 其他浏览器显示偏好。 |
| `otherBrowsers.order` | 字符串数组 | 可省略；默认 `[]` | 元素为 StartMenuInternet 子键名。 |
| `otherBrowsers.hidden` | 字符串数组 | 可省略；默认 `[]` | 同上。 |

规范示例：

```json
{
  "schemaVersion": 1,
  "chromeProfiles": {
    "order": ["Default", "Profile 1"],
    "hidden": ["Profile 2"]
  },
  "otherBrowsers": {
    "order": ["MSEdge", "Firefox"],
    "hidden": ["Firefox"]
  }
}
```

- 文件最大 4 MiB；不存在时返回内存默认值，不创建文件。
- 重复 ID 首次有效并产生中文警告；非法路径、根路径、分隔符、`.`、`..`、控制字符和开关样文本不能成为有效 ID。
- 保存一个类别不会覆盖另一类别；规范写入包含两个类别及四个数组。

## 6. rules.json 精确契约

| 路径 | 类型 | 必填/缺省 | 说明 |
|---|---|---|---|
| `schemaVersion` | 整数 | 可省略；按 `1` 读取；写入为 `1` | 未来版本拒绝覆盖。 |
| `rules` | 对象数组 | 可省略；默认 `[]` | 每条规则只有一个目标。 |
| `rules[].host` | 字符串 | 必填 | 保存前统一规范化。 |
| `rules[].target` | 对象 | 必填 | 逻辑目标。 |
| `rules[].target.kind` | 字符串 | 必填 | 精确小写 `chromeProfile` 或 `otherBrowser`。 |
| `rules[].target.id` | 字符串 | 必填 | Chrome 目录键名或其他浏览器登记 ID。 |

```json
{
  "schemaVersion": 1,
  "rules": [
    {
      "host": "example.com",
      "target": { "kind": "chromeProfile", "id": "Default" }
    },
    {
      "host": "xn--fsqu00a.xn--0zwm56d",
      "target": { "kind": "otherBrowser", "id": "Firefox" }
    },
    {
      "host": "2001:db8::1",
      "target": { "kind": "chromeProfile", "id": "Profile 1" }
    }
  ]
}
```

- 文件最大 4 MiB。
- 不定义或采信 `exePath`、`command`、`arguments`、`shell`、`profilePath`、`url` 等执行字段。
- 规则按规范化的 host 和可选 pathPrefix 匹配。优先级依次为精确域名带路径、精确域名、通配域名带路径、通配域名。同级按域名后缀长度再按路径长度选择。路径使用 OrdinalIgnoreCase 比较，非 ASCII 字符与 URI 转义形式等价，编码的斜杠不作为分段符。
- 同一规范化模式出现多个原始项时，包括有效项与无效 target 项混合，该模式全部退出自动匹配。显式覆盖、导入对应有效规则或原子改名可修复冲突。

### 规则备份与刷新

- 备份路径与当前程序、config.json 或 rules.json 路径重合时拒绝导出。导入只合并有效规则，按条目索引统计跳过数量，保留已有规则的位置和本地扩展字段。新增条目保留来源中的扩展字段。合并后整体验证，再原子写入并回读校验。
- 保存、删除或导入后只刷新规则和相关提示，保留现有账号行、图片和未保存的排序。若新保存的规则不在筛选结果中，清空筛选并选中该规则。
- 来源进程名只移除末尾的 `.exe`，内部点号保留。链接净化仅查看第一个 `#` 之前的查询串。

## 7. 兼容、损坏与未知字段

| 情况 | 读取/写入行为 |
|---|---|
| 文件不存在 | 返回内存空默认，不创建文件。 |
| 空文件、JSON 语法损坏、根类型错误 | 对应文件致命错误，禁止保存覆盖。 |
| 已知配置字段类型错误 | config 整体致命错误。 |
| 根对象或已知配置对象重复已知属性 | 整体致命错误。 |
| 规则项重复已知属性 | 仅该项无效并警告；原始结构在无关保存中保留，不能静默洗白。 |
| 非法 `schemaVersion` 或高于 1 | 致命错误，原字节不变。 |
| v1 未知字段 | 不参与执行；普通写回保留。已有规则 upsert 时保留规则级与 target 级未知字段。 |
| 过期 ID | 不生成卡片；管理 UI 使用 scoped 保存保留当前未发现的 ID。底层普通整类保存按调用方提交的完整数组替换该类别，不能把它误当成 scoped 保存。 |
| 某个 Chrome/浏览器项损坏 | 跳过该项并警告，其他项目继续。 |
| config 或 rules 单独损坏 | 只禁用对应功能，另一功能区仍可读取/管理。 |

写入使用 `JsonDocument` 分层检查重复已知属性，再以 JSON DOM/原始 `JsonElement` 保留未知字段和无效规则结构，避免 `JsonNode.Parse` 的重复属性覆盖改变语义。

## 8. 启动、选号与退出状态机

### 8.1 输入采集与解析

1. `Program.Main` 先保存 `Environment.CommandLine`、入口 args、左右 Shift 快照，再创建 App。
2. 无用户参数且原始参数区为空白：`ShowManagement`。
3. 无注册标记且恰好一个参数：手工 URL。
4. 首个用户参数精确为 `--single-argument`：从原始参数区截取标记后的完整载荷。
5. 注册载荷只去分隔/末端传输空白和一对包裹整段的外层双引号；不 join args、不拆词、不预解码 `%22`。
6. 多余手工参数、孤立标记、错误大小写或非首位标记均安全拒绝。
7. URL 必须是合法绝对 http/https，含有效 `Uri.Host` 和端口；ASCII 控制字符显式拒绝。

### 8.2 URL 启动计划

| 条件 | 计划与终态 |
|---|---|
| 非法输入 | `Reject`；中文提示关闭后显式退出，零浏览器启动。 |
| 致命 config/rules 错误 | 禁止静默分流，准备选号，禁用记住。 |
| 剪贴板、扩展协议或管理预览 | 强制选号，跳过域名和来源应用自动分流。 |
| Shift 已按下 | 跳过本次规则匹配，不改规则，进入选号。 |
| 有效规则且目标仍存在 | `SilentLaunch`；直接 exe 普通启动，成功后不创建窗口并退出。 |
| 规则目标失效 | 保留规则，提示失效，进入选号，不自动换目标。 |
| 未命中 | 创建独立 PickerSession，构建完整目录并显示选号。 |
| 无参数 | 只显示管理主窗口，明确关闭后退出。 |

有效 Chrome 自动规则只定位 Chrome、读取 Local State/Profile，不枚举其他浏览器或解码图片；有效其他浏览器规则只重解析该登记目标，不读取 Local State。

### 8.3 Picker 状态与动作

状态为 `Selecting → Submitting → Completed/Cancelled`。通过 `Interlocked.CompareExchange` 保证一次动作；只有保存/复制失败回到 Selecting 后才可重试。

| 动作 | 规则写入 | 浏览器 | 外部 URL | 管理预览 |
|---|---|---|---|---|
| 普通打开，未记住 | 否 | Normal 指定目标 | 成功后退出 | 关闭弹窗、刷新并回管理 |
| 普通打开，勾选记住 | 先 upsert 当前 host | 保存成功后 Normal | 成功后退出 | 成功后刷新并回管理 |
| 无痕 | 绝不写 | 当前支持隐私模式的目标 | 成功后退出 | 返回管理 |
| 复制 | 绝不写 | 否 | 持久复制成功后退出 | 返回管理 |
| 齿轮或 `Ctrl+,` | 绝不写 | 否 | 结束选号后在同一进程打开管理中心 | 回到原管理窗口并保留编辑内容 |
| Esc/激活后失焦/关闭 | 否 | 否 | 退出 | 仅结束预览 |
| 保存失败 | 未提交或已恢复 | 否 | 留原窗口 | 留预览窗口 |
| 启动失败 | 若已保存则保留 | 创建失败 | 中文提示后退出 | 提示、刷新并回管理 |

- `OpenManagement` 与取消共用从 Selecting 到 Cancelled 的原子状态转换。只有成功取得本次操作权的齿轮请求才返回 `PickerExit.OpenManagement`。App 等选号窗关闭后再进入管理流程。
- Ctrl+数字、Ctrl+点击与无痕按钮支持已识别的其他浏览器。当前选项不支持隐私窗口时禁用无痕按钮，I 键也不切换到其他账号。
- 关闭搜索时保留已选浏览器的可见性。手动收起其他浏览器会把选中项移回可见的 Chrome 账号。
- 窗口激活前的失焦不取消；激活且 Selecting 时失焦才取消。
- 保存、复制、错误框、启动和预览返回期间抑制失焦取消。

### 8.4 管理预览与多实例

1. 管理预览复用同一 URL 验证器，非法输入不创建会话。
2. 来源固定为 `ManagementPreview`，即使有命中规则也强制选号。
3. 预览时隐藏管理窗口。返回时重新显示并激活原窗口。普通完成或取消会刷新配置、规则、目录和注册状态，齿轮返回不刷新，以免覆盖草稿。
4. 同一管理窗口禁止第二个并行预览。
5. 外部链接不采用单实例转发；每个进程有独立 Guid、URL、ViewModel 和动作门闩。
6. 唯一跨进程同步是短命 JSON 锁，锁不携带 URL，也不等待窗口。

### 8.5 外观与自动保存

- 没有有效外观偏好时使用浅色。管理中心与外部选号窗复用各自启动时读取的配置，静默分流无需额外读取主题。
- 勾选隐藏时由点击处理程序读取控件的新值，通过 ViewModel 更新隐藏状态与编辑版本。自动保存成功后，若版本已变化且仍启用自动保存，继续写入最新快照。失败时保留未保存提示，避免自动重试。

## 9. 跨进程事务与原子写入

### 9.1 锁

- config/rules 分别使用独立锁。
- 锁名：`Local\ChromeSwitch.Json.<完整路径的 SHA-256 小写哈希>`；路径按 Windows 不区分大小写规范化。
- 等待上限 5 秒；超时返回 `LOCK_TIMEOUT`。
- `AbandonedMutexException` 按已获锁处理，但必须重读正式文件。
- `WaitOne` 与 `ReleaseMutex` 在同一 OS 线程；锁内没有 await。
- 不嵌套两类锁，不持锁显示窗口、等待用户、加载图片或启动浏览器。

### 9.2 锁内顺序

1. 获取对应文件锁。
2. 重新读取并严格验证磁盘最新正式文件。
3. 合并类型化意图：类别保存、scoped 合并、规则 upsert/delete/rename。
4. 再次验证合并结果与 host 唯一性。
5. 同目录创建唯一 `.<文件名>.<pid>.<guid>.tmp`，`CreateNew` + `FileShare.None`。
6. 写 UTF-8 无 BOM，`Flush(true)`，关闭流。
7. 已有正式文件使用 `File.Replace(temp,target,bak,true)`；不存在则 `File.Move(temp,target,false)`。
8. 替换后重读解析并确认本次意图，成功后删除备份。
9. finally 清理本次临时文件并释锁；仅清理本程序命名且超过 24 小时的其他残留。

禁止直接 `WriteAllText` 覆盖正式文件、先删后移、失败时改存 APPDATA。

### 9.3 失败与并发

- 锁超时或最新文件损坏：不写临时文件。
- 临时创建、写入、Flush，以及确认尚未生效的 Replace/Move 失败：原正式文件不变。
- Replace/Move 已落盘后才抛异常时，根据临时文件、目标与备份现场识别“可能已经替换”，进入恢复流程，不仅依赖正常返回后的布尔标记。
- 替换后校验失败：已有文件用备份原子恢复；新建文件删除本次坏文件以恢复“不存在”。
- 恢复失败：保留新文件与备份现场，返回中文错误，不继续覆盖。
- 不同 host 并发 upsert 全保留；同 host 最后提交者胜出。
- 规则保存成功后启动失败不会回滚规则，错误明确为“规则已保存，但启动失败”。
- 外部编辑器不遵守命名 Mutex；只能保证本程序读取原子快照，不能保证与非协作编辑器业务合并。

## 10. Windows 发现与安全启动

### 10.1 Chrome 最小读取

- chrome.exe 定位顺序：HKCU64、HKCU32、HKLM64、HKLM32 的 App Paths，然后 ProgramFiles、ProgramFiles(x86)、LOCALAPPDATA 标准路径。
- 仅接受本地、绝对、存在且文件名精确为 `chrome.exe` 的路径；拒绝 UNC、映射网络驱动器、URI、相对路径和不存在文件。
- 对 exe 重解析点读取最终目标并再次检查本地性、文件存在性和所需文件名；发现与启动都会拒绝指向当前 ChromeSwitch 的别名，网络最终目标不做存在性探测。
- Local State 固定为 `%LOCALAPPDATA%\Google\Chrome\User Data\Local State`，最大 16 MiB，`FileAccess.Read` + `ReadWrite|Delete` 共享。
- 只遍历 `profile.info_cache` 和 `name/user_name/gaia_name/gaia_picture_file_name`。
- 显示名取非空 name，否则 ProfileId 并警告；副标题依次 user_name、gaia_name、null。
- Profile 目录必须真实存在、ID 合法、直接父目录为固定 User Data；目录祖先与重解析目标不得越界。
- 头像只取合法单段 `gaia_picture_file_name`，最终文件位于对应 Profile、本地非网络卷、最大 8 MiB；失败使用稳定首字头像。
- 不读 `icon_resource` 或任何其他 Chrome 数据文件。

### 10.2 其他浏览器

- 顺序：HKCU64 → HKCU32 → HKLM64 → HKLM32 的 `Software\Clients\StartMenuInternet`。
- 同 RegistrationId 先到先得，后续重复产生非致命警告。
- 显示名优先客户端默认字符串；为空时仅对 `@...` 的 LocalizedString 调用本地 SHLoadIndirectString；失败用 ID。
- 排除 ChromeSwitch、自身 exe、chrome.exe 和明确 Google Chrome。
- 登记命令只提取无歧义本地 exe，忽略 `%1`、URL、Profile 和其他参数。
- 网络路径在文件/目录存在性检查前拒绝，避免 SMB 探测。
- 图标仅从已验证本地 exe 提取；失败降级，不联网。
- config/rules 只保存 RegistrationId；每次启动前重新发现路径。

### 10.3 启动与防递归

- `FileName` 仅为当次重解析的本地绝对 exe。
- `UseShellExecute=false`，`WorkingDirectory` 为 exe 目录，不使用 `.Arguments`。
- Chrome Normal：`--profile-directory=<ProfileId>`、原始 URL。
- Chrome Incognito：`--profile-directory=<ProfileId>`、`--incognito`、原始 URL。
- 其他浏览器：只有原始 URL 一个参数。
- URL、ProfileId、登记文本均不经过 Shell 或环境变量展开；编码引号、`&`、管道和开关文本只是参数数据。
- 指向 ChromeSwitch 自身直接拒绝；失败不调用系统默认程序，不自动重试或换目标。
- 不等待浏览器退出，不监控网页或浏览器进程。
- `WindowsSettingsOpener` 是唯一 `UseShellExecute=true` 的例外，只使用固定 `ms-settings:defaultapps`，无 URL 参数。

## 11. 注册表精确契约

以下 `EXE` 为当前真实 ChromeSwitch.exe 本地绝对路径，`ICON` 为 `"<EXE>",0`，`COMMAND` 为 `"<EXE>" --single-argument %1`。所有写入值均为 `REG_SZ`。

| 键 | 值名称 | 数据 |
|---|---|---|
| `HKCU\Software\Clients\StartMenuInternet\ChromeSwitch` | `(Default)` | `ChromeSwitch` |
| 同上 `\DefaultIcon` | `(Default)` | `ICON` |
| 同上 `\Capabilities` | `ApplicationName` | `ChromeSwitch` |
| 同上 | `ApplicationDescription` | `在本机 Chrome Profile 或其他浏览器之间分流 http/https 链接` |
| 同上 | `ApplicationIcon` | `ICON` |
| 同上 `\Capabilities\URLAssociations` | `http` | `ChromeSwitchURL` |
| 同上 | `https` | `ChromeSwitchURL` |
| 同上 `\shell\open\command` | `(Default)` | `COMMAND` |
| `HKCU\Software\RegisteredApplications` | `ChromeSwitch` | `Software\Clients\StartMenuInternet\ChromeSwitch\Capabilities` |
| `HKCU\Software\Classes\ChromeSwitchURL` | `(Default)` | `ChromeSwitch URL` |
| 同上 | `URL Protocol` | 空字符串 |
| 同上 `\DefaultIcon` | `(Default)` | `ICON` |
| 同上 `\shell\open\command` | `(Default)` | `COMMAND` |

- 不创建 FileAssociations、其他协议、其他 ProgID 或 StartMenuInternet 其他浏览器子键。
- 不写 HKLM、Classes\http/https、Run、UserChoice、OpenWithList 或 WOW6432Node 补偿项。
- 写客户端和 ProgID 后，最后写 RegisteredApplications 作为提交点。
- 只允许创建 ChromeSwitch 客户端、ChromeSwitchURL 及其子键；`Software`、`Clients`、`Classes`、`RegisteredApplications` 等标准父键必须已经存在，缺失时按 CS-REG-103 安全失败，不创建白名单外祖先键。
- 已有完全相同值跳过；路径变化更新全部 ICON/COMMAND。
- 注册前快照原值、原类型和键存在性；失败逆序恢复，回滚失败明确提示。
- 身份值明确属于其他应用时返回 `REG_CONFLICT`，不覆盖。
- 注册成功不代表已设默认；Windows 候选不出现时停止并报告，不扩大注册范围。

### 清理

1. RegisteredApplications 仅当 ChromeSwitch 值数据等于预期 Capabilities 路径时删除单值，父键和其他应用值不动。
2. 客户端/ProgID 必须找到明确自有身份且无冲突；身份缺失或冲突时保留并报告。
3. 只删除已知值，按 URLAssociations → Capabilities → command/open/shell → DefaultIcon → 根键顺序删除空键。
4. 未知值、未知子键、非字符串未知数据均保留并报告“存在非本程序数据，未删除”。
5. 清理失败使用同样的日志尽力恢复；重复清理幂等。
6. 不删除 config/rules/exe，不清剪贴板，不结束浏览器。
7. 清理后提示用户在默认应用中重新选择浏览器；若当前仍为默认，切换前链接可能失败，程序不修改 UserChoice。

## 12. 构建、发布与当前证据

固定参数：Release、`net10.0-windows`、`win-x64`、SelfContained=true、PublishSingleFile=true、PublishReadyToRun=true、IncludeNativeLibrariesForSelfExtract=true、PublishTrimmed=false、PublishAot=false；关闭单文件压缩和 InvariantGlobalization。

执行：

```powershell
pwsh -NoProfile -File .\build.ps1
```

脚本要求 Windows x64 + .NET 10 SDK，只发布生产项目，输出 `artifacts/publish/win-x64/`。目录含 config/rules/Local State 时拒绝清理；发布后拒绝旁置 DLL、测试、个人配置或 Chrome 数据。构建信息写入 `artifacts/build-info.json`，包含 SDK、OS、架构、参数、文件清单、大小与 SHA-256。首次复制后的单文件自解压与杀毒扫描需单列；后续冷/热启动性能按 `HOW_TO_TEST.md` 验证。

发布时更新生产项目 Version 和 app.manifest，在 `releases/v<版本>.md` 添加对应说明。此类说明合入 main 会触发 Windows Release 流程，也可在 main 手动触发。流程重新测试、构建并核验单文件，用通过验证的提交创建同版本标签和 GitHub Release，拒绝覆盖已有发布。

## 13. 修改范围与不可破坏红线

### 修改范围

| 修改意图 | 允许范围 | 必须同步 |
|---|---|---|
| 界面美化 | UI Views/Styles、必要展示属性和图像适配 | 视觉/DPI/键盘回归，不改变 URL/规则/注册/启动行为。 |
| Profile/规则/配置修正 | Core 对应服务/模型/仓储、必要 UI 适配与测试 | 精确 JSON、兼容、原子事务、文档和测试；不得改变安全启动。 |
| Windows 发现/注册/启动修正 | System 对应适配、必要管理入口和测试 | 注册清单、启动协议、风险与测试手册；不得放宽 Core 校验。 |
| 构建修正 | csproj、build.ps1、发布文档与干净 VM 测试 | 固定发布参数、性能边界；不得引入网络/数据库。 |
| 首版外能力 | 先列冲突、影响和回退方案，取得用户明确批准 | 先获授权更新需求与设计，再实现。 |

### 全部红线

1. **零驻留**：禁止托盘、后台服务、开机自启、计划任务、守护进程、文件监控、隐藏更新。
2. **默认离线**。仅允许上文所列的用户手动更新请求。禁止自动检查、遥测、在线错误上报、远程配置和在线头像。
3. **Chrome 最小化**：只读固定 Local State 和合法本地头像；禁止其他 Chrome 数据与任何写回。
4. **注册范围**：只允许本文 HKCU 三处；禁止 HKLM、其他 Classes、http/https、Run、UserChoice 和提权。
5. **默认应用尊重用户**：只打开固定设置页，不强制或绕过 Windows 确认。
6. **安全启动**：目标 URL 只能直接 exe + ArgumentList + UseShellExecute=false；禁止 `.Arguments` 拼接、Shell、解释器和默认程序回退。
7. **协议与主机**：只接受合法绝对 http/https 和有效 Uri.Host；显示主机不得从文本前缀截取。
8. **规则边界**：保持精确域名、泛子域名和分段路径前缀的优先级。不得依据查询串、锚点或端口更改目标。
9. **持久化边界**：exe 同目录 JSON，无数据库或 APPDATA 替代；保存必须锁内重读合并和原子替换。
10. **生命周期行为**：不得取消 Shift、Esc/失焦、数字秒选、规则优先、无痕、复制、其他浏览器、免注册测试；普通 URL 退出，预览回管理。
11. **技术与交付**：保持 C# + WPF、.NET 10、自包含单文件 + R2R；禁止 Electron/WebView2；完整源码与文档不得省略关键实现。
12. **范围变更**：突破任一红线前必须列冲突、影响、回退方案并取得用户明确批准。

### Schema 变更

新增可选字段必须说明默认值、读写兼容和未知字段保留；破坏性变更必须提升 schemaVersion 并提供明确迁移方案。旧程序遇到更高版本仍拒绝覆盖，不能强行降级。任何字段、启动命令、注册值或交互变更都需同步架构、测试手册和对应测试。

## 14. Git 交接建议

- 只有用户明确要求时才执行提交、推送、标签或发布操作。
- 审阅时先查看 `git status --short` 和完整 diff，确认 requirements.md、spec.md、design.md 未被实现误改。
- 建议按 Core、SystemLayer、UI、测试、构建与文档拆分小型可审阅变更。
- 忽略 artifacts、bin、obj、TestResults、临时文件、真实 config/rules、Local State、头像、邮箱、Cookie 和令牌。
- 单文件 exe 默认不进入源码提交，由 build.ps1 重现；发布渠道由用户决定。
- 真实 Windows 验收完成前不得标记“全部验收通过”；测试证据必须与实际环境和结果对应。
