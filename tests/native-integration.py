"""Local-only HTTP fixtures and process smoke checks. No third-party Python packages."""
import base64
import ctypes
from ctypes import wintypes
import http.server
import json
import shutil
from pathlib import Path
import struct
import subprocess
import sys
import threading
import time
import uuid
import zlib

ROOT = Path(__file__).resolve().parents[1]
RUNTIME_ROOT = Path(sys.argv[1]).resolve().parent
RUNTIME = RUNTIME_ROOT / ("runtime-" + uuid.uuid4().hex)
RUNTIME.mkdir(parents=True)


def png():
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", 16, 16, 8, 2, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress((b"\0" + b"\x30\x70\xb0" * 16) * 16)) + chunk(b"IEND", b""))


class Fixtures(http.server.BaseHTTPRequestHandler):
    flaky_count = 0
    refresh_count = 0
    independent_count = 0
    image_header = ""
    reload_count = 0

    def log_message(self, *args):
        pass

    def handle_one_request(self):
        try:
            super().handle_one_request()
        except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
            pass  # Expected when testing cancellation and oversized responses.

    def send(self, status=200, content=None, kind="application/json", headers=None):
        data = json.dumps(content, ensure_ascii=False).encode() if not isinstance(content, bytes) else content
        self.send_response(status)
        self.send_header("Content-Type", kind)
        self.send_header("Content-Length", str(len(data)))
        for key, value in (headers or {}).items():
            self.send_header(key, value)
        self.end_headers()
        if self.command != "HEAD":
            try:
                self.wfile.write(data)
            except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
                pass

    def do_GET(self):
        if self.path == "/json":
            self.send(content={"value": 12.345})
        elif self.path == "/sensors":
            self.send(content={"Children": [
                {"SensorId": "/intelcpu/0/temperature/0", "RawValue": 62.5},
                {"SensorId": "/intelcpu/0/temperature/1", "RawValue": 55},
                {"SensorId": "/nvidiagpu/0/temperature/0", "RawValue": 50},
                {"SensorId": "/ram/0/temperature/0", "RawValue": 41},
            ]})
        elif self.path == "/utf16":
            self.send(content='{"value":12.345}'.encode("utf-16"))
        elif self.path == "/reloaded":
            Fixtures.reload_count += 1
            self.send(content={"value": 99})
        elif self.path == "/independent":
            Fixtures.independent_count += 1
            self.send(content={"value": Fixtures.independent_count})
        elif self.path == "/independent-reload":
            self.send(content={"value": 99})
        elif self.path == "/echo":
            self.send(content={"body": self.rfile.read(int(self.headers.get("Content-Length", "0"))).decode(),
                               "header": self.headers.get("X-Test", ""), "contentType": self.headers.get("Content-Type", "")})
        elif self.path == "/redirect":
            self.send(302, headers={"Location": "/json"})
        elif self.path == "/cross-origin":
            self.send(302, headers={"Location": f"http://localhost:{self.server.server_port}/echo"})
        elif self.path == "/large":
            self.send_response(200)
            self.send_header("Content-Length", str(11 * 1024 * 1024))
            self.end_headers()
        elif self.path in ("/bounded", "/stream-large"):
            self.send_response(200)
            self.send_header("Content-Type", "application/octet-stream")
            self.end_headers()
            try:
                for _ in range(1280 if self.path == "/bounded" else 1281):
                    self.wfile.write(b"x" * 8192)
            except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
                pass
        elif self.path == "/flaky":
            Fixtures.flaky_count += 1
            self.send(200 if Fixtures.flaky_count == 1 else 503, {"value": 42})
        elif self.path == "/refresh":
            Fixtures.refresh_count += 1
            self.send(503 if Fixtures.refresh_count == 3 else 200, {"value": Fixtures.refresh_count})
        elif self.path == "/image":
            Fixtures.image_header = self.headers.get("X-Test", "")
            self.send(content=png(), kind="image/png")
        elif self.path == "/image-header":
            self.send(content={"header": Fixtures.image_header})
        elif self.path == "/markdown":
            self.send(content={"text": "Logo ![logo](/image)"})
        elif self.path == "/data-image":
            self.send(content={"text": "![logo](data:image/png;base64," + base64.b64encode(png()).decode() + ")"})
        elif self.path == "/invalid-image":
            self.send(content=b"invalid", kind="image/png")
        elif self.path == "/slow":
            time.sleep(5)
            self.send(content={"value": 1})
        else:
            self.send(404, {"error": "missing"})

    do_POST = do_PUT = do_PATCH = do_DELETE = do_HEAD = do_GET


