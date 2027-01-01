"""RazZapret desktop client. Native services are installed and configured separately."""
from datetime import datetime, timezone, timedelta
import math
import ssl
import urllib.error
import os
import shutil
import plistlib
import queue
import re
import threading
import urllib.request
from tkinter import ttk, messagebox, simpledialog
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
    "GitHub": "github.com githubassets.com githubusercontent.com",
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



MAC = sys.platform == "darwin"
NATIVE = "utun + PF route-to" if MAC else "NFQUEUE · nfqws"
PROXY = "tpws · SOCKS5 (TCP)"
AGENT = Path.home() / "Library/LaunchAgents/store.razzapret.launcher.plist"
MAC_ROOT = Path("/Library/Application Support/ZapretMac")
PLIST = Path("/Library/LaunchDaemons/io.github.flowseal.zapretmac.plist")
HELP = ("https://github.com/Flowseal/zapret-mac-discord-youtube/releases/latest" if MAC
        else "https://github.com/bol-van/zapret2")


def output(*args):
    return subprocess.run(args, timeout=5, capture_output=True, text=True).stdout.strip()


def unit():
    if MAC:
        if PLIST.is_file() and (MAC_ROOT / "bin/utunws").is_file():
            return "io.github.flowseal.zapretmac"
    elif Path("/usr/bin/systemctl").exists():
        for name in ("zapret2.service", "zapret.service"):
            if output("/usr/bin/systemctl", "show", "-p", "LoadState", "--value", name) == "loaded":
                return name
    return None


def active(service):
    if not service:
        return False
    if MAC:
        return "state = running" in output("/bin/launchctl", "print", "system/" + service)
    return output("/usr/bin/systemctl", "is-active", service) == "active"


def change_service(service, enable):
    if not service or service != unit():
        raise ValueError("Системная служба отсутствует или изменилась.")
    if MAC:
        script = MAC_ROOT / ("restart.sh" if enable else "stop.sh")
        for item in (MAC_ROOT, script, PLIST):
            if item.is_symlink() or item.stat().st_uid or item.stat().st_mode & 0o022:
                raise ValueError("Проверь установку ZapretMac и права файлов.")
        cmd = ["/usr/bin/osascript", "-e",
               'do shell script "/bin/sh ' + "'" + str(script) + "'" + '" with administrator privileges']
    else:
        cmd = ["/usr/bin/systemctl", "start" if enable else "stop", service]
    subprocess.run(cmd, check=True, timeout=90, capture_output=True)
    for _ in range(24):
        if active(service) == enable and (not MAC or not enable or "utun50" in dict(socket.if_nameindex()).values()):
            return
        time.sleep(.5)
    raise RuntimeError("Служба не подтвердила смену состояния. Открой диагностику.")


def vpn():
    if MAC:
        return "(Connected)" in output("/usr/sbin/scutil", "--nc", "list") or bool(
            re.search(r"interface:\s+utun(?!50\b)\d+", output("/sbin/route", "-n", "get", "default")))
    ip = shutil.which("ip")
    if ip:
        hits = 0
        for address in ("1.1.1.1","52.0.0.1","142.250.0.1","208.67.222.222"):
            route = output(ip,"-4","route","get",address)
            if re.search(r"\bdev\s+(tun|wg|tap|tailscale|vpn|ppp|proton|amnezia|mullvad|sing-?box)",route,re.I):
                hits += 1
        return hits >= 3
    for path in Path("/sys/class/net").iterdir():
        if re.match(r"^(tun|wg|tap|tailscale|vpn|ppp|proton|amnezia|mullvad)", path.name, re.I):
            if (path / "operstate").read_text().strip() in {"unknown", "up"}:
                return True
    return False


