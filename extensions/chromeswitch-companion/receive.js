const ticket = location.hash.slice(1);
const label = document.getElementById("status");
let finished = false;
const port = chrome.runtime.connectNative(HOST);
const ask = count => new Promise(resolve => {
  label.textContent = "有 " + count + " 个重复网址，如何处理？";
  document.getElementById("choices").hidden = false;
  document.getElementById("reuse").onclick = () => resolve(true);
  document.getElementById("fresh").onclick = () => resolve(false);
});
port.onMessage.addListener(async message => {
  if (message.done) {
    finished = true;
    window.close();
    return;
  }
  if (message.error) { label.textContent = message.error; return; }
  try {
    port.postMessage(await receiveJob(message, chrome, ask));
  } catch {
    port.postMessage({error:"目标账号无法打开网页，请检查扩展权限。", failed:1});
  }
});
port.onDisconnect.addListener(() => {
  void chrome.runtime.lastError;
  if (!finished) {
    document.getElementById("choices").hidden = true;
    label.textContent = "连接已过期。请关闭此页，从 ChromeSwitch 管理中心重新连接账号。";
  }
});
port.postMessage({action:"receive", ticket});