def memory(process_id):
    class Counters(ctypes.Structure):
        _fields_ = [("cb", ctypes.c_ulong), ("faults", ctypes.c_ulong)] + [
            (name, ctypes.c_size_t) for name in ("peak", "working", "peakPool", "pool", "peakNonPaged", "nonPaged", "pagefile", "peakPagefile", "private")]
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel.OpenProcess.restype = ctypes.c_void_p
    kernel.CloseHandle.argtypes = [ctypes.c_void_p]
    psapi = ctypes.WinDLL("psapi", use_last_error=True)
    psapi.GetProcessMemoryInfo.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_ulong]
    psapi.QueryWorkingSet.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_ulong]
    handle = kernel.OpenProcess(0x410, False, process_id)
    if not handle:
        raise ctypes.WinError(ctypes.get_last_error())
    try:
        counters = Counters()
        counters.cb = ctypes.sizeof(counters)
        if not psapi.GetProcessMemoryInfo(handle, ctypes.byref(counters), counters.cb):
            raise ctypes.WinError(ctypes.get_last_error())
        result = {"workingSetMiB": round(counters.working / 1048576, 2), "privateCommitMiB": round(counters.private / 1048576, 2)}
        entries = (ctypes.c_size_t * 100001)()
        if psapi.QueryWorkingSet(handle, ctypes.byref(entries), ctypes.sizeof(entries)):
            private_pages = sum(1 for flags in entries[1:entries[0] + 1] if not (flags & (1 << 8)))
            result["privateWorkingSetMiB"] = round(private_pages * 4096 / 1048576, 2)
        return result
    finally:
        kernel.CloseHandle(handle)


def find_window(process_id, class_name=None):
    user = ctypes.WinDLL("user32", use_last_error=True)
    callback_type = ctypes.WINFUNCTYPE(ctypes.c_int, ctypes.c_void_p, ctypes.c_ssize_t)
    user.GetWindowThreadProcessId.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_ulong)]
    user.GetClassNameW.argtypes = [ctypes.c_void_p, ctypes.c_wchar_p, ctypes.c_int]
    user.GetWindowTextW.argtypes = [ctypes.c_void_p, ctypes.c_wchar_p, ctypes.c_int]
    user.IsWindowVisible.argtypes = [ctypes.c_void_p]
    user.EnumWindows.argtypes = [callback_type, ctypes.c_ssize_t]
    found = []

    @callback_type
    def visit(window, _):
        pid = ctypes.c_ulong()
        user.GetWindowThreadProcessId(window, ctypes.byref(pid))
        if pid.value == process_id:
            name = ctypes.create_unicode_buffer(256)
            user.GetClassNameW(window, name, 256)
            title = ctypes.create_unicode_buffer(256)
            user.GetWindowTextW(window, title, 256)
            if (class_name is None and name.value.startswith("WindowsForms10.Window") and "PinPulse" in title.value and user.IsWindowVisible(window)) or name.value == class_name:
                found.append(window)
        return 1

    user.EnumWindows(visit, 0)
    return found[0] if found else None