def youtube_result(port):
    command = ["curl", "-q", "--silent", "--max-time", "3", "--max-filesize", "262144", "--write-out", "\\n%{http_code}"]
    if port:
        time.sleep(.2)
        command.extend(["--noproxy", "", "--socks5-hostname", f"127.0.0.1:{port}"])
    try:
        data = subprocess.check_output(command + ["https://www.youtube.com/robots.txt"], timeout=3.5)
        body, _, code = data.rpartition(b"\n")
        if code != b"200":
            return "HTTP " + (code.decode() if code.isdigit() else "?")
        if b"YouTube" in body and b"User-agent:" in body:
            return "OK"
        return "HTTP 200: неожиданный robots.txt"
    except subprocess.CalledProcessError as exc:
        reasons = {5:"DNS прокси",6:"DNS",7:"TCP",28:"тайм-аут",35:"TLS",52:"пустой ответ",
                   56:"сбой чтения",60:"сертификат TLS",63:"превышен размер",97:"ошибка прокси"}
        return f"curl {exc.returncode} " + reasons.get(exc.returncode, "ошибка запроса")
    except subprocess.TimeoutExpired:
        return "тайм-аут"
    except OSError as exc:
        return "curl " + type(exc).__name__


def internet_result(host):
    try:
        request = urllib.request.Request("https://" + host + "/generate_204", headers={"Cache-Control": "no-cache"})
        with urllib.request.urlopen(request, timeout=1.5) as response:
            if response.geturl() != request.full_url:
                return "перенаправление"
            return "OK" if response.status == 204 else f"HTTP {response.status}"
    except urllib.error.HTTPError as err:
        err.close()
        return f"HTTP {err.code}"
    except (OSError, ValueError) as err:
        why = getattr(err, "reason", err)
        if isinstance(why, socket.gaierror):
            return "DNS"
        if isinstance(why, ssl.SSLError):
            return "TLS"
        if isinstance(why, TimeoutError):
            return "тайм-аут"
        return type(why).__name__ + " errno=" + str(getattr(why, "errno", None))


def connection_state(port):
    yt = youtube_result(port)
    google = other = "пропуск"
    if yt != "OK":
        google = internet_result("www.gstatic.com")
        if google != "OK":
            other = internet_result("connectivitycheck.platform.hicloud.com")
    return yt == "OK", "OK" in (yt, google, other), f"YouTube={yt} gstatic={google} HiCloud={other}"


def confirmed_offline(misses, ever_online):
    return misses >= (2 if ever_online else 3)


def speed_report():
    try:
        result = subprocess.check_output([
            "curl", "-q", "--silent", "--fail", "--max-time", "8", "--output", os.devnull,
            "--write-out", "%{http_code} %{size_download} %{time_starttransfer} %{time_total} %{content_type}",
            "https://proof.ovh.net/files/1Mb.dat"
        ], timeout=9, text=True)
        code, size, start, end, mime = result.split(maxsplit=4)
        if code == "200" and int(size) == 1048576 and mime.startswith("application/octet-stream"):
            speed = int(size) * 8 / max(.001, float(end) - float(start)) / 1e6
            return f"Скорость сети · загрузка ≈ {speed:.1f} Мбит/с · OVH, 1 МиБ"
    except (OSError, ValueError, subprocess.SubprocessError):
        pass
    return "Скорость сети · не удалось измерить"


def diagnose():
    lines = ["Служба: " + (unit() or "не установлена"), "VPN: " + ("обнаружен" if vpn() else "не обнаружен")]
    for host in ("discord.com", "api.github.com", "www.youtube.com"):
        try:
            socket.getaddrinfo(host, 443)
        except OSError:
            lines.append(host + " · ошибка DNS")
            continue
        try:
            start = time.monotonic()
            req = urllib.request.Request("https://" + host, headers={"User-Agent": "RazZapret/0.4.6"})
            with urllib.request.urlopen(req, timeout=4):
                lines.append(f"{host} · HTTPS ✓ {int(1000*(time.monotonic()-start))} мс")
        except OSError as err:
            lines.append(host + " · " + str(err)[:80])
    try:
        packet = bytes.fromhex("000100002112a442") + os.urandom(12)
        with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as sock:
            sock.settimeout(2.2)
            sock.connect(("stun.l.google.com",19302))
            sock.send(packet)
            reply=sock.recv(2048)
            valid=reply[:2]==b"\x01\x01" and reply[4:20]==packet[4:]
            lines.append("UDP · STUN ✓" if valid else "UDP · неожиданный ответ")
    except OSError:
        lines.append("UDP · нет ответа STUN")
    lines.append(speed_report())
    lines.append("Для проверки голоса подключись к каналу Discord.")
    return "\n".join(lines)


