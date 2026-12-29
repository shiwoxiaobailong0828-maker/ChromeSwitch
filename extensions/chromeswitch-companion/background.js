importScripts("common.js");

function detectDelivery(tabId, url) {
  const match = /^file:\/\/\/[^?#]*\/ChromeSwitch\.Connect\.html#([0-9a-f]{32})$/.exec(url || "");
  if (!match) return;
  // Ignore stale events after a navigation, as well as private windows.
  chrome.tabs.get(tabId).then(tab => {
    if (!tab.incognito && (tab.pendingUrl || tab.url) === url)
      return chrome.tabs.update(tabId, {url:chrome.runtime.getURL("receive.html#" + match[1])});
  }).catch(() => {});
}
chrome.tabs.onUpdated.addListener((id, change, tab) => {
  if (change.status === "complete") detectDelivery(id, tab.url);
});
async function checkExistingDeliveries() {
  for (const tab of await chrome.tabs.query({status:"complete"})) detectDelivery(tab.id, tab.url);
}
chrome.runtime.onStartup.addListener(checkExistingDeliveries);

chrome.runtime.onInstalled.addListener(() => {
  checkExistingDeliveries();
  chrome.contextMenus.removeAll(() => {
    for (const [id, title] of [["picker","用 ChromeSwitch 选号打开"],["switch","用另一个账号打开"],["both","双账号打开"],["split","新建两个窗口并分屏"]])
      chrome.contextMenus.create({id,title,contexts:["page","link"]});
  });
});

async function showPicker(url, tabId) {
  const target = "chromeswitch://pick?url=" + encodeURIComponent(url);
  if (typeof tabId === "number") await chrome.tabs.update(tabId, {url:target});
  else await chrome.tabs.create({url:target});
}

async function report(message) {
  // Keep the result in browser session memory, without storing page contents or URLs.
  await chrome.storage.session.set({result:message});
  await chrome.action.setBadgeText({text:"!"});
  await chrome.action.setTitle({title:message});
}

async function act(action, tab, link, batch) {
  const url = link || tab?.url;
  if (tab?.incognito || (!batch && !webUrl(url))) return {error:"请在普通 HTTP 或 HTTPS 页面操作。"};
  if (action === "picker") { await showPicker(url, tab?.id); return {ok:true}; }
  const {profile} = await chrome.storage.local.get("profile");
  let reply;
  try {
    reply = await chrome.runtime.sendNativeMessage(HOST,
      {action,profile,urls:batch?.urls || [url],skipped:batch?.skipped || 0,destination:batch?.destination});
  } catch {
    reply = {error:"本机连接不可用，请在管理中心连接 A 和 B。",picker:action === "switch"};
  }
  if (reply.picker && !batch) await showPicker(url, tab?.id);
  const message = receiptMessage(reply, batch);
  if (message) await report(message);
  return reply;
}

chrome.contextMenus.onClicked.addListener((info, tab) => {
  act(info.menuItemId, tab, info.linkUrl || info.pageUrl).catch(() => report("无法打开此链接。"));
});
chrome.commands.onCommand.addListener(async (action, tab) => {
  const active = tab || (await chrome.tabs.query({active:true,currentWindow:true}))[0];
  await act(action, active).catch(() => report("无法执行快捷键，请检查连接。"));
});
// The popup closes as soon as the target profile becomes active. Keep the request
// and the receipt in the worker until the operation finishes.
chrome.runtime.onMessage.addListener((msg, sender, respond) => {
  if (sender.url !== chrome.runtime.getURL("popup.html")) return;
  act(msg.action,msg.tab,null,msg.batch).then(respond,() => respond({error:"操作失败，请重试。"}));
  return true;
});
