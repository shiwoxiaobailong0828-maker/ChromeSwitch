# ChromeSwitch 测试手册

## 1. 测试边界说明

本手册把测试分为“无需显示窗口的自动化”“本机安全冒烟”“本机人工交互验收”和“独立环境验收”。自动测试、静态发布或非法输入错误窗口均不能替代真实选号、Shell、默认应用、DPI、完整离线和性能验收。

## 2. 准备可写便携目录

1. 在普通用户可写、路径含中文和空格的位置建立独立测试目录，例如：

   ```text
   D:\ChromeSwitch 测试\便携版\ChromeSwitch.exe
   ```

2. 从 `artifacts/publish/win-x64/` **只复制 ChromeSwitch.exe**。PDB 不是运行必需文件。
3. 不要把测试程序放在 `C:\Program Files`、受保护系统目录或其他普通用户不可写目录。
4. 配置和规则只会生成在 exe 同目录：

   ```text
   ChromeSwitch.exe
   config.json
   rules.json
   ```

5. 已有便携目录升级时只替换 exe，先备份 config/rules；发布脚本不替代这一升级流程。
6. 自动化或无人值守冒烟必须使用独立临时目录、非阻塞 `Start-Process -PassThru`、窗口探测、WM_CLOSE 与超时强制清理。不要同步等待弹窗，也不要在本手册之外对宿主机默认应用做自动修改。
7. 不要读取或复制真实 Cookie、密码、令牌、Local State 或其他 Chrome 用户数据作为测试素材。Profile/Local State 自动测试已经使用临时合成数据；真实交互只需使用专用测试 Chrome Profile。

## 3. 从源码构建

要求 Windows x64 和 .NET 10 SDK：

