document.querySelector("#close").addEventListener("click", async () => {
    try {
        const tab = await chrome.tabs.getCurrent();
        await chrome.tabs.remove(tab.id);
    } catch {
        document.querySelector("#status").textContent = "Закройте вкладку кнопкой браузера.";
    }
});
