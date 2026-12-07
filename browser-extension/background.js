const scanAlarm = "check-open-game-tabs";
const bridgeUrl = "http://127.0.0.1:47653/close-tab";

async function checkTab(tabId, originalUrl) {
    try {
        const url = new URL(originalUrl);
        if (url.protocol !== "http:" && url.protocol !== "https:") return;
        if (!/^\/(?:games|app|play)(?:\/|$)/i.test(url.pathname) &&
            !/^(?:games\.yandex\.|(?:[a-z0-9-]+\.)*games\.s3\.yandex\.net$|(?:app-[a-z0-9-]+|[0-9]{4,})\.ya\.ru$)/i.test(url.hostname)) return;

        const address = new URL(bridgeUrl);
        address.searchParams.set("url", url.origin + url.pathname);
        const response = await fetch(address, {
            headers: { "X-YGG-Extension": "1" },
            cache: "no-store",
            redirect: "error",
            signal: AbortSignal.timeout(1500)
        });
        if (response.status !== 204 || response.headers.get("X-YGG-Bridge") !== "1") return;

        const current = await chrome.tabs.get(tabId);
        if (current.url === originalUrl && (!current.pendingUrl || current.pendingUrl === originalUrl)) {
            await chrome.tabs.remove(tabId);
        }
    } catch {
        // The tab may be gone, or the desktop guard may be offline.
    }
}

async function scanTabs() {
    const tabs = await chrome.tabs.query({});
    await Promise.all(tabs.filter(tab => tab.url).map(tab => checkTab(tab.id, tab.url)));
}

function startScan() {
    chrome.alarms.create(scanAlarm, { periodInMinutes: 1 });
    scanTabs();
}

chrome.runtime.onInstalled.addListener(startScan);
chrome.runtime.onStartup.addListener(startScan);
chrome.alarms.onAlarm.addListener(alarm => {
    if (alarm.name === scanAlarm) scanTabs();
});
chrome.tabs.onUpdated.addListener((tabId, change) => {
    if (change.url) checkTab(tabId, change.url);
});