```powershell
dotnet build ChromeSwitch.sln
dotnet test ChromeSwitch.sln --no-build
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

脚本会：

- 检查 Windows x64 与 .NET 10 SDK；
- 以 Release、win-x64、自包含、单文件、R2R、无裁剪、无 NativeAOT、无单文件压缩、完整全球化发布；
- 输出到 `artifacts/publish/win-x64/`；
- 若输出目录含 config/rules/Local State，停止而不是清理用户数据；
- 拒绝旁置 DLL、测试程序集、个人配置或 Chrome 数据；
- 记录 SDK、OS、架构、文件大小和 SHA-256；
- 不注册、不打开 URL、不启动浏览器、不修改默认应用。

首次 NuGet 运行包还原可能受构建机网络影响；这是构建依赖下载，不是 ChromeSwitch 运行时联网。下载失败应保留错误并重试，不能报告发布成功。

## 4. 第一阶段：免注册命令行测试

> 以下操作无需注册或修改默认浏览器。请使用交互终端并逐个关闭窗口；不要把弹窗命令放入无人值守同步循环。

设置：

```powershell
$exe = 'D:\ChromeSwitch 测试\便携版\ChromeSwitch.exe'
```

### 4.1 非法输入与参数数量

分别执行并确认出现简体中文错误、关闭后进程退出、没有浏览器启动：

```powershell
& $exe ''
& $exe '普通文本'
& $exe 'file:///C:/test.txt'
& $exe 'javascript:alert(1)'
& $exe 'data:text/plain,test'
& $exe 'ftp://example.com/file'
& $exe 'https:///missing-host'
& $exe 'https://example.com:bad/'
& $exe 'https://a.example/' 'https://b.example/'
& $exe '--single-argument'
```

预期：无目标浏览器启动，无 config/rules 新增或修改。含 NUL/CR/LF 的输入也应在安全测试中被拒绝，不需要为了测试而生成真实恶意进程。

### 4.2 未命中 URL 与原始载荷

执行：

```powershell
& $exe 'https://example.com/a%22b?x=1&next=--incognito'
```

预期：

- 弹出选号窗口，无需注册。
- 顶部真实主机为 `example.com`。
- 显示 URL 可裁剪，但实际打开/复制仍保留完整原文。
- 默认选中第一可见 Chrome；无 Chrome 时选第一其他浏览器。
- 记住复选框默认不勾选。

### 4.3 数字、方向、Tab、Enter 与一次动作

1. 使用主键盘和小键盘 1～9，确认编号先 Chrome、后其他浏览器。
2. 不存在的编号不得启动任何目标。
3. 用方向键、Tab、Shift+Tab 移动选中项，确认焦点边框与当前选中项一致；Enter 打开选中项。
4. 双击同一卡片或连续按数字，确认一次弹窗最多创建一个目标进程。
5. 普通打开、其他浏览器打开、无痕或复制成功后，ChromeSwitch 均应退出。

### 4.4 取消

分别验证：

- 弹窗激活后按 Esc；
- 弹窗激活后点击窗口外；
- 点击窗口关闭按钮。

预期：零浏览器启动、零规则/账号配置写入、外部 URL 进程退出。激活前的失焦事件不应误取消；若 Windows 前台锁阻止激活，窗口应保持可见，等待用户点击，而不是反复强抢焦点。

### 4.5 无痕与复制

1. 选中第二 Chrome，点击“无痕模式打开”，确认使用该 Profile 无痕窗口。
2. 选中其他浏览器后点击无痕，应回退到第一可见 Chrome。
3. 使用 Ctrl+数字或 Ctrl+点击 Chrome，确认直接无痕。
4. 对其他浏览器使用 Ctrl+数字/点击，应只提示“无痕模式仅支持 Chrome 账号”，不普通打开。
5. 即使勾选记住，无痕和复制都不得改变 rules.json。
6. 点击“复制链接”，待 ChromeSwitch 退出后粘贴到文本编辑器，确认与输入 URL 完全一致。

## 5. 第二阶段：管理、排序隐藏与规则

双击 exe，无参数时只显示管理主窗口。

### 5.1 两类目录排序与隐藏

1. 调整 Chrome Profile 和其他浏览器顺序，勾选/取消隐藏并分别保存。
2. 重开选号弹窗，确认顺序、隐藏和数字映射一致。
3. 隐藏有规则的 Chrome/其他浏览器，普通打开对应 host，规则仍应生效。
4. 确认隐藏不删除 Chrome Profile、浏览器或规则。
5. 仅在专用、可恢复的测试环境中暂时移除或停用某个发现源，过期 ID 不应生成卡片；保存其他显示偏好不得删除这些过期 ID。不得为此修改宿主机真实 Chrome 安装、Local State 或浏览器登记。
6. Chrome 目录暂时不可读时，Chrome 保存应禁用或明确失败，不能用空卡片覆盖已有偏好；其他浏览器功能区应继续可用。
7. 在保存尚未完成时继续修改，最终必须仍提示最新修改未保存，不能显示虚假成功。

### 5.2 规则新建、修改与删除

1. 新建 `example.com` 到指定 Chrome Profile 的规则。
2. 再建 `xn--fsqu00a.xn--0zwm56d` 到其他浏览器，以及 `2001:db8::1` 到 Chrome Profile。
3. 修改已有规则目标，确认下次命中新目标。
4. 将已有规则 host 从 `old.example` 改为 `new.example`，确认旧 host 不再分流，新 host 只有一条规则。
5. 删除规则，确认下次该 host 恢复选号。
6. 在规则编辑界面输入 `https://example.com/path`、带端口或空 host，确认被拒绝且不写规则；非法目标 ID 或路径文本应通过隔离 JSON 构造或自动化测试验证，不要在不可编辑的目标下拉框中尝试输入。
7. 保存失败时，编辑内容必须保留，状态不得显示已记住。

### 5.3 规则命中与 Shift

1. 配置 `example.com` 规则后，通过命令行打开该 host，确认全程无选号窗口，使用指定目标并退出。
2. 对 `www.example.com` 确认不匹配 `example.com`。
3. 对 `HTTPS://EXAMPLE.COM./path?x=1` 确认按同一规范化 host 命中。
4. 启动同一 URL 前先按住 Shift，**保持按住直到弹窗出现再松开**，确认强制选号且原规则不变。
5. 在 Shift 弹窗中主动勾选记住并普通打开，可按明确用户动作更新规则。
6. 启动很晚后才按 Shift 不追溯；入口只读取启动瞬间的左右 Shift 物理状态。

### 5.4 管理预览

1. 在管理窗口输入合法 URL，点击“打开选号预览”。
2. 即使已有命中规则，也必须进入选号而不是静默启动。
3. 分别测试普通打开、记住、无痕和复制，均为真实动作；完成或取消后回到管理窗口。
4. 记住成功以及“规则已保存但启动失败”后，规则列表都应刷新。
5. 预览期间不能打开第二个预览；外部链接进程仍相互独立。
6. 预览不得写注册表或修改默认应用。
7. 空值、普通文本、file/javascript 等非法输入只在管理窗口提示，不创建预览或启动浏览器。

