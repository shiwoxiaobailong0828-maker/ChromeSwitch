# ChromeSwitch

轻量、纯离线、零后台驻留的 Windows 浏览器账号与多浏览器分流工具。  
点击外部 `http/https` 链接时弹出紧凑选号窗，一键选择要使用的 **Google Chrome 账号（Profile）** 或其他已安装浏览器，并支持按域名记住自动分流。

## 核心特性

- **极简秒开选号窗**：默认仅展示本机 Chrome 账号卡片，其他已登记浏览器按需折叠展开；支持数字键 `1`～`9`、`Ctrl+数字`（无痕）、方向键、`Enter`、`Esc` 与点击外部关闭。
- **按域名自动分流**：勾选「记住此域名」后下次静默直达对应账号，无需弹窗；按住 `Shift` 点击链接可临时强制重新选号。
- **便携绿色、纯离线、零驻留**：
  - 单文件自包含 `ChromeSwitch.exe`（Windows x64，无需安装 .NET 运行时）。
  - 零联网、零遥测、零后台常驻进程（选完即退）。
  - 仅在运行时只读本机 Chrome `Local State` 显示名称与本地头像，不触碰 Cookie/密码/历史记录；排序与域名规则仅保存在 `exe` 同目录的 `config.json` 与 `rules.json` 中。

## 快速上手（换电脑 / 直接使用）

1. 前往仓库右侧 **[Releases](../../releases)** 下载最新的 `ChromeSwitch.exe`。
2. 将 `ChromeSwitch.exe` 放入任意**普通用户可写**的固定文件夹（例如 `D:\Tools\ChromeSwitch\ChromeSwitch.exe`，**请勿放入 `C:\Program Files`**，否则无法写入同目录配置文件）。
3. 双击 `ChromeSwitch.exe` 打开管理界面：
   - 可调整账号显示顺序、隐藏不常用项、维护域名分流规则；
   - 点击底部 **「一键注册到系统」** → **「打开 Windows 默认应用设置」**，将默认浏览器设为 **ChromeSwitch** 即可生效。

## 卸载与恢复

不想继续使用时：
1. 双击 `ChromeSwitch.exe` 点击底部 **「一键卸载清理」**（仅清理自身写入的当前用户候选注册表项，幂等无残留）；
2. 在 Windows 默认应用设置中切回任意浏览器，随后直接删除 `ChromeSwitch` 文件夹即可。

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