def post(window, message):
    user = ctypes.WinDLL("user32", use_last_error=True)
    user.PostMessageW.argtypes = [ctypes.c_void_p, ctypes.c_uint, ctypes.c_size_t, ctypes.c_ssize_t]
    if not user.PostMessageW(window, message, 0, 0):
        raise ctypes.WinError(ctypes.get_last_error())


def check_tray_recovery(user, window):
    # Only manipulate the smoke process's own (HWND, uID) pair.
    class IconId(ctypes.Structure):
        _fields_ = [("size", wintypes.DWORD), ("window", wintypes.HWND),
                    ("uid", wintypes.UINT), ("guid", ctypes.c_byte * 16)]

    class NotifyIconV1(ctypes.Structure):
        _fields_ = IconId._fields_[:3] + [
            ("flags", wintypes.UINT), ("message", wintypes.UINT),
            ("icon", wintypes.HICON), ("tip", wintypes.WCHAR * 64)]

    shell = ctypes.WinDLL("shell32")
    identifier = IconId(ctypes.sizeof(IconId), window, 1)
    icon = NotifyIconV1(ctypes.sizeof(NotifyIconV1), window, 1)

    def registered():
        rect = wintypes.RECT()
        return shell.Shell_NotifyIconGetRect(ctypes.byref(identifier), ctypes.byref(rect)) >= 0

    if not registered():
        raise RuntimeError("Missing startup tray icon. Check the monitor's integrity level and crash.log")
    created = user.RegisterWindowMessageW("TaskbarCreated")
    for message, timer in ((0x113, 6), (created, 0)):  # WM_TIMER / TrayTimer, Explorer restart
        if not shell.Shell_NotifyIconW(2, ctypes.byref(icon)):  # NIM_DELETE
            raise RuntimeError("Unable to simulate notification area icon loss")
        user.SendMessageW(window, message, timer, 0)
        if not registered():
            raise RuntimeError("Monitor failed to restore its tray icon")
    user.SendMessageW(window, created, 0, 0)
    if not registered():
        raise RuntimeError("Duplicate TaskbarCreated lost the tray icon")
    print("Passed tray registration, timer recovery and Explorer restart notifications.", flush=True)