## 6. 第三阶段：多实例与其他浏览器

### 6.1 三窗口独立 URL

使用三个独立进程，在独立测试目录中快速拉起三个不同 URL：

```powershell
$first = Start-Process -FilePath $exe -PassThru -ArgumentList 'https://one.example/'
$second = Start-Process -FilePath $exe -PassThru -ArgumentList 'https://two.example/'
$third = Start-Process -FilePath $exe -PassThru -ArgumentList 'https://three.example/'
```

逐个激活窗口并选择不同可见目标。预期：

- 三个窗口各自有独立 URL 和状态；
- 数字键只影响活动窗口；
- 每个窗口最多一次启动；
- 不出现 URL 串用或单实例转发；
- 所有普通外部动作完成后各进程退出。

若系统前台锁导致某窗口未激活，应人工点击该窗口后操作，不得把此情况记录为自动焦点通过。

### 6.2 其他浏览器

1. 确认 Edge/Firefox 等已登记浏览器出现在 Chrome 卡片下方的横向一行。
2. 点击后只向该浏览器传原始 URL，不传 Chrome Profile 或登记项原参数。
3. 勾选记住后，下次普通打开同 host 应静默使用该浏览器。
4. 仅在专用、可恢复的测试环境中卸载目标或使其暂时失效，随后应提示规则失效并允许重选，不能自动换浏览器；不得在宿主机当前环境中卸载软件或破坏真实浏览器登记。
5. 图标失败应显示稳定首字降级，不影响编号或选择。
6. ChromeSwitch 自身和 Google Chrome 不得出现在其他浏览器列表。

## 7. JSON 故障与事务测试

只在独立测试便携目录中操作，并先备份测试 config/rules。

1. 文件不存在：程序使用空默认，不因读取而创建文件。
2. 空文件、损坏 JSON、根类型错误、已知字段错类型：对应功能区中文报错，保存被阻止，原字节不变。
3. 根对象/已知配置对象重复已知属性：致命；规则项重复已知属性仅该项无效。
4. `schemaVersion` 为 0、负数、小数、字符串或大于 1：拒绝覆盖。
5. 同 host 多个原始项，包括一条有效和一条 target 无效：该 host 全部不自动匹配。
6. v1 未知字段：不执行，普通保存后保留；同 host upsert 时规则级/target 级未知字段保留。
7. 目录只读或不可写：保存明确失败，不改存 APPDATA，不虚假成功。
8. 多进程分别记住不同 host：最终规则全保留且 JSON 可解析；同 host 竞争时最后提交者胜出。
9. 外部编辑器不使用 ChromeSwitch 的 Mutex；其非协作覆盖属于已知限制，不应声称系统能保证与外部编辑业务合并。
10. 任何崩溃残留只由后续保存清理本程序命名且超过 24 小时的 tmp/bak，不得有后台清理器。

## 8. 可选注册、默认应用与清理

> 仅在可恢复的专用测试 Windows 标准用户中执行。不要在宿主机当前用户上直接尝试。不要写 HKLM、UserChoice、Run 或其他 Classes 键，不要自动修改默认应用。

### 8.1 注册前证据

1. 记录当前默认应用和允许白名单的注册表快照。
2. 记录 exe 路径、文件哈希、测试用户和 Windows 版本。
3. 在管理窗口确认当前注册状态。
4. 确认测试目录普通用户可写且不是 Program Files。

### 8.2 注册与人工选择默认应用

1. 点击“一键注册到系统”。
2. 确认提示仅表示浏览器候选已登记，不表示已设默认。
3. 逐项核对 `ARCHITECTURE.md` 第 11 节的键、值、REG_SZ、ICON 和 COMMAND。
4. RegisteredApplications 必须最后提交；注册前后差异不得超出三处白名单。
5. 点击“打开 Windows 默认应用设置”，由用户在 `ms-settings:defaultapps` 手工选择 ChromeSwitch。
6. 若候选未出现，记录系统版本并停止；不得通过增加 Classes\http/https、UserChoice 或 HKLM 写入“修复”。
7. 从微信、Outlook 和终端分别打开 http/https 链接，确认真实 Shell 行为。

### 8.3 Shell `%1` 边界

注册命令固定为：

```text
"<exe 绝对路径>" --single-argument %1
```

