const el = id => document.getElementById(id);
const note = message => { el("status").textContent = message || ""; };
let tab, state;
const actions = [...document.querySelectorAll("[data-action]")];
async function run(action, batch) {
  const buttons = [...document.querySelectorAll("button:not(:disabled)")];
  buttons.forEach(b => b.disabled = true);
  try {
    note("正在处理…");
    const reply = await chrome.runtime.sendMessage({action,tab:{url:tab.url,id:tab.id,incognito:tab.incognito},batch});
    const message = receiptMessage(reply, batch);
    if (message) note(message);
    else window.close();
  } catch { note("操作未确认，请检查目标账号。"); }
  finally { buttons.forEach(b => b.disabled = false); }
}
actions.forEach(button => {
  button.disabled = true;
  button.onclick = () => run(button.dataset.action);
});
el("batch").onclick = async () => {
  if (!await chrome.permissions.contains({permissions:["tabs"]}))
    return note("标签页权限已变更，请重新打开扩展授权。");
  const scope = el("scope").value;
  const tabs = scope === "current" ? [tab] : await chrome.tabs.query(
    scope === "selected" ? {highlighted:true,currentWindow:true} : {currentWindow:true});
  const {urls,skipped} = selectedLinks(tabs);
  if (!urls.length || urls.length > 100) return note("每批请选择 1–100 个有效网页。");
  const destination = state.slot === 0 ? "B" : "A";
  if (confirm("向账号 " + destination + " 传送 " + urls.length + " 个网页？将跳过 " + skipped + " 个页面，保留原标签页。"))
    await run("batch",{urls,skipped,destination:state.destination});
};
el("keys").onclick = () => chrome.tabs.create({url:"chrome://extensions/shortcuts"});
for (const [id, permission] of [["permissions","tabs"],["display","system.display"]]) {
  el(id).onclick = async () => {
    try {
      if (await chrome.permissions.request({permissions:[permission]})) location.reload();
      else note("未授权，可稍后重新启用。");
    } catch { note("无法授权，请检查扩展设置。"); }
  };
}
(async () => {
  [tab] = await chrome.tabs.query({active:true,currentWindow:true});
  const url = webUrl(tab?.url);
  el("host").textContent = url ? new URL(url).hostname : "当前页不支持换号";
  const {profile} = await chrome.storage.local.get("profile");
  const {result} = await chrome.storage.session.get("result");
  note(result);
  await chrome.storage.session.remove("result");
  await chrome.action.setBadgeText({text:""});
  await chrome.action.setTitle({title:"用 ChromeSwitch 换号打开"});
  el("bindings").textContent = (await chrome.commands.getAll()).filter(c => !c.name.startsWith("_"))
    .map(c => c.description + "   " + (c.shortcut || "未分配")).join("\n");
  const tabs = await chrome.permissions.contains({permissions:["tabs"]});
  el("permissions").hidden = tabs;
  el("display").hidden = await chrome.permissions.contains({permissions:["system.display"]});
  state = profile ? await chrome.runtime.sendNativeMessage(HOST,{action:"status",profile}).catch(() => ({})) : {};
  el("settings").open = !state.paired || !tabs;
  el("profile").textContent = state.paired ? (state.slot === 0 ? "A → B" : "B → A") : "未连接";
  el("transfer").hidden = !(state.paired && state.destination && state.allowBatch && tabs && !tab?.incognito);
  const available = {picker:true,switch:!state.paired || state.allowSwitch,both:state.allowBoth,split:state.allowBoth && state.allowSplit};
  for (const button of actions)
    button.disabled = !url || tab.incognito || !available[button.dataset.action];
})();
