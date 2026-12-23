const MENU_PAGE_ID = "chromeswitch-open-page";
const MENU_LINK_ID = "chromeswitch-open-link";

function isHttpUrl(rawUrl) {
  if (!rawUrl || typeof rawUrl !== "string") return false;
  try {
    const parsed = new URL(rawUrl);
    return parsed.protocol === "http:" || parsed.protocol === "https:";
  } catch {
    return false;
  }
}

function buildProtocolUrl(targetUrl) {
  return `chromeswitch://pick?url=${encodeURIComponent(targetUrl)}`;
}

async function openInChromeSwitch(targetUrl, tabId) {
  if (!isHttpUrl(targetUrl)) return;
  const uri = buildProtocolUrl(targetUrl);
  if (typeof tabId === "number") {
    try {
      await chrome.tabs.update(tabId, { url: uri });
      return;
    } catch {
      // Fallback below when active tab cannot be updated directly.
    }
  }
  await chrome.tabs.create({ url: uri, active: true });
}

chrome.runtime.onInstalled.addListener(() => {
  chrome.contextMenus.removeAll(() => {
    chrome.contextMenus.create({
      id: MENU_PAGE_ID,
      title: "用 ChromeSwitch 换号打开此页",
      contexts: ["page"]
    });
    chrome.contextMenus.create({
      id: MENU_LINK_ID,
      title: "用 ChromeSwitch 换号打开此链接",
      contexts: ["link"]
    });
  });
});

chrome.contextMenus.onClicked.addListener((info, tab) => {
  if (info.menuItemId === MENU_LINK_ID && info.linkUrl) {
    openInChromeSwitch(info.linkUrl);
  } else if (info.menuItemId === MENU_PAGE_ID && (info.pageUrl || tab?.url)) {
    openInChromeSwitch(info.pageUrl || tab.url, tab?.id);
  }
});
