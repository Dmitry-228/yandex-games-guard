const mode = document.querySelector("#mode");
const pause = document.querySelector("#pause");
const status = document.querySelector("#status");

let settings;

async function refresh() {
    settings = await extension.storage.local.get(defaultSettings);
    mode.value = settings.mode;
    renderPause();
    mode.disabled = false;
    pause.disabled = false;
}

function renderPause() {
    const minutes = Math.ceil((settings.pausedUntil - Date.now()) / 60000);
    pause.textContent = minutes > 0 ? "Возобновить" : "Пауза на 15 минут";
    status.textContent = minutes > 0 ? `Осталось до возобновления: ${minutes} мин.` : "Защита включена";
}

async function save(values) {
    mode.disabled = true;
    pause.disabled = true;
    try {
        await extension.storage.local.set(values);
        await refresh();
    } catch {
        status.textContent = "Не удалось сохранить настройки. Откройте меню снова.";
    }
}

mode.addEventListener("change", () => save({ mode: mode.value }));
pause.addEventListener("click", () => {
    const pausedUntil = settings.pausedUntil > Date.now() ? 0 : Date.now() + 15 * 60000;
    save({ pausedUntil });
});
refresh().catch(() => { status.textContent = "Не удалось открыть настройки."; });
setInterval(() => {
    if (settings && !pause.disabled) renderPause();
}, 1000);
