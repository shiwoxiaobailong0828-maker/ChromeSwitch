const ticket = location.hash.slice(1);
const label = document.getElementById("status");
let finished = false;
const delivery = new AbortController();
const port = chrome.runtime.connectNative(HOST);
const ask = count => new Promise((resolve,reject) => {
  delivery.signal.addEventListener("abort", () => reject(delivery.signal.reason), {once:true});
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
  if (message.error) {
    delivery.abort();
    document.getElementById("choices").hidden = true;
    label.textContent = message.error;
    return;
  }
  let result;
  try {
    result = await receiveJob(message, chrome, ask, delivery.signal);
  } catch {
    // A thrown error can come after tabs were created. Never mark the entire
    // batch as a known failure or authorize an unsafe retry.
    result = {error:"未确认操作结果，请先检查目标窗口。"};
  }
  if (!delivery.signal.aborted) port.postMessage(result);
});
port.onDisconnect.addListener(() => {
  void chrome.runtime.lastError;
  if (!finished && !delivery.signal.aborted) {
    delivery.abort();
    document.getElementById("choices").hidden = true;
    label.textContent = "连接已过期。请关闭此页，从 ChromeSwitch 管理中心重新连接账号。";
  }
});
port.postMessage({action:"receive", ticket});