def smoke(executable, base):
    user = ctypes.WinDLL("user32", use_last_error=True)
    user.SetThreadDpiAwarenessContext.argtypes = [ctypes.c_void_p]
    user.SetThreadDpiAwarenessContext.restype = ctypes.c_void_p
    user.SetThreadDpiAwarenessContext(ctypes.c_void_p(-4))
    user.GetWindowRect.argtypes = [ctypes.c_void_p, ctypes.POINTER(wintypes.RECT)]
    work = wintypes.RECT()
    if not user.SystemParametersInfoW(0x30, 0, ctypes.byref(work), 0):
        raise ctypes.WinError(ctypes.get_last_error())
    class MonitorInfo(ctypes.Structure):
        _fields_ = [("size", wintypes.DWORD), ("monitor", wintypes.RECT),
                    ("work", wintypes.RECT), ("flags", wintypes.DWORD)]
    user.MonitorFromRect.argtypes = [ctypes.POINTER(wintypes.RECT), wintypes.DWORD]
    user.MonitorFromRect.restype = ctypes.c_void_p
    user.GetMonitorInfoW.argtypes = [ctypes.c_void_p, ctypes.POINTER(MonitorInfo)]
    monitor = MonitorInfo()
    monitor.size = ctypes.sizeof(monitor)
    if not user.GetMonitorInfoW(user.MonitorFromRect(ctypes.byref(work), 2), ctypes.byref(monitor)):
        raise ctypes.WinError(ctypes.get_last_error())
    screen = monitor.monitor
    for binary in (executable, executable.with_name("PinPulse.Settings.exe")):
        image = binary.read_bytes()
        pe_offset = struct.unpack_from("<I", image, 0x3C)[0]
        subsystem = struct.unpack_from("<H", image, pe_offset + 24 + 68)[0]
        if subsystem != 2:  # IMAGE_SUBSYSTEM_WINDOWS_GUI
            raise RuntimeError(f"{binary.name} must use the GUI subsystem to avoid a console window")
    config = {"language": "zh-CN", "refreshSeconds": 1, "displayTemplate": "{items}", "windowMaxWidth": 320,
              "windowMaxHeight": 240, "startWithWindows": False,
              "windowLeft": work.right - 1, "windowTop": work.bottom - 1,
              "items": [{"id": "json", "url": base + "/json", "template": "Value ${$.value:0.00}"}]}
    for label, items in (("text", config["items"]), ("image", [{"id": "image", "url": base + "/image"}])):
        config["items"] = items
        (RUNTIME / "config.json").write_text(json.dumps(config), encoding="utf-8")
        startup = subprocess.STARTUPINFO()
        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = 0
        process = subprocess.Popen([str(executable), "--config-dir", str(RUNTIME), "--smoke-test"], startupinfo=startup)
        try:
            time.sleep(2)
            if process.poll() is not None:
                raise RuntimeError("Native monitor exited before smoke check")
            print("Native " + label + " process: " + json.dumps(memory(process.pid)), flush=True)
            # Ensure the resident executable hasn't loaded the .NET runtime.
            command = f"(Get-Process -Id {process.pid}).Modules.ModuleName | Where-Object {{ $_ -match '^(clr|coreclr|mscoree)\\.dll$' }}"
            modules = subprocess.check_output(["powershell", "-NoProfile", "-Command", command], text=True).strip()
            if modules:
                raise RuntimeError("Unexpected .NET runtime in resident process: " + modules)
            window = find_window(process.pid, "PinPulseNativeWindow")
            if not window:
                raise RuntimeError("Native floating window missing")
            if label == "text":
                subprocess.run([sys.argv[3], "--preview", str(window), str(RUNTIME)], check=True, timeout=10)
            def check_position():
                bounds = wintypes.RECT()
                if not user.GetWindowRect(window, ctypes.byref(bounds)):
                    raise ctypes.WinError(ctypes.get_last_error())
                if not (screen.left <= bounds.left < bounds.right <= screen.right and
                        screen.top <= bounds.top < bounds.bottom <= screen.bottom):
                    raise RuntimeError("Floating window extends outside the monitor")
                if config["windowTop"] + (bounds.bottom - bounds.top) <= screen.bottom and bounds.top != config["windowTop"]:
                    raise RuntimeError("Intentional taskbar placement was moved into the work area")
            check_position()
            if label == "text":
                # Exercise recovery after an already running window is moved under the taskbar.
                user.SetWindowPos.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_int, ctypes.c_int,
                                              ctypes.c_int, ctypes.c_int, ctypes.c_uint]
                user.SetWindowPos(window, None, work.right - 1, work.bottom - 1, 0, 0, 0x15)
                post(window, 0x7E)  # WM_DISPLAYCHANGE: same recovery used for monitor layout changes.
                time.sleep(0.1)
                check_position()
                # A taskbar/other topmost window can change z-order without a new API result.
                user.ShowWindow.argtypes = [ctypes.c_void_p, ctypes.c_int]
                user.ShowWindow(window, 4)
                user.SetWindowPos(window, ctypes.c_void_p(-2), 0, 0, 0, 0, 0x13)  # HWND_NOTOPMOST
                user.SendMessageW.argtypes = [ctypes.c_void_p, ctypes.c_uint, ctypes.c_size_t, ctypes.c_ssize_t]
                user.SendMessageW(window, 0x113, 5, 0)  # WM_TIMER / VisibilityTimer
                user.GetWindowLongW.argtypes = [ctypes.c_void_p, ctypes.c_int]
                if not (user.GetWindowLongW(window, -20) & 0x8):  # WS_EX_TOPMOST
                    raise RuntimeError("Floating window did not restore its topmost state")
                config["items"][0]["url"] = base + "/reloaded"
                (RUNTIME / "config.json").write_text(json.dumps(config), encoding="utf-8")
                user.RegisterWindowMessageW.argtypes = [ctypes.c_wchar_p]
                post(window, user.RegisterWindowMessageW("PinPulse.ConfigChanged"))
                deadline = time.monotonic() + 2
                while not Fixtures.reload_count and time.monotonic() < deadline:
                    time.sleep(0.05)
                if not Fixtures.reload_count:
                    raise RuntimeError("Live configuration reload failed")
            if process.wait(timeout=15) != 0:
                raise RuntimeError("Native smoke process failed")
        finally:
            if process.poll() is None:
                process.terminate()
                process.wait()
    # Switch a running instance in both directions without losing its floating position.
    config.update(windowLeft=180, windowTop=180, windowDisplayMode="floating")
    config["items"] = [{"id": "json", "url": base + "/json", "template": "Value ${$.value:0.00}"}]
    config_path = RUNTIME / "config.json"
    config_path.write_text(json.dumps(config), encoding="utf-8")
    process = subprocess.Popen([str(executable), "--config-dir", str(RUNTIME), "--smoke-test"], startupinfo=startup)
    try:
        deadline = time.monotonic() + 3
        window = None
        while not window and time.monotonic() < deadline:
            window = find_window(process.pid, "PinPulseNativeWindow")
            time.sleep(0.05)
        if not window:
            raise RuntimeError("Native mode-switch window missing")
        user.FindWindowW.argtypes = [ctypes.c_wchar_p, ctypes.c_wchar_p]
        user.FindWindowW.restype = ctypes.c_void_p
        user.IsWindowVisible.argtypes = [wintypes.HWND]
        user.IsIconic.argtypes = [wintypes.HWND]
        user.GetWindow.argtypes = [wintypes.HWND, wintypes.UINT]
        user.GetWindow.restype = wintypes.HWND
        user.SendMessageW.argtypes = [ctypes.c_void_p, ctypes.c_uint, ctypes.c_size_t, ctypes.c_ssize_t]
        user.SendMessageW.restype = ctypes.c_ssize_t
        taskbar = user.FindWindowW("Shell_TrayWnd", None)
        if taskbar:
            check_tray_recovery(user, window)
        config["windowDisplayMode"] = "taskbar"
        config_path.write_text(json.dumps(config), encoding="utf-8")
        post(window, user.RegisterWindowMessageW("PinPulse.ConfigChanged"))
        time.sleep(0.3)
        if user.IsWindowVisible(window):
            bar, bounds = wintypes.RECT(), wintypes.RECT()
            if not taskbar or not user.GetWindowRect(taskbar, ctypes.byref(bar)):
                raise RuntimeError("Fixed mode visible without taskbar")
            user.GetWindowRect(window, ctypes.byref(bounds))
            if not (bar.left <= bounds.left < bounds.right <= bar.right and
                    bar.top <= bounds.top < bounds.bottom <= bar.bottom):
                raise RuntimeError("Fixed window extends outside taskbar")
            # Both windows may still have WS_EX_TOPMOST when Explorer covers the overlay.
            def above_taskbar():
                current = user.GetWindow(taskbar, 3)  # GW_HWNDPREV
                for _ in range(256):
                    if not current or current == window:
                        return current == window
                    current = user.GetWindow(current, 3)
                return False

            # Two recoveries must fit within a single 250 ms fallback interval.
            deadline = time.perf_counter() + 0.20
            for behind in (taskbar, -2):  # behind Explorer, then HWND_NOTOPMOST
                if not user.SetWindowPos(window, behind, 0, 0, 0, 0, 0x13):
                    raise ctypes.WinError(ctypes.get_last_error())
                while not (user.GetWindowLongW(window, -20) & 8 and above_taskbar()):
                    if time.perf_counter() >= deadline:
                        raise RuntimeError("Taskbar overlay did not recover z-order on shell events")
                    time.sleep(0.005)
            for command in (0, 7):  # SW_HIDE, SW_SHOWMINNOACTIVE
                user.ShowWindow(window, command)
                user.SendMessageW(window, 0x113, 5, 0)  # WM_TIMER / VisibilityTimer
                if not user.IsWindowVisible(window) or user.IsIconic(window):
                    raise RuntimeError("Taskbar overlay stayed hidden or minimized")
            print("Passed taskbar z-order, visibility and minimize recovery.", flush=True)
            point = ((bounds.top + 5) & 0xFFFF) << 16 | ((bounds.left + 5) & 0xFFFF)
            if user.SendMessageW(window, 0x84, 0, point) != 2:  # HTCAPTION
                raise RuntimeError("Taskbar window does not permit dragging")
            width, height = bounds.right - bounds.left, bounds.bottom - bounds.top
            horizontal = bar.right - bar.left >= bar.bottom - bar.top
            for x, y in ((bar.left - 1000, bar.top - 1000), (bar.right + 1000, bar.bottom + 1000),
                         (bar.left + 100, bar.top + 100)):
                proposed = wintypes.RECT(x, y, x + width, y + height)
                user.SendMessageW(window, 0x216, 0, ctypes.addressof(proposed))  # WM_MOVING
                if not (bar.left <= proposed.left < proposed.right <= bar.right and
                        bar.top <= proposed.top < proposed.bottom <= bar.bottom):
                    raise RuntimeError("Dragging escaped taskbar bounds")
                if (horizontal and proposed.top != bounds.top) or (not horizontal and proposed.left != bounds.left):
                    raise RuntimeError("Dragging escaped taskbar axis")
                user.SetWindowPos(window, None, proposed.left, proposed.top, 0, 0, 0x15)
                user.SendMessageW(window, 0x232, 0, 0)
                actual = wintypes.RECT()
                user.GetWindowRect(window, ctypes.byref(actual))
                if (actual.left, actual.top) != (proposed.left, proposed.top):
                    raise RuntimeError("Render reset dragged taskbar position")
        post(window, 0x232)  # WM_EXITSIZEMOVE must not save docked coordinates.
        time.sleep(0.1)
        saved = json.loads(config_path.read_text(encoding="utf-8"))
        if (saved["windowLeft"], saved["windowTop"]) != (180, 180):
            raise RuntimeError("Taskbar mode overwrote floating position")
        config["windowDisplayMode"] = "floating"
        config_path.write_text(json.dumps(config), encoding="utf-8")
        post(window, user.RegisterWindowMessageW("PinPulse.ConfigChanged"))
        time.sleep(0.3)
        bounds = wintypes.RECT()
        user.GetWindowRect(window, ctypes.byref(bounds))
        if not user.IsWindowVisible(window) or (bounds.left, bounds.top) != (180, 180):
            raise RuntimeError("Switching back did not restore floating position")
        if user.SendMessageW(window, 0x84, 0, (185 << 16) | 185) != 2:  # HTCAPTION
            raise RuntimeError("Floating dragging was not restored")
        post(window, 0x10)
        if process.wait(timeout=10) != 0:
            raise RuntimeError("Mode-switch monitor exit failed")
    finally:
        if process.poll() is None:
            process.terminate()
            process.wait()
    print("Passed native taskbar drag constraints, retained position, live mode switching and floating restoration.", flush=True)
    if (RUNTIME / "crash.log").exists():
        raise RuntimeError((RUNTIME / "crash.log").read_text(encoding="utf-8"))
    print("Passed native window/tray startup, refresh, clean exit, and no-CLR smoke checks.", flush=True)
    helper = executable.with_name("PinPulse.Settings.exe")
    startup = subprocess.STARTUPINFO()
    startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
    startup.wShowWindow = 4
    process = subprocess.Popen([str(helper), "--settings", "--config-dir", str(RUNTIME)], startupinfo=startup)
    try:
        deadline = time.monotonic() + 10
        window = None
        while process.poll() is None and time.monotonic() < deadline:
            window = find_window(process.pid)
            if window:
                break
            time.sleep(0.1)
        if not window:
            raise RuntimeError("Settings helper window missing")
        time.sleep(0.3)  # Let the constructor finish and the modal loop start.
        post(window, 0x10)  # WM_CLOSE; exercise cancel without modifying startup preferences.
        if process.wait(timeout=10) != 0:
            raise RuntimeError("Settings helper exit failed")
    finally:
        if process.poll() is None:
            process.terminate()
            process.wait()
    print("Passed settings helper launch and exit check.", flush=True)


