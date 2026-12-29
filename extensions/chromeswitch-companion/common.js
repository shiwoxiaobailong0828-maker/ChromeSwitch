const HOST = "app.chromeswitch.companion";

function webUrl(value) {
  try {
    const u = new URL(value);
    return (u.protocol === "http:" || u.protocol === "https:") && !/[\x00-\x1f\x7f]/.test(value) ? u.href : null;
  } catch { return null; }
}

function splitBounds(displays, layout, side) {
  const primary = displays.find(d => d.isPrimary) || displays[0];
  if (!primary) return null;
  const secondary = displays.find(d => d !== primary && !d.mirroringSourceId);
  if (layout === "Displays" && secondary)
    return { ...(side === 0 ? primary : secondary).workArea };
  const {left, top, width, height} = primary.workArea;
  const boundary = Math.floor(width * (layout === "Wide" ? 0.6 : 0.5));
  return { left: left + (side === 0 ? 0 : boundary), top,
           width: side === 0 ? boundary : width - boundary, height };
}

function receiptMessage(reply, batch) {
  if (reply.error) return batch && reply.summary ? reply.error + "\n" + reply.summary : reply.error;
  if (reply.ok !== true) return reply.summary || "操作未确认，请检查目标账号。";
  return batch ? reply.summary : null;
}

function selectedLinks(tabs) {
  const urls = tabs.filter(t => !t.incognito && webUrl(t.pendingUrl || t.url))
    .sort((a, b) => a.index - b.index).map(t => t.pendingUrl || t.url);
  return { urls, skipped: tabs.length - urls.length };
}

// Different delivery tabs share this lock only within the same Chrome profile.
// Hold it through the final activation so a later job sees newly created tabs.
async function receiveJob(job, api, ask, signal) {
  return navigator.locks.request("chromeswitch-receive", {signal},
    () => deliver(job, api, ask, signal));
}

async function deliver(job, api, ask, signal) {
  const unavailable = error => ({error, failed:job.urls.length, unavailable:true});
  if (!await api.permissions.contains({permissions:["tabs"]}))
    return unavailable("请在目标账号的扩展中重新启用标签页权限。");
  signal?.throwIfAborted();
  const result = { opened: 0, reused: 0, failed: 0 };
  if (job.bind) {
    await api.storage.local.set({profile: job.profile});
    return {...result, bound:true};
  }
  const {profile} = await api.storage.local.get("profile");
  if (!profile || profile !== job.profile)
    return unavailable("目标账号尚未配对，请重新连接 A 和 B。");
  if (!job.urls.length || !job.urls.every(webUrl)) return {error:"链接格式无效。", failed:job.urls.length};
  if (job.layout) {
    let bounds;
    try {
      bounds = splitBounds(await api.system.display.getInfo(), job.layout, job.slot);
    } catch { /* display permission is optional */ }
    if (!bounds) return unavailable("请在两个账号的扩展中启用分屏权限。");
    signal?.throwIfAborted();
    let win;
    try {
      win = await api.windows.create({url:job.urls[0], type:"normal", state:"normal", ...bounds});
    } catch { return unavailable("无法创建分屏窗口，请检查显示器设置。"); }
    result.opened++;
    try {
      // Only this newly-created window is eligible for repositioning.
      await api.windows.update(win.id, bounds);
    } catch { result.error = "网页已打开，但无法调整新窗口大小。"; }
    return result;
  }

  const receiver = await api.windows.getCurrent();
  if (receiver.incognito || receiver.type !== "normal")
    return unavailable("请在普通浏览器窗口中接收网页。");
  const existing = new Map();
  if (job.policy !== "New") {
    let tabs;
    try { tabs = await api.tabs.query({windowType:"normal"}); }
    catch { return unavailable("查重失败，请检查目标账号的标签页权限。"); }
    for (const tab of tabs) {
      const key = webUrl(tab.pendingUrl || tab.url);
      if (!tab.incognito && key && !existing.has(key)) existing.set(key, tab);
    }
  }
  const keys = job.urls.map(webUrl);
  const known = new Set(existing.keys());
  let matches = 0;
  for (const key of keys) {
    if (known.has(key)) matches++;
    known.add(key);
  }
  signal?.throwIfAborted();
  const reuse = job.policy === "Focus" ||
    (job.policy === "Ask" && matches > 0 && await ask(matches));
  let last;
  for (const [index, url] of job.urls.entries()) {
    signal?.throwIfAborted();
    const key = keys[index];
    try {
      let hit = reuse && existing.get(key);
      if (hit) {
        // The user might have navigated away while the confirmation was visible.
        const current = await api.tabs.get(hit.id).catch(() => null);
        hit = current && !current.incognito && webUrl(current.pendingUrl || current.url) === key ? current : null;
      }
      if (hit) {
        result.reused++;
        last = hit;
      } else {
        signal?.throwIfAborted();
        last = await api.tabs.create({url, windowId:receiver.id, active:false});
        existing.set(key, last);
        result.opened++;
      }
    } catch { signal?.throwIfAborted(); result.failed++; }
  }
  signal?.throwIfAborted();
  if (last) {
    try {
      await api.tabs.update(last.id, {active:true});
      await api.windows.update(last.windowId, {focused:true});
    } catch { result.error = "已处理标签页，但无法激活目标窗口。"; }
  }
  return result;
}

if (typeof module !== "undefined") module.exports = {receiptMessage, webUrl, splitBounds, selectedLinks, receiveJob};
