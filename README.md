# ChromeSwitch

轻量、纯离线、零后台驻留的 Windows 浏览器账号与多浏览器分流工具。  
点击外部 `http/https` 链接时弹出紧凑选号窗，一键选择要使用的 **Google Chrome 账号（Profile）**、**Microsoft Edge / Chrome Beta / Canary 多通道账号**或其他已安装浏览器，并支持通配符域名、路径前缀与来源应用感知分流。

**[下载最新 Windows x64 单文件版](https://github.com/shiwoxiaobailong0828-maker/ChromeSwitch/releases/latest/download/ChromeSwitch.exe)** · [v1.3.0 更新说明](releases/v1.3.0.md)

升级时退出 ChromeSwitch，先备份同目录中的 `config.json` 和 `rules.json`（若有），只替换原位置的 `ChromeSwitch.exe`。保持路径不变即可沿用原注册信息。

## 核心特性（v1.3.0）

- **极简秒开 Command Palette 选号窗**：
  - 选号窗和管理中心共用暖橙毛玻璃背景。首次使用默认浅色，已有的深色、浅色或跟随系统偏好继续生效。Windows 关闭透明效果时仍保留暖色渐变，实际模糊随系统设置而变化。
  - 点击选号窗右上角的**齿轮**或按 `Ctrl+,` 进入管理中心，调整账号、浏览器、规则和外观。本次链接不会打开，也不会写入规则。从管理预览进入时回到原窗口，保留当前编辑内容。
  - 选号窗轻微缩放淡入并保持置顶，避免被其他置顶窗口遮挡。
  - 顶部显示目标域名胶囊、来源应用标签（如 `来自 Feishu`）、URL 路径摘要与追踪参数净化提示；支持 **`/` 或 `Ctrl+F` 实时筛选账号**。
  - 全键盘单键闭环：`1`～`9`、`Ctrl+数字`（无痕/隐私）、`R`（记住此域名）、`I`（当前选中无痕/隐私打开）、`C`（复制链接）、`Space`（展开/收起其他浏览器）、方向键、`Enter`、`Esc`。
  - 智能支持多浏览器无痕/隐私启动（Chrome / Brave / Vivaldi / Chromium / Opera `--incognito`，Edge `--inprivate`，Firefox / LibreWolf / Zen `-private-window`）。
- **强悍且安全的分流规则**：
  - 支持精确域名（`github.com`）、泛子域名（`*.company.com`）与 URL 路径前缀（`github.com/org/*`），优先匹配精确域名，其次匹配泛域名。同类规则中带匹配路径的优先，再按域名后缀长度和路径长度从长到短选择。按住 `Shift` 点击链接可临时跳过规则强制选号。
  - **来源应用感知分流（可选）**：零驻留检测父进程（如 `Feishu`、`WeChat`、`OUTLOOK`、`QQ`），默认安全高亮预选对应账号，也可设为静默直达。
  - 管理中心支持**头像/浏览器图标展示、拖拽排序、即时自动保存开关、规则搜索筛选与 JSON 导入/导出备份**，并在程序目录不可写时启动即预警。
- **可选 URL 追踪参数净化**：开启后在打开与复制链接时自动移除 `utm_*`、`fbclid`、`gclid`、`spm` 等常见追踪参数，完整保留 `#` 后的网页路由和锚点。
- **生态外挂与外部联动**：
  - **配套浏览器扩展**：见 [`extensions/chromeswitch-companion`](extensions/chromeswitch-companion/README.md)，在 Chrome/Edge 内一键唤起 `chromeswitch://pick?url=...` 换号重开（强制弹窗，绝不静默跳转）。
  - **剪贴板直达 & 任务栏 Jump List**：支持 `ChromeSwitch.exe --clipboard` 提取剪贴板网址强制弹出选号窗，即使已有静默分流规则也会等待选择。也可通过任务栏右键菜单进入。
  - **效率启动器 / CLI 契约**：支持 `--list-targets [--json]` 与 `--open --target <id> [--kind chromeProfile|otherBrowser] [--incognito] <url>`，方便对接 PowerToys Run / Flow Launcher / AutoHotkey。
- **便携绿色、纯离线、零驻留**：
  - 单文件自包含 `ChromeSwitch.exe`（Windows x64，无需安装 .NET 运行时），零联网、零遥测、零后台常驻进程（选完即退）。
  - 仅在运行时只读本机 Chrome/Edge `Local State` 显示名、主题色与本地头像，不触碰 Cookie/密码/历史记录。

## 快速上手

1. 前往仓库右侧 **[Releases](../../releases)** 下载最新的 `ChromeSwitch.exe`。
2. 放入任意**普通用户可写**的固定文件夹（如 `D:\Tools\ChromeSwitch\ChromeSwitch.exe`，**请勿放入 `C:\Program Files`**）。
3. 双击 `ChromeSwitch.exe` 打开管理中心：
   - 调整账号顺序、规则与外观偏好；
   - 点击底部 **「一键注册到系统」** → **「打开 Windows 默认应用设置」**，将默认浏览器设为 **ChromeSwitch** 即可生效。
   - 如需使用浏览器换号扩展，点击 **「注册扩展协议 (chromeswitch://)」** 并按 [`extensions/chromeswitch-companion/README.md`](extensions/chromeswitch-companion/README.md) 加载扩展。

## CLI 示例

```powershell
# 输出全部可用账号与浏览器（JSON 格式，供启动器插件读取）
ChromeSwitch.exe --list-targets --json

# 用指定 Chrome Profile 无痕打开链接
ChromeSwitch.exe --open --target "Profile 1" --incognito https://github.com/

# 提取剪贴板中的首个 http/https 链接并弹出选号窗
ChromeSwitch.exe --clipboard
```

## 卸载与恢复

1. 双击 `ChromeSwitch.exe` 点击底部 **「一键卸载清理」**（会同时安全清理自有 `chromeswitch://` 扩展协议注册项）。
2. 在 Windows 默认应用设置中切回任意浏览器，随后删除 `ChromeSwitch` 文件夹即可。

## 从源码构建

环境要求：Windows 10/11 x64 + [.NET 10 SDK](https://dotnet.microsoft.com/download)

```powershell
# 运行构建与全量自动化测试
dotnet test ChromeSwitch.sln

# 发布自包含单文件正式版（输出至 artifacts/publish/win-x64/ChromeSwitch.exe）
pwsh -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

## 文档

- 架构与安全边界说明：[ARCHITECTURE.md](ARCHITECTURE.md)
- 测试与验收手册：[HOW_TO_TEST.md](HOW_TO_TEST.md)
- 浏览器换号扩展：[extensions/chromeswitch-companion/README.md](extensions/chromeswitch-companion/README.md)