def check_independent_refresh(executable, base):
    before = Fixtures.independent_count
    config = {"refreshSeconds": 300, "items": [
        {"id": "slow", "url": base + "/slow", "intervalSeconds": 60},
        {"id": "fast", "url": base + "/independent", "intervalSeconds": 1, "template": "$.value"},
    ]}
    (RUNTIME / "config.json").write_text(json.dumps(config), encoding="utf-8")
    process = subprocess.Popen([str(executable), "--config-dir", str(RUNTIME), "--smoke-test"])
    try:
        deadline = time.monotonic() + 3.5
        while process.poll() is None and time.monotonic() < deadline and Fixtures.independent_count < before + 2:
            time.sleep(0.05)
        if Fixtures.independent_count < before + 2:
            raise RuntimeError("Fast item did not refresh twice before the slow request completed")
        window = find_window(process.pid, "PinPulseNativeWindow")
        if not window:
            raise RuntimeError("Independent refresh smoke window missing")
        post(window, 0x10)  # WM_CLOSE while the slow request is still in progress.
        if process.wait(timeout=3) != 0:
            raise RuntimeError("Monitor failed to exit with a request in flight")
    finally:
        if process.poll() is None:
            process.terminate()
            process.wait()
    print("Passed independent refresh and cancellation in the native process.", flush=True)