def login(enable):
    if not enable:
        AGENT.unlink(missing_ok=True)
        return
    args = [sys.executable]
    if not getattr(sys, "frozen", False):
        args.append(str(Path(__file__).resolve()))
    if "AppTranslocation" in sys.executable:
        raise ValueError("Перенеси RazZapret в Программы и открой оттуда.")
    AGENT.parent.mkdir(parents=True, exist_ok=True)
    AGENT.write_bytes(plistlib.dumps(dict(Label="store.razzapret.launcher", RunAtLoad=True,
                                          ProgramArguments=args + ["--login"])))


def stamp(now):
    return now.isoformat(timespec="milliseconds").replace("+00:00", "Z")


def session_path(folder, saved=None):
    if isinstance(saved, str) and re.fullmatch(r"RazZapret-[0-9.]+-\d{4}-\d\d-\d\dT\d\d-\d\d-\d\d\.\d{3}Z\.txt", saved):
        return folder / saved
    now = datetime.now(timezone.utc)
    while True:
        path = folder / ("RazZapret-0.4.6-" + stamp(now).replace(":", "-") + ".txt")
        if not path.exists() and not path.with_suffix(".txt.old").exists():
            return path
        now += timedelta(milliseconds=1)


class Journal:
    def __init__(self, path, enabled=False):
        self.path = path
        self.old = path.with_suffix(".txt.old")
        self.enabled = enabled
        self.error = ""

    def write(self, event, err=None):
        if not self.enabled:
            return
        try:
            self.path.parent.mkdir(mode=0o700, parents=True, exist_ok=True)
            if self.path.exists() and self.path.stat().st_size >= 4194304:
                self.path.replace(self.old)
            if err is not None:
                event += " / " + type(err).__name__ + " errno=" + str(getattr(err, "errno", None))
            with self.path.open("a", encoding="utf-8") as out:
                out.write(stamp(datetime.now(timezone.utc)) + " " + event + "\n")
        except OSError as exc:
            self.enabled = False
            self.error = "Запись прервана: " + type(exc).__name__ + ". Проверь место на диске."

    def delete(self):
        if not self.enabled:
            for path in (self.old, self.path):
                path.unlink(missing_ok=True)
            self.error = ""