- 程序读取标记后的全部原始载荷，不重新 join args。
- 含空格、编码引号、`&`、管道或开关样文本的合法 URL 必须作为一个参数交给目标浏览器。
- Windows Shell 可能为含空格 URL 添加外层引号；程序只剥离包裹整段的一对引号。
- 任意未编码双引号存在传输歧义；不能形成合法 Uri 时必须拒绝。不得放宽协议校验或改用系统默认程序打开。

### 8.4 移动、重注册与清理

1. 移动/重命名 exe，再手工启动当前 exe。
2. 管理窗口应提示“程序位置已变化，请重新注册”。
3. 一键重新注册后，ICON/COMMAND 应全部指向新路径，旧路径程序不得被启动。
4. 点击“一键卸载清理”，确认只清理自有注册信息。
5. 连续清理两次均应安全幂等；未知值/子键或其他应用数据保留并报告。
6. config/rules/exe 不得因清理删除。
7. 按中文引导在 Windows 默认应用里重新选择 Chrome 或其他浏览器。
8. 若 ChromeSwitch 当前仍为默认，切换前外部链接可能暂时失败；程序不得修改 UserChoice 消除该状态。

## 9. 离线与敏感数据验收

1. 在人工可控的专用测试环境中断网，执行 Profile 发现、选号、规则维护、预览和本机浏览器拉起。
2. 监测 ChromeSwitch 进程，确认无 TCP/UDP、DNS、遥测、更新或在线资源请求。
3. 文件访问只应涉及本程序 JSON、固定 Local State、合法本地头像和已验证 exe 图标。
4. 不得读取 Cookie、Login Data、History、Bookmarks、Sessions、Cache 或其他 Chrome 数据。
5. **ChromeSwitch 自身纯离线；用户启动的浏览器访问目标网页可能联网。** 目标网页流量归属于浏览器，不归属于 ChromeSwitch。
6. 自动化不得擅自断开宿主机网卡、代理或修改网络策略；需要物理断网的项目必须人工执行并记录。

## 10. 高 DPI、长文本与资源验收

1. 分别在 100%、150%、200% 和双屏不同缩放下测试。
2. 在屏幕中央、四角和边缘触发选号，确认窗口位于鼠标所在屏工作区内。
3. 同 DPI 跨屏和仅修改 DPI 后，窗口尺寸、位置和按钮可达性应重新适配。
4. 使用超长 URL、主机名和 Profile 名，确认文本裁剪/换行，不覆盖按钮。
5. 窗口高度不足时只有中间列表滚动，记住框和底部按钮仍可达；管理窗口使用根滚动区。
6. 验证缺失、损坏、过大、越界头像均降级为稳定首字，不移除 Profile。
7. 重复开关弹窗，检查 HICON、图片引用和进程句柄不持续增长。
8. Windows 前台锁、物理 Shift、真实四角/双屏和渲染结果必须记录实测，不得由几何单元测试替代。

## 11. 发布、干净 VM 与性能

### 11.1 干净无 .NET VM

1. 准备未安装 .NET 的 Windows 10 和 Windows 11 x64 VM。
2. 只复制 ChromeSwitch.exe 到含中文与空格的普通用户可写目录。
3. 验证无需安装运行时或旁置 DLL，核心管理、选号、规则与退出流程可用。
4. 一个系统的结果不能代替另一个系统；未测系统保持未验证。

### 11.2 冷/热启动计时

- 从 OS 创建 ChromeSwitch 进程开始，到 PickerWindow 首个可见帧结束。
- 分别记录首次复制到新目录后的自解压/杀毒扫描、后续冷启动和热启动。
- 首次自解压不计入后续启动阈值，但必须单列，不得隐藏超标。
- 后续冷启动和热启动均应小于 1000 ms。
- 记录样本数、每次原始值、CPU、内存、SSD、杀毒软件、OS、发布参数和 exe 哈希。
- 目标浏览器启动及网页加载时间不计入 ChromeSwitch 启动时间。
- 有效规则路径应全程无窗口；只测量 ChromeSwitch 到进程发起启动并退出的时间。
- R2R 已启用不代表性能自动通过，未实际计时时保持未验证。

## 12. 固定退出与卸载说明

普通外部链接完成、复制、取消或失败后，ChromeSwitch 应退出；管理预览完成后只返回管理窗口。管理窗口由用户明确关闭后退出。不得通过托盘、服务、计划任务或更新进程保留后台实例。

**不想使用 ChromeSwitch 时，可在 Windows 默认应用中改回任意浏览器，或执行一键卸载清理。**