def check_temperature_worker(executable):
    helper = executable.with_name("PinPulse.Settings.exe")
    process = subprocess.run([str(helper), "--temperature-sensors", "7"], input=b"SS",
                             capture_output=True, check=True, timeout=15, creationflags=subprocess.CREATE_NO_WINDOW)
    samples = [json.loads(line) for line in process.stdout.splitlines()]
    if len(samples) != 2:
        raise RuntimeError(f"Expected two local temperature samples, got {process.stdout!r} {process.stderr!r}")
    for sample in samples:
        if not isinstance(sample, dict) or any(
            key not in ("cpuTemperature", "memoryTemperature", "gpuTemperature") or
            type(value) not in (int, float) or not -20 <= value <= 150
            for key, value in sample.items()
        ):
            raise RuntimeError(f"Invalid local temperature sample: {sample!r}")
    print(f"Passed built-in temperature worker sampling and exit: {samples[-1]}", flush=True)


def main():
    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Fixtures)
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    base = f"http://127.0.0.1:{server.server_port}"
    try:
        subprocess.run([sys.argv[1], str(ROOT / "tests" / "template-cases.json"), str(RUNTIME), base], check=True, timeout=60)
        subprocess.run([sys.argv[3], str(RUNTIME / "render-layouts.json")], check=True, timeout=10)
        check_temperature_worker(Path(sys.argv[2]))
        check_independent_refresh(Path(sys.argv[2]), base)
        smoke(Path(sys.argv[2]), base)
        # Keep failed runs for diagnosis; successful runs should leave no runtime files.
        if RUNTIME.resolve().parent != RUNTIME_ROOT:
            raise RuntimeError("Unexpected runtime directory")
        shutil.rmtree(RUNTIME)
    finally:
        server.shutdown()
        server.server_close()


if __name__ == "__main__":
    main()
