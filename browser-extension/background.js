importScripts("settings.js");

const scanAlarm = "check-open-game-tabs";
const warningUrl = chrome.runtime.getURL("warning.html");
const gameUrl = /^https?:\/\/(?:yandex\.(?:ru|com|by|kz|com\.tr|net)\/games|yandex\.ru\/play|ya\.ru\/(?:games|app)|games\.yandex\.(?:ru|com|net)|(?:app-[a-z0-9-]+|[0-9]{4,})\.ya\.ru|(?:[a-z0-9-]+\.)*games\.s3\.yandex\.net)(?:[/?#]|$)/i;
const checking = new Set();

async function checkTab(tabId, url) {
    if (!gameUrl.test(url) || checking.has(tabId)) return;

    checking.add(tabId);
    try {
        const [tab, settings] = await Promise.all([
            chrome.tabs.get(tabId),
            chrome.storage.local.get(defaultSettings)
        ]);
        if (settings.pausedUntil > Date.now() ||
            tab.url !== url || (tab.pendingUrl && tab.pendingUrl !== url)) return;

        if (settings.mode === "warning") {
            await chrome.tabs.update(tabId, { url: warningUrl });
        } else {
            await chrome.tabs.remove(tabId);
        }
    } catch (error) {
        // A tab can vanish between onUpdated and the action.
        if (!/No tab with id|Invalid tab ID/i.test(error.message)) console.warn(error);
    } finally {
        checking.delete(tabId);
    }
}

async function scanTabs() {
    const tabs = await chrome.tabs.query({});
    await Promise.all(tabs.filter(tab => tab.url).map(tab => checkTab(tab.id, tab.url)));
}

async function startScan() {
    await chrome.alarms.create(scanAlarm, { periodInMinutes: 1 });
    await scanTabs();
}

function run(task) {
    task.catch(error => console.warn(error));
}

chrome.runtime.onInstalled.addListener(() => run(startScan()));
chrome.runtime.onStartup.addListener(() => run(startScan()));
chrome.alarms.onAlarm.addListener(alarm => {
    if (alarm.name === scanAlarm) run(scanTabs());
});
chrome.storage.onChanged.addListener((changes, area) => {
    if (area === "local" && (changes.mode || changes.pausedUntil)) run(scanTabs());
});
chrome.tabs.onUpdated.addListener((tabId, change, tab) => {
    if (change.url || change.status === "complete") run(checkTab(tabId, change.url || tab.url));
});
