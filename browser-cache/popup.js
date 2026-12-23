const button = document.querySelector("button");
const statusLine = document.querySelector("p");
button.onclick = async () => {
    const names = document.querySelector("textarea").value.trim().split(/\s+/);
    button.disabled = true;
    try {
        const origins = new Set();
        for (const host of names) {
            if (!/^[a-z0-9-]+(?:\.[a-z0-9-]+)+$/i.test(host)) throw Error("Проверь список доменов.");
            for (const scheme of ["https", "http"]) {
                const url = new URL(scheme + "://" + host);
                if (url.hostname !== host.toLowerCase()) throw Error("Проверь домен " + host);
                origins.add(url.origin);
            }
        }
        if (!origins.size) return;
        await chrome.browsingData.remove({origins: [...origins], since: 0}, {cache: true});
        statusLine.textContent = "Очистка завершена. Доменов — " + origins.size / 2;
    } catch (error) {
        statusLine.textContent = error.message;
    } finally {
        button.disabled = false;
    }
};
