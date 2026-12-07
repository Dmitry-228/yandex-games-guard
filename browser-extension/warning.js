document.querySelector("#close").addEventListener("click", async () => {
    try {
        const tab = await extension.tabs.getCurrent();
        await extension.tabs.remove(tab.id);
    } catch {
        document.querySelector("#status").textContent = "Закройте вкладку кнопкой браузера.";
    }
});
