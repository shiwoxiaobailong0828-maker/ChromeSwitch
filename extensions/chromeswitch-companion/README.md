# ChromeSwitch 换号助手（浏览器扩展）

配套 `ChromeSwitch v1.2.0+` 使用，支持在浏览器内一键把**当前网页**或**右键链接**唤起到 `ChromeSwitch` 悬浮选号窗，实现双向闭环。

## 安装步骤

1. 先打开 `ChromeSwitch.exe` 管理中心，在底部点击 **「注册扩展协议 (chromeswitch://)」**。
2. 在 Chrome / Edge 地址栏打开 `chrome://extensions`（或 `edge://extensions`）。
3. 开启右上角 **「开发者模式」** → 点击 **「加载已解压的扩展程序」** → 选择本文件夹 `extensions/chromeswitch-companion`。

## 安全说明

- 仅申请 `activeTab` 与 `contextMenus` 最小权限，无联网请求、无遥测、无读取 Cookie/历史记录。
- `ChromeSwitch` 收到 `chromeswitch://pick?url=...` 后**强制弹出选号窗**，永远不会静默跳转，防止恶意网页滥用。