class Launcher:
    def __init__(self, window):
        self.window, self.process = window, None
        self.busy = self.paused = self.owned = False
        self.events = queue.Queue()
        self.network_generation = 0
        self.network_timer = None
        self.offline = False
        self.closing = False
        self.testing = "--test-ui" in sys.argv
        self.service = None if self.testing else unit()
        self.running = active(self.service)
        window.title("RazZapret 0.4.6")
        window.geometry("630x735")
        window.minsize(465, 360)
        window.protocol("WM_DELETE_WINDOW", self.close)
        try:
            self.data = json.loads(CONFIG.read_text(encoding="utf-8")) if not self.testing else {}
        except (OSError, ValueError):
            self.data = {}
        enabled = self.data.get("logging") is True
        folder = CONFIG.parent / "logs"
        path = session_path(folder, self.data.get("log_name")) if enabled or self.data.get("log_name") else folder / "RazZapret.txt"
        self.journal = Journal(path, enabled)
        if enabled:
            self.data["log_name"] = path.name
            try:
                self.write_settings()
                self.journal.write(("RESUME" if path.exists() else "START") + f" RazZapret 0.4.6 {sys.platform} cores={os.cpu_count()}")
            except OSError:
                self.journal.enabled = False
                self.journal.error = "Не удалось восстановить запись"
        report_exception = window.report_callback_exception
        def report_error(kind, error, trace):
            self.journal.write("Ошибка интерфейса", error)
            report_exception(kind, error, trace)
        window.report_callback_exception = report_error
        self.logging = tk.BooleanVar(value=enabled)
        self.profiles = self.data.setdefault("profiles", {})
        self.status = tk.StringVar(value="Zapret работает" if self.running else "Zapret отключён")
        self.port = tk.StringVar(value=str(self.data.get("port", 1080)))
        self.options = {}
        self.mode = tk.StringVar(value=NATIVE if self.running else self.data.get("mode", NATIVE))
        self.pause = tk.BooleanVar(value=self.data.get("pause", False))
        view = tk.Canvas(window, bg=BG, highlightthickness=0, yscrollincrement=1)
        view.pack(fill="both", expand=True)
        main = tk.Frame(view, bg=BG, padx=20, pady=14)
        item = view.create_window(0, 0, window=main, anchor="nw")
        main.bind("<Configure>", lambda e: view.configure(scrollregion=view.bbox("all")))
        view.bind("<Configure>", lambda e: view.itemconfigure(item, width=e.width))
        def wheel(e):
            if e.widget == self.sites and self.sites.yview() != (0., 1.):
                return
            view.yview_scroll(-int(e.delta)*4 if e.delta else (-48 if e.num == 4 else 48), "units")
        for event in ("<MouseWheel>", "<Button-4>", "<Button-5>"):
            window.bind_all(event, wheel)

        def label(value, size=12, color=TEXT):
            widget = tk.Label(main, text=value, bg=BG, fg=color, justify="left",
                              font=("Helvetica", size), anchor="w", wraplength=410)
            widget.pack(fill="x", pady=4)
            return widget

        def row():
            frame = tk.Frame(main, bg=BG)
            frame.pack(fill="x", pady=5)
            return frame

        def button(frame, text, callback, color=PANEL):
            b = tk.Label(frame, text=text, padx=6, pady=10, bg=color, fg=TEXT if color == PANEL else BG,
                         cursor="hand2", font=("Helvetica", 11, "bold"), takefocus=1)
            b.pack(side="left", fill="x", expand=True, padx=3)
            for event in ("<Button-1>", "<Return>", "<space>"):
                b.bind(event, lambda _, action=callback: self.action(b.cget("text"), action) if not self.busy else None)
            return b

        label("RazZapret    0.4.6", 20)
        self.planet = tk.Canvas(main, bg=BG, height=92, highlightthickness=0)
        self.planet.pack(fill="x")
        self.phase, self.speed, self.blend = 0., 0., 0.
        self.animate()
        label("", 13).configure(textvariable=self.status)
        self.connection_hint = label("", 10, MUTED)
        line = row()
        self.power = button(line, "Запустить", self.toggle, GREEN)
        button(line, "Диагностика сети", lambda: self.work(diagnose, self.report))
        self.selector = ttk.Combobox(main, state="readonly", values=[NATIVE, PROXY], textvariable=self.mode)
        self.selector.pack(fill="x", pady=4)
        self.selector.bind("<<ComboboxSelected>>", lambda _: self.refresh())
        self.hint = label("", 11, MUTED)
        button(row(), "Установка системного движка ↗", lambda: webbrowser.open(HELP))
        prefs = row()
        def option(title, flag, action, help_text):
            box = tk.Checkbutton(prefs, text=title, variable=flag, command=action, bg=BG,
                                 fg=TEXT, selectcolor=PANEL, activebackground=PANEL, activeforeground=TEXT)
            box.pack(side="left")
            box.bind("<Enter>", lambda _: self.hint.configure(text=help_text))
            box.bind("<Leave>", lambda _: self.refresh())
        option("Пауза при VPN", self.pause, self.save_flags, "При обнаружении VPN приостановим запущенный здесь профиль. Оставь окно открытым.")
        if MAC:
            self.login = tk.BooleanVar(value=AGENT.exists())
            option("При входе в macOS", self.login, self.set_login, "Открывать лаунчер и запускать выбранный режим при входе в систему.")
        prefs = row()
        tk.Label(prefs, text="Сбор данных и ошибок", bg=BG, fg=TEXT).pack(side="left")
        self.log_button = ttk.Button(prefs, command=self.toggle_log)
        self.log_button.pack(side="right")
        self.log_panel = row()
        self.log_label = tk.Label(self.log_panel, bg=BG, fg=MUTED, wraplength=410, justify="left")
        self.log_label.pack(fill="x")
        self.log_path = tk.Label(self.log_panel, bg=BG, fg=GREEN, wraplength=410, cursor="hand2", justify="left")
        self.log_path.pack(fill="x")
        self.log_path.bind("<Button-1>", self.open_log)
        self.log_delete = ttk.Button(self.log_panel, text="Удалить журнал", command=self.delete_log)
        self.log_delete.pack()
        self.group = ttk.Combobox(main, state="readonly", values=list(self.profiles))
        self.group.pack(fill="x", pady=4)
        self.show_log()
        self.group.bind("<<ComboboxSelected>>", self.load_profile)
        line = row()
        button(line, "Сохранить профиль", self.save_profile)
        button(line, "Удалить профиль", self.delete_profile)
        self.proxy = tk.Frame(main, bg=BG)
        line = tk.Frame(self.proxy, bg=BG)
        line.pack(fill="x")
        tk.Label(line, text="Порт tpws", bg=BG, fg=TEXT).pack(side="left")
        tk.Entry(line, textvariable=self.port, width=6, bg=PANEL, fg=TEXT, insertbackground=TEXT).pack(side="left")
        for name in PRESETS:
            flag = tk.BooleanVar(value=name in self.data.get("apps", ["Discord", "YouTube"]))
            self.options[name] = flag
            tk.Checkbutton(line, text=name, variable=flag, bg=BG, fg=TEXT, selectcolor=PANEL,
                           activebackground=PANEL, activeforeground=TEXT).pack(side="left")
        button(line, "Telegram · SOCKS5 ↗", self.telegram)
        tk.Label(self.proxy, text="Свои сайты для tpws · по одному в строке", bg=BG, fg=MUTED).pack(anchor="w")
        self.sites = tk.Text(self.proxy, height=4, bg=PANEL, fg=TEXT, insertbackground=TEXT,
                             width=35, padx=10, pady=8, highlightthickness=0)
        self.sites.pack(fill="x")
        self.sites.insert("1.0", self.data.get("sites", ""))
        link=label("Скачать обновления на GitHub ↗",11,MUTED)
        link.configure(cursor="hand2")
        link.bind("<Button-1>",lambda _:webbrowser.open("https://github.com/ramslolx/razzapret/releases"))
        self.refresh()
        window.after(300, self.monitor)
        if self.running and not self.testing:
            self.check_youtube()
        if "--login" in sys.argv and not self.running and not self.testing:
            self.pending_login = window.after(700, self.login_start)

    pending_login = None

    def login_start(self):
        self.pending_login = None
        if not (self.running or self.paused or self.closing or self.busy):
            self.switch(True)

    def action(self, title, callback):
        self.journal.write("Действие: " + title)
        try:
            callback()
        except OSError as exc:
            self.journal.write("Ошибка действия", exc)
            self.status.set("Проверь доступ к файлам и место на диске.")

    def animate(self):
        canvas = self.planet
        target = 1 if self.running and not self.offline else 0
        self.speed += (.14 * (target - self.speed))
        self.blend += (.14 * (target - self.blend))
        self.phase += self.speed*.06
        pulse = 22*math.sin(time.monotonic()*1.55)
        color = "#%02x%02x%02x" % tuple(int(a*(1-self.blend)+b*self.blend)
                                       for a,b in zip((229+pulse,62,81),(64,227,156)))
        canvas.delete("all")
        x, y = canvas.winfo_width()/2, 46+3*math.sin(self.phase)
        canvas.create_oval(x-32,y-32,x+32,y+32,fill=color,outline="")
        for r, sign in ((66,1),(75,-1)):
            for offset in (0, math.pi):
                pts = []
                for i in range(38):
                    a = self.phase*sign+offset+i*.075
                    dx = math.cos(a)*r
                    if math.sin(a)<0 and abs(dx)<30:
                        if len(pts)>3:
                            canvas.create_line(*pts, fill=color, width=2)
                        pts = []
                        continue
                    pts.extend((x+dx,y+math.sin(a)*r*.23-dx*.32))
                if len(pts)>3:
                    canvas.create_line(*pts, fill=color, width=2)
        self.window.after(35, self.animate)

    def refresh(self):
        if not self.running:
            self.cancel_network_check()
            self.connection_hint.configure(text="")
        self.selector.configure(state="disabled" if self.running or self.paused or self.busy else "readonly")
        self.group.configure(state=self.selector.cget("state"))
        self.power.configure(text="Подождите…" if self.busy else "Отменить возврат" if self.paused
                             else "Отключить" if self.running else "Запустить", bg=RED if self.running else GREEN)
        if self.mode.get()==NATIVE:
            self.proxy.pack_forget()
            self.hint.configure(text="TCP и UDP без SOCKS5. Используются правила системной службы. Для Discord Voice нужен профиль UDP/STUN." if self.service
                                else "Требуется установка и настройка "+("ZapretMac" if MAC else "zapret2 с nfqws2 и systemd")+".")
        else:
            self.proxy.pack(fill="x", pady=6)
            self.hint.configure(text="Ручной режим только TCP. Укажи в приложении SOCKS5 127.0.0.1 и порт ниже. Для голоса выбери системный режим.")

    def snapshot(self):
        return dict(mode=self.mode.get(), port=self.port.get(), sites=self.sites.get("1.0","end").strip(),
                    apps=[k for k,v in self.options.items() if v.get()])

    def show_log(self):
        log = self.journal
        self.log_button.configure(text="Остановить запись" if self.logging.get() else "Начать запись")
        if self.testing or not (self.logging.get() or log.error or log.path.exists() or log.old.exists()):
            self.log_panel.pack_forget()
            return
        self.log_panel.pack(before=self.group, fill="x", pady=4)
        self.log_label.configure(text=log.error or ("● Идёт запись" if log.enabled else "Запись остановлена"))
        self.log_path.configure(text=str(log.path))
        self.log_delete.configure(state="disabled" if self.logging.get() else "normal")

    def open_log(self, _):
        try:
            subprocess.Popen(["open" if MAC else "xdg-open", str(self.journal.path.parent)])
        except OSError:
            self.window.clipboard_clear()
            self.window.clipboard_append(str(self.journal.path))
            self.status.set("Путь к журналу скопирован")

    def delete_log(self):
        if not self.logging.get() and messagebox.askyesno("RazZapret", "Удалить журнал и его предыдущую часть?"):
            try:
                self.journal.delete()
            except OSError:
                messagebox.showerror("RazZapret", "Не удалось удалить журнал")
            self.show_log()

    def toggle_log(self):
        enabled = not self.logging.get()
        old_name = self.data.get("log_name")
        if enabled:
            path = session_path(CONFIG.parent / "logs")
            self.data["log_name"] = path.name
        previous = self.data.get("logging", False)
        self.data["logging"] = enabled
        try:
            self.write_settings()
        except OSError as exc:
            self.data["log_name"] = old_name
            self.data["logging"] = previous
            self.logging.set(previous)
            self.journal.write("Ошибка сохранения настройки", exc)
            messagebox.showerror("RazZapret", "Настройка журнала не сохранена")
            return
        self.logging.set(enabled)
        if enabled:
            self.journal = Journal(path, True)
            self.journal.write(f"START RazZapret 0.4.6 {sys.platform} cores={os.cpu_count()}")
        else:
            self.journal.write("STOP")
            self.journal.enabled = False
            self.journal.error = ""
        self.show_log()

    def save_flags(self):
        self.data.update(self.snapshot(), pause=self.pause.get())
        self.write_settings()
        self.journal.write("Настройки сохранены. Пауза при VPN: " + str(self.pause.get()))

    def write_settings(self):
        CONFIG.parent.mkdir(parents=True,exist_ok=True)
        tmp = CONFIG.with_suffix(".tmp")
        tmp.write_text(json.dumps(self.data,ensure_ascii=False),encoding="utf-8")
        tmp.replace(CONFIG)

    def set_login(self):
        try:
            self.save_flags()
            login(self.login.get())
        except (ValueError,OSError) as exc:
            self.login.set(AGENT.exists())
            self.status.set(str(exc))

    def save_profile(self):
        name = simpledialog.askstring("Сохранить профиль", "Название профиля")
        if not name or not name.strip():
            return
        name = name.strip()[:48]
        if name in self.profiles and not messagebox.askyesno("Профили","Заменить профиль?"):
            return
        self.profiles[name]=self.snapshot()
        self.save_flags()
        self.group.configure(values=list(self.profiles))
        self.group.set(name)

    def delete_profile(self):
        name = self.group.get()
        if name in self.profiles and messagebox.askyesno("Профили","Удалить профиль «"+name+"»?"):
            del self.profiles[name]
            self.save_flags()
            self.group.configure(values=list(self.profiles))
            self.group.set("")

    def load_profile(self,_):
        p = self.profiles[self.group.get()]
        self.mode.set(p["mode"])
        self.port.set(p["port"])
        for name, flag in self.options.items():
            flag.set(name in p["apps"])
        self.sites.delete("1.0","end")
        self.sites.insert("1.0",p["sites"])
        self.refresh()
        self.save_flags()

    def work(self,fn,done):
        if self.busy:
            return
        self.busy=True
        self.refresh()
        def background():
            try:
                self.events.put((done,fn(),None))
            except Exception as exc:
                self.events.put((done,None,exc))
        threading.Thread(target=background,daemon=True).start()

    def report(self,text):
        dialog=tk.Toplevel(self.window,bg=BG)
        dialog.title("Диагностика сети")
        tk.Label(dialog,text="Диагностика сети",font=("Helvetica",18,"bold"),fg=TEXT,bg=BG).pack(pady=12)
        for line in text.splitlines():
            tk.Label(dialog,text=line,bg=PANEL,fg=GREEN if "✓" in line else TEXT,
                     wraplength=420,justify="left",anchor="w",padx=14,pady=9).pack(fill="x",padx=14,pady=3)
        def copy():
            self.window.clipboard_clear()
            self.window.clipboard_append(text)
            button.configure(text="Скопировано")
        button=ttk.Button(dialog,text="Скопировать отчёт",command=copy)
        button.pack(pady=12)

    def telegram(self):
        if not self.process or self.process.poll() is not None:
            self.status.set("Сначала запусти встроенный tpws.")
            return
        link = f"tg://socks?server=127.0.0.1&port={self.active_port}"
        try:
            subprocess.Popen(["open" if MAC else "xdg-open", link])
            self.status.set("Подтверди в Telegram. После остановки tpws отключи прокси в Telegram.")
        except OSError:
            self.status.set(f"В Telegram выбери SOCKS5 127.0.0.1:{self.active_port}")

    def toggle(self):
        if self.pending_login is not None:
            self.window.after_cancel(self.pending_login)
            self.pending_login = None
        if self.paused:
            self.paused=False
            self.status.set("Zapret отключён")
            self.refresh()
            return
        self.switch(not self.running)

    def cancel_network_check(self):
        self.misses = 0
        self.ever_online = False
        self.network_generation += 1
        self.offline = False
        if self.network_timer is not None:
            self.window.after_cancel(self.network_timer)
            self.network_timer = None

    def check_youtube(self):
        self.cancel_network_check()
        self.status.set("Проверяем подключение…")
        self.connection_hint.configure(text="")
        self.poll_connection(self.network_generation, True)

    def poll_connection(self, generation, first=False):
        if generation != self.network_generation or not self.running or self.closing:
            return
        started = time.monotonic()
        port = self.active_port if self.process else None
        results = queue.Queue()

        def run():
            try:
                results.put(connection_state(port))
            except Exception as exc:
                results.put((False, False, type(exc).__name__))

        def complete():
            if generation != self.network_generation or not self.running or self.closing:
                return
            if results.empty():
                self.network_timer = self.window.after(100, complete)
                return
            youtube, online, details = results.get_nowait()
            self.misses = 0 if online else min(3, self.misses + 1)
            self.ever_online = self.ever_online or online
            self.offline = confirmed_offline(self.misses, self.ever_online)
            duration = int(1000 * (time.monotonic() - started))
            self.journal.write(f"Сеть: {details} интернет={online} сбоев подряд={self.misses} время={duration} мс")
            if online:
                self.status.set("Zapret работает")
                self.connection_hint.configure(text="" if youtube else "YouTube не ответил. Интернет доступен.")
            elif self.offline:
                self.status.set("Zapret недоступен")
                self.connection_hint.configure(text="Проверьте подключение к интернету")
            interval = 60 if online else 5
            delay = max(1000, int(1000 * (interval - (time.monotonic() - started))))
            self.network_timer = self.window.after(delay, self.poll_connection, generation)

        threading.Thread(target=run, daemon=True).start()
        self.network_timer = self.window.after(100, complete)

    def switch(self,enable,pausing=False,closing=False):
        if self.busy:
            return
        self.journal.write("Запуск" if enable else "Пауза при VPN" if pausing else "Отключение")
        def finish(_):
            self.journal.write("Движок запущен" if enable else "Движок остановлен")
            self.running=enable
            self.owned=enable
            self.connection_hint.configure(text="")
            self.paused=pausing
            self.status.set("Пауза при VPN" if pausing else "Zapret работает" if enable else "Zapret отключён")
            self.refresh()
            if enable and not closing:
                self.check_youtube()
            if closing:
                self.closing=True
                self.window.destroy()
        try:
            if enable and self.pause.get() and vpn():
                self.paused=True
                self.status.set("Пауза при VPN")
                self.refresh()
                return
            if enable:
                self.save_flags()
            if self.mode.get()==NATIVE:
                self.service=unit()
                if not self.service:
                    raise ValueError("Сначала установи системную службу по ссылке ниже.")
                if enable and active(self.service):
                    self.running=True
                    self.check_youtube()
                    self.refresh()
                    return
                self.work(lambda:change_service(self.service,enable),finish)
                return
            if enable:
                p=self.snapshot()
                hosts=domains(p["sites"]+" "+" ".join(PRESETS[k] for k in p["apps"]))
                self.process=launch(int(p["port"]),hosts)
                self.active_port=int(p["port"])
            else:
                stop_process(self.process)
                if self.process is not None:
                    self.journal.write(f"Плановая остановка tpws код={self.process.returncode}")
                self.process=None
            finish(None)
        except (OSError,ValueError,subprocess.SubprocessError) as exc:
            self.journal.write("Ошибка переключения", exc)
            self.status.set(str(exc)[:90])

    def monitor(self):
        if self.journal.error:
            self.show_log()
        if not self.events.empty():
            done,result,err=self.events.get_nowait()
            self.busy=False
            if err:
                self.journal.write("Ошибка фоновой операции", err)
                self.paused=False
                self.status.set("Действие отменено или нет прав." if isinstance(err,subprocess.SubprocessError) else str(err)[:90])
                self.refresh()
            else:
                done(result)
                if self.closing:
                    return
                self.refresh()
        if self.process and self.process.poll() is not None:
            self.journal.write(f"Неожиданная остановка tpws код={self.process.returncode}")
            self.process=None
            self.running=self.owned=False
            self.status.set("tpws остановлен. Проверь порт и профиль.")
            self.refresh()
        if not self.busy and not self.testing:
            try:
                if self.running and self.mode.get()==NATIVE and not active(self.service):
                    self.running=self.owned=False
                    self.journal.write("Системная служба недоступна, код завершения неизвестен")
                    self.status.set("Zapret отключён")
                    self.refresh()
                on=self.pause.get() and vpn()
                if self.paused and not on:
                    self.paused=False
                    self.refresh()
                    self.switch(True)
                elif on and self.running and self.owned:
                    self.switch(False,pausing=True)
            except (OSError,subprocess.SubprocessError):
                self.status.set("Невозможно определить состояние сети")
        self.window.after(150 if self.busy else 1800,self.monitor)

    def close(self):
        if self.busy:
            self.status.set("Дождись завершения операции.")
            return
        if self.owned and self.running:
            self.switch(False,closing=True)
        else:
            self.journal.write("EXIT RazZapret")
            self.window.destroy()


if __name__ == "__main__":
    if "--self-test" in sys.argv:
        self_test()
    else:
        root=tk.Tk()
        launcher=Launcher(root)
        if "--test-ui" in sys.argv:
            launcher.mode.set(NATIVE)
            launcher.refresh()
            launcher.mode.set(PROXY)
            launcher.refresh()
            root.after(500,launcher.close)
        root.mainloop()
