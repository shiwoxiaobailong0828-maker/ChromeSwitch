(async () => {
  const hostEl = document.getElementById("host");
  const btn = document.getElementById("open-btn");
  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  const rawUrl = tab?.url || "";
  let parsed = null;
  try {
    const u = new URL(rawUrl);
    if (u.protocol === "http:" || u.protocol === "https:") parsed = u;
  } catch {
    parsed = null;
  }

  if (!parsed) {
    hostEl.textContent = "当前页面不是 http/https 链接";
    return;
  }

  hostEl.textContent = parsed.hostname;
  btn.disabled = false;
  btn.addEventListener("click", async () => {
    const uri = `chromeswitch://pick?url=${encodeURIComponent(rawUrl)}`;
    await chrome.tabs.update(tab.id, { url: uri });
    window.close();
  });
})();
