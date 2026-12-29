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

function selectedLinks(tabs) {
  const urls = tabs.filter(t => !t.incognito && webUrl(t.pendingUrl || t.url))
    .sort((a, b) => a.index - b.index).map(t => t.pendingUrl || t.url);
  return { urls, skipped: tabs.length - urls.length };
}

async function receiveJob(job, api, ask) {
  const result = { opened: 0, reused: 0, failed: 0 };
  if (job.bind) {
    await api.storage.local.set({profile: job.profile});
    return result;
  }
  const {profile} = await api.storage.local.get("profile");
  if (!profile || profile !== job.profile)
    return {error:"目标账号尚未配对，请重新连接 A 和 B。", failed: job.urls.length};
  if (!job.urls.length || !job.urls.every(webUrl)) return {error:"链接格式无效。", failed:1};
  if (job.layout) {
    let bounds;
    try {
      bounds = splitBounds(await api.system.display.getInfo(), job.layout, job.slot);
    } catch { /* display permission is optional */ }
    if (!bounds) return {error:"请在两个账号的扩展中启用分屏权限。", failed:1};
    const win = await api.windows.create({url:job.urls[0], type:"normal", state:"normal", ...bounds});
    result.opened++;
    try {
      // Only this newly-created window is eligible for repositioning.
      await api.windows.update(win.id, bounds);
    } catch { result.error = "网页已打开，但无法调整新窗口大小。"; }
    return result;
  }

  const existing = new Map();
  if (job.policy !== "New") {
    for (const tab of await api.tabs.query({windowType:"normal"})) {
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
  const reuse = job.policy === "Focus" ||
    (job.policy === "Ask" && matches > 0 && await ask(matches));
  let last;
  for (const [index, url] of job.urls.entries()) {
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
        last = await api.tabs.create({url, active:false});
        existing.set(key, last);
        result.opened++;
      }
    } catch { result.failed++; }
  }
  if (last) {
    try {
      await api.tabs.update(last.id, {active:true});
      await api.windows.update(last.windowId, {focused:true});
    } catch { result.error = "已处理标签页，但无法激活目标窗口。"; }
  }
  return result;
}

if (typeof module !== "undefined") module.exports = {webUrl, splitBounds, selectedLinks, receiveJob};
