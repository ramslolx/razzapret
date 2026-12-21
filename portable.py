"""RazZapret desktop client for the local tpws SOCKS5 backend."""
import json
from pathlib import Path
import socket
import subprocess
import sys
import time
import tkinter as tk
from urllib.parse import urlsplit
import webbrowser

ENGINE = Path(getattr(sys, "_MEIPASS", Path(__file__).parent)) / "tpws"
CONFIG = Path.home() / ".config" / "razzapret" / "settings.json"
PRESETS = {
    "Discord": "discord.com discordapp.net discordapp.com discord.gg discord.media",
    "YouTube": "youtube.com youtu.be googlevideo.com ytimg.com",
    "Steam": "steampowered.com steamcommunity.com steamstatic.com",
}
BG, PANEL, TEXT, MUTED = "#0b0b0e", "#1c1c22", "#fafafa", "#bcbcc7"
GREEN, RED = "#44e6a3", "#ff5265"


def domains(text):
    result = set()
    for part in text.replace(",", " ").split():
        parsed = urlsplit(part if "://" in part else "//" + part)
        name = (parsed.hostname or "").rstrip(".").encode("idna").decode("ascii")
        if "." not in name or any(not item.replace("-", "").isalnum() for item in name.split(".")):
            raise ValueError("Проверь адрес сайта: " + part)
        result.add(name)
    if not result:
        raise ValueError("Выбери приложение или добавь сайт.")
    return sorted(result)


def launch(port, hosts):
    if not 1024 <= port <= 65535:
        raise ValueError("Выбери порт от 1024 до 65535.")
    args = [str(ENGINE), "--bind-addr=127.0.0.1", "--port=" + str(port),
            "--socks", "--hostlist-domains=" + ",".join(hosts), "--split-pos=1,midsld"]
    return subprocess.Popen(args, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL)


def stop_process(process):
    if process and process.poll() is None:
        process.terminate()
        try:
            process.wait(3)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()


def self_test():
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = sock.getsockname()[1]
    hosts = domains("https://example.com/test " + PRESETS["Discord"])
    assert "example.com" in hosts
    process = launch(port, hosts)
    try:
        for _ in range(50):
            time.sleep(.1)
            if process.poll() is not None:
                raise RuntimeError("tpws exited during startup")
            try:
                with socket.create_connection(("127.0.0.1", port), timeout=1) as client:
                    client.sendall(b"\x05\x01\x00")
                    if client.recv(2) != b"\x05\x00":
                        raise RuntimeError("SOCKS5 handshake failed")
                    return
            except ConnectionRefusedError:
                continue
        raise RuntimeError("tpws never became ready")
    finally:
        stop_process(process)


class Launcher:
    def __init__(self, window):
        self.window = window
        self.process = None
        window.title("RazZapret 0.1.4")
        window.configure(bg=BG)
        window.minsize(510, 520)
        window.protocol("WM_DELETE_WINDOW", self.close)
        try:
            settings = json.loads(CONFIG.read_text(encoding="utf-8"))
        except (OSError, ValueError):
            settings = {}
        self.status = tk.StringVar(value="Остановлен")
        self.port = tk.StringVar(value=str(settings.get("port", 1080)))
        self.options = {}
        main = tk.Frame(window, bg=BG, padx=26, pady=20)
        main.pack(fill="both", expand=True)

        def label(value, size=12, color=TEXT):
            widget = tk.Label(main, text=value, bg=BG, fg=color, justify="left",
                              font=("Helvetica", size), anchor="w")
            widget.pack(fill="x", pady=5)
            return widget

        label("RazZapret    0.1.4", 23)
        label("", 13, GREEN).configure(textvariable=self.status)
        label("В настройках приложения выбери SOCKS5, адрес 127.0.0.1\nи порт ниже. Включи DNS через прокси.", 11, MUTED)
        line = tk.Frame(main, bg=BG)
        line.pack(fill="x", pady=6)
        tk.Label(line, text="Порт  ", bg=BG, fg=TEXT).pack(side="left")
        tk.Entry(line, textvariable=self.port, width=8, bg=PANEL, fg=TEXT,
                 insertbackground=TEXT, highlightthickness=0).pack(side="left")
        label("Готовые наборы доменов", 14)
        row = tk.Frame(main, bg=BG)
        row.pack(fill="x")
        for name in PRESETS:
            flag = tk.BooleanVar(value=name in settings.get("apps", ["Discord", "YouTube"]))
            self.options[name] = flag
            tk.Checkbutton(row, text=name, variable=flag, bg=BG, fg=TEXT, selectcolor=PANEL,
                           activebackground=PANEL, activeforeground=TEXT).pack(side="left", padx=4)
        label("Свои сайты · по одному в строке", 12)
        self.sites = tk.Text(main, height=5, bg=PANEL, fg=TEXT, insertbackground=TEXT,
                             width=45, padx=10, pady=10, highlightthickness=0, relief="flat")
        self.sites.pack(fill="both", expand=True)
        self.sites.insert("1.0", settings.get("sites", ""))
        actions = tk.Frame(main, bg=BG)
        actions.pack(fill="x", pady=14)
        for text, color, callback in [("Применить и запустить", GREEN, self.start),
                                      ("Остановить", RED, self.stop)]:
            control = tk.Label(actions, text=text, padx=10, pady=11, bg=color, fg=BG,
                               cursor="hand2", font=("Helvetica", 12, "bold"), takefocus=1)
            control.pack(side="left", fill="x", expand=True, padx=3)
            for event in ("<Button-1>", "<Return>", "<space>"):
                control.bind(event, lambda _, action=callback: action())
        link = label("Скачать обновления на GitHub ↗", 11, MUTED)
        link.configure(cursor="hand2")
        link.bind("<Button-1>", lambda _: webbrowser.open("https://github.com/ramslolx/razzapret/releases/latest"))
        window.after(400, self.monitor)

    def start(self):
        try:
            sites = self.sites.get("1.0", "end").strip()
            apps = [name for name, flag in self.options.items() if flag.get()]
            hosts = domains(sites + " " + " ".join(PRESETS[name] for name in apps))
            port = int(self.port.get())
            if not 1024 <= port <= 65535:
                raise ValueError("Выбери порт от 1024 до 65535.")
            CONFIG.parent.mkdir(parents=True, exist_ok=True)
            tmp = CONFIG.with_suffix(".tmp")
            tmp.write_text(json.dumps(dict(sites=sites, apps=apps, port=port)), encoding="utf-8")
            tmp.replace(CONFIG)
            self.stop()
            self.process = launch(port, hosts)
            self.status.set(f"SOCKS5   127.0.0.1:{port}   ·   TCP")
        except (OSError, ValueError) as error:
            self.status.set(str(error)[:58])

    def monitor(self):
        if self.process and self.process.poll() is not None:
            self.process = None
            self.status.set("Запуск не удался. Проверь порт и настройки.")
        self.window.after(500, self.monitor)

    def stop(self):
        stop_process(self.process)
        self.process = None
        self.status.set("Остановлен")

    def close(self):
        self.stop()
        self.window.destroy()


if __name__ == "__main__":
    if "--self-test" in sys.argv:
        self_test()
    else:
        root = tk.Tk()
        launcher = Launcher(root)
        if "--test-ui" in sys.argv:
            root.after(500, launcher.close)
        root.mainloop()
