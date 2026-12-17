#include "Core.h"
#include <dwmapi.h>
#include <shellapi.h>
#include <shlobj.h>
#include <shobjidl.h>
#include <algorithm>
#include <condition_variable>
#include <thread>
#include <stdexcept>
#include <cstring>

using namespace pinpulse;
namespace {
constexpr UINT DataReady = WM_APP + 1, TrayEvent = WM_APP + 2, CheckTaskbar = WM_APP + 3;
constexpr UINT PositionTimer = 2, SettingsTimer = 3, SmokeTimer = 4, VisibilityTimer = 5, TrayTimer = 6;
constexpr UINT Toggle = 101, Refresh = 102, Settings = 103, Folder = 104, Exit = 105, Reload = 106;
std::wstring ExePath() {
    std::wstring path(32768, L'\0'); DWORD count = GetModuleFileNameW(nullptr, &path[0], static_cast<DWORD>(path.size()));
    if (!count || count >= path.size()) throw std::runtime_error("Cannot locate executable");
    path.resize(count); return path;
}
COLORREF ParseColor(const std::string& value, COLORREF fallback) {
    if (value.size() != 7 || value[0] != '#') return fallback;
    try {
        size_t n; unsigned long color = std::stoul(value.substr(1), &n, 16);
        return n == 6 ? RGB((color >> 16) & 255,(color >> 8) & 255,color & 255) : fallback;
    } catch (...) { return fallback; }
}
Gdiplus::Color Color(COLORREF color) { return Gdiplus::Color(255,GetRValue(color),GetGValue(color),GetBValue(color)); }
bool TaskbarArea(RECT& area) {
    HWND taskbar = FindWindowW(L"Shell_TrayWnd",nullptr);
    RECT bounds{};
    if (!taskbar || !IsWindowVisible(taskbar) || !GetWindowRect(taskbar,&bounds)) return false;
    MONITORINFO monitor{sizeof(monitor)};
    if (!GetMonitorInfoW(MonitorFromWindow(taskbar,MONITOR_DEFAULTTOPRIMARY),&monitor) ||
        !IntersectRect(&area,&bounds,&monitor.rcMonitor)) return false;
    // Auto-hidden taskbars leave only a thin activation strip on-screen.
    if (area.right-area.left < 8 || area.bottom-area.top < 8) return false;
    RECT tray{};
    HWND notification = FindWindowExW(taskbar,nullptr,L"TrayNotifyWnd",nullptr);
    if (notification && GetWindowRect(notification,&tray)) {
        if (bounds.right-bounds.left >= bounds.bottom-bounds.top) {
            if (tray.left > area.left) area.right = std::min(area.right,tray.left);
        } else if (tray.top > area.top) area.bottom = std::min(area.bottom,tray.top);
    }
    InflateRect(&area,-2,-2);
    return area.right > area.left && area.bottom > area.top;
}
void Log(const std::wstring& directory, const std::string& message) {
    HANDLE file = CreateFileW((directory + L"\\crash.log").c_str(), FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file != INVALID_HANDLE_VALUE) {
        SYSTEMTIME now; GetLocalTime(&now); char stamp[64];
        std::snprintf(stamp,sizeof(stamp),"%04d-%02d-%02d %02d:%02d:%02d ",now.wYear,now.wMonth,now.wDay,now.wHour,now.wMinute,now.wSecond);
        std::string line = stamp + message + "\r\n"; DWORD written;
        WriteFile(file,line.data(),static_cast<DWORD>(line.size()),&written,nullptr); CloseHandle(file);
    }
}
void SyncStartup(bool enabled, const std::wstring& executable) {
    wchar_t startup[MAX_PATH];
    if (FAILED(SHGetFolderPathW(nullptr,CSIDL_STARTUP,nullptr,SHGFP_TYPE_CURRENT,startup))) throw std::runtime_error("Startup folder unavailable");
    std::wstring link = std::wstring(startup) + L"\\PinPulse.lnk";
    if (!enabled) { if (!DeleteFileW(link.c_str()) && GetLastError() != ERROR_FILE_NOT_FOUND) throw std::runtime_error("Cannot remove startup shortcut"); return; }
    IShellLinkW* shortcut = nullptr;
    if (FAILED(CoCreateInstance(CLSID_ShellLink,nullptr,CLSCTX_INPROC_SERVER,IID_IShellLinkW,reinterpret_cast<void**>(&shortcut)))) throw std::runtime_error("Cannot create startup shortcut");
    std::wstring directory = executable.substr(0,executable.find_last_of(L"\\/"));
    IPersistFile* file = nullptr;
    auto result = shortcut->QueryInterface(IID_IPersistFile,reinterpret_cast<void**>(&file));
    if (SUCCEEDED(result)) {
        wchar_t target[MAX_PATH]{}, working[MAX_PATH]{}, args[MAX_PATH]{};
        bool current = SUCCEEDED(file->Load(link.c_str(),STGM_READ)) &&
            shortcut->GetPath(target,MAX_PATH,nullptr,SLGP_RAWPATH) == S_OK &&
            !_wcsicmp(target,executable.c_str()) &&
            SUCCEEDED(shortcut->GetWorkingDirectory(working,MAX_PATH)) && !_wcsicmp(working,directory.c_str()) &&
            SUCCEEDED(shortcut->GetArguments(args,MAX_PATH)) && !args[0];
        if (!current) {
            result = shortcut->SetPath(executable.c_str());
            if (SUCCEEDED(result)) result = shortcut->SetWorkingDirectory(directory.c_str());
            if (SUCCEEDED(result)) result = shortcut->SetArguments(L"");
            if (SUCCEEDED(result)) result = file->Save(link.c_str(),TRUE);
        }
        file->Release();
    }
    shortcut->Release();
    if (FAILED(result)) throw std::runtime_error("Cannot save startup shortcut, HRESULT " + std::to_string(result));
}
struct Update {
    unsigned generation;
    Content content;
    bool error = false;
    std::string detail;
};

class App {
    std::wstring executable_, directory_, configPath_;
    Json config_;
    RECT taskbarArea_{};
    bool taskbarAvailable_ = false;
    HWINEVENTHOOK foregroundHook_ = nullptr, reorderHook_ = nullptr;
    inline static App* taskbarObserver_ = nullptr;
    bool checkPosted_ = false;
    HWND window_ = nullptr;
    HICON icon_ = nullptr;
    NOTIFYICONDATAW tray_{};
    UINT trayRetryMs_ = 0;
    bool trayVisible_ = false, hidden_ = false, smoke_ = false, stopping_ = false, menuOpen_ = false;
    unsigned generation_ = 1;
    Content content_;
    HANDLE previewMap_ = nullptr;
    unsigned char* previewView_ = nullptr;
    static constexpr DWORD PreviewCapacity = 1024 * 1024;
    bool error_ = false;
    HANDLE settingsProcess_ = nullptr;
    UINT taskbarCreated_ = RegisterWindowMessageW(L"TaskbarCreated");
    UINT configChanged_ = RegisterWindowMessageW(L"PinPulse.ConfigChanged");
    std::thread worker_;
    std::mutex mutex_;
    std::condition_variable wake_;
    bool workerStopping_ = false, pending_ = false, resultsReady_ = false;
    bool pendingForceApiRefresh_ = false;
    Json requestedConfig_;
    unsigned requestedGeneration_ = 0;

    bool Chinese() const { return String(config_,"language","zh-CN").rfind("en",0) != 0; }
    bool TaskbarMode() const { return String(config_,"windowDisplayMode","floating") == "taskbar"; }
    const wchar_t* Text(const wchar_t* chinese, const wchar_t* english) const { return Chinese() ? chinese : english; }
    int WidthLimit() const {
        int legacy = Int(config_,"windowFixedWidth",Int(config_,"taskbarFixedWidth",0,0,4000),0,4000);
        int width = legacy > 0 ? legacy : Int(config_,"windowMaxWidth",Int(config_,"taskbarMaxWidth",0,0,4000),0,4000);
        return width > 0 ? std::max(80,width) : 0;
    }
    float DpiScale() const {
        using GetDpi = UINT(WINAPI*)(HWND);
        static auto getDpi = reinterpret_cast<GetDpi>(GetProcAddress(GetModuleHandleW(L"user32.dll"),"GetDpiForWindow"));
        return getDpi && window_ ? getDpi(window_) / 96.0f : 1.0f;
    }
    void StartWorker() {
        worker_ = std::thread([this] {
            MonitorService service([this] {
                {
                    std::lock_guard<std::mutex> lock(mutex_);
                    resultsReady_ = true;
                }
                wake_.notify_one();
            });
            Json snapshot;
            unsigned generation = 0;
            for (;;) {
                bool forceApiRefresh;
                {
                    std::unique_lock<std::mutex> lock(mutex_);
                    auto ready = [this]{ return workerStopping_ || pending_ || resultsReady_; };
                    auto deadline = service.NextRefresh();
                    if (deadline == std::chrono::steady_clock::time_point::max()) wake_.wait(lock,ready);
                    else wake_.wait_until(lock,deadline,ready);
                    if (workerStopping_) break;
                    if (pending_) {
                        snapshot = std::move(requestedConfig_);
                        generation = requestedGeneration_;
                        pending_ = false;
                    }
                    resultsReady_ = false;
                    forceApiRefresh = pendingForceApiRefresh_; pendingForceApiRefresh_ = false;
                }
                auto update = std::make_unique<Update>(); update->generation = generation;
                try { update->content = service.Update(snapshot,forceApiRefresh); }
                catch (const std::exception& ex) { update->error = true; update->detail = ex.what(); }
                {
                    std::lock_guard<std::mutex> lock(mutex_);
                    if (workerStopping_) break;
                }
                if (PostMessageW(window_,DataReady,0,reinterpret_cast<LPARAM>(update.get()))) update.release();
            }
        });
    }
    void StopWorker() {
        { std::lock_guard<std::mutex> lock(mutex_); workerStopping_ = true; }
        wake_.notify_one();
        if (worker_.joinable()) worker_.join();
        MSG message;
        while (PeekMessageW(&message,window_,DataReady,DataReady,PM_REMOVE)) delete reinterpret_cast<Update*>(message.lParam);
    }
    void RequestRefresh(bool forceApiRefresh = false) {
        {
            std::lock_guard<std::mutex> lock(mutex_);
            requestedConfig_ = config_; requestedGeneration_ = generation_; pending_ = true;
            pendingForceApiRefresh_ |= forceApiRefresh;
        }
        wake_.notify_one();
    }
    void EnsureTrayIcon(bool shellRestarted = false) {
        if (stopping_) return;
        constexpr UINT allFields = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        // Reapply the callback and icon too if Explorer rebuilt the notification area.
        tray_.uFlags = shellRestarted ? allFields : NIF_TIP;
        if (trayVisible_ && Shell_NotifyIconW(NIM_MODIFY,&tray_)) return;
        tray_.uFlags = allFields;
        SetLastError(ERROR_SUCCESS);
        trayVisible_ = Shell_NotifyIconW(NIM_ADD,&tray_) != FALSE;
        DWORD error = GetLastError();
        // Explorer may have accepted a previous add even if its reply timed out.
        if (!trayVisible_) trayVisible_ = Shell_NotifyIconW(NIM_MODIFY,&tray_) != FALSE;
        if (trayVisible_) {
            trayRetryMs_ = 0;
            SetTimer(window_,TrayTimer,15000,nullptr);
        } else {
            if (!trayRetryMs_) Log(directory_,error == ERROR_ACCESS_DENIED
                ? "Tray icon access denied (5). Check the integrity level of PinPulse and Explorer."
                : "Tray icon registration failed, error " + std::to_string(error) + ". Retrying.");
            trayRetryMs_ = trayRetryMs_ ? std::min(15000u,trayRetryMs_*2) : 1000;
            SetTimer(window_,TrayTimer,trayRetryMs_,nullptr);
        }
    }
    void SetTooltip(const std::string& text) {
        std::wstring tip = L"PinPulse - " + Wide(text); if (tip.size() >= 127) tip.resize(126);
        if (!tip.empty() && tip.back() >= 0xd800 && tip.back() <= 0xdbff) tip.pop_back();
        if (tip == tray_.szTip) return;
        wcsncpy_s(tray_.szTip,tip.c_str(),_TRUNCATE);
        if (trayVisible_) EnsureTrayIcon();
    }
    void Accept(Update& update) {
        if (update.generation != generation_) return;
        if (update.error) {
            Content error; error.text = Chinese() ? u8"接口错误" : "API error";
            SetContent(std::move(error),true); SetTooltip(update.detail);
        } else { SetContent(std::move(update.content),false); SetTooltip(content_.text); }
    }
    void SetContent(Content content, bool error) {
        if (content.text == content_.text && content.images == content_.images && content.wrapItems == content_.wrapItems &&
            content.gridRows == content_.gridRows && content.previewValues == content_.previewValues && content.previewTemplates == content_.previewTemplates && error == error_) return;
        content_ = std::move(content); error_ = error; Render();
    }
    static void CALLBACK OnWindowEvent(HWINEVENTHOOK, DWORD event, HWND hwnd, LONG, LONG, DWORD, DWORD) {
        // Out-of-context hooks run on our UI thread. Coalesce shell event bursts.
        App* app = taskbarObserver_;
        if (!app || app->checkPosted_ || app->hidden_) return;
        if (event == EVENT_OBJECT_REORDER && hwnd != GetDesktopWindow()) return;
        app->checkPosted_ = PostMessageW(app->window_,CheckTaskbar,0,0) != FALSE;
    }
    void TrackTaskbar(bool enabled) {
        BOOL excludeFromPeek = enabled;
        DwmSetWindowAttribute(window_,DWMWA_EXCLUDED_FROM_PEEK,&excludeFromPeek,sizeof(excludeFromPeek));
        if (enabled) {
            taskbarObserver_ = this;
            constexpr DWORD flags = WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS;
            foregroundHook_ = SetWinEventHook(EVENT_SYSTEM_FOREGROUND,EVENT_SYSTEM_FOREGROUND,nullptr,OnWindowEvent,0,0,flags);
            reorderHook_ = SetWinEventHook(EVENT_OBJECT_REORDER,EVENT_OBJECT_REORDER,nullptr,OnWindowEvent,0,0,flags);
        } else {
            taskbarObserver_ = nullptr;
            if (foregroundHook_) UnhookWinEvent(foregroundHook_);
            if (reorderHook_) UnhookWinEvent(reorderHook_);
            foregroundHook_ = reorderHook_ = nullptr;
        }
    }
    void EnsureTopmost() {
        if (hidden_ || menuOpen_) return;
        if (TaskbarMode()) {
            if (!taskbarAvailable_) return;
            if (!IsWindowVisible(window_) || IsIconic(window_)) ShowWindow(window_,SW_SHOWNOACTIVATE);
            // Both windows can be topmost. Only raise ours if the shell is above it.
            if (GetWindowLongPtrW(window_,GWL_EXSTYLE) & WS_EX_TOPMOST) {
                HWND bar = FindWindowW(L"Shell_TrayWnd",nullptr);
                HWND above = GetWindow(window_,GW_HWNDPREV);
                for (int i = 0; above && above != bar && i < 128; ++i) above = GetWindow(above,GW_HWNDPREV);
                if (!bar || above != bar) return;
            }
        } else if (settingsProcess_ || !IsWindowVisible(window_)) return;
        SetWindowPos(window_,HWND_TOPMOST,0,0,0,0,SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }
    void CheckVisibility() {
        if (TaskbarMode()) {
            if (hidden_) return;
            RECT area{};
            bool available = TaskbarArea(area);
            if (available != taskbarAvailable_ || (available && !EqualRect(&area,&taskbarArea_))) {
                Render();
                return;
            }
        }
        EnsureTopmost();
    }
    void ReloadConfig() {
        try {
            Json next = LoadConfig(configPath_);
            bool wasTaskbar = TaskbarMode();
            config_ = std::move(next); ++generation_;
            if (wasTaskbar != TaskbarMode()) TrackTaskbar(TaskbarMode());
            if (wasTaskbar && !TaskbarMode()) {
                SetWindowPos(window_,nullptr,Int(config_,"windowLeft",GetSystemMetrics(SM_CXSCREEN)/2,-32000,32000),
                    Int(config_,"windowTop",GetSystemMetrics(SM_CYSCREEN)/2,-32000,32000),0,0,SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                if (!hidden_) ShowWindow(window_,SW_SHOWNOACTIVATE);
            }
            SetTimer(window_,VisibilityTimer,TaskbarMode() ? 250 : 2000,nullptr);
            Render(); RequestRefresh();
        } catch (const std::exception& ex) {
            MessageBoxW(window_,Wide(ex.what()).c_str(),L"PinPulse",MB_OK | MB_ICONWARNING);
        }
    }
    void SavePosition() {
        if (smoke_ || settingsProcess_) return;
        RECT bounds; if (!GetWindowRect(window_,&bounds)) return;
        try {
            // Re-read to preserve edits made by the settings helper or a text editor.
            Json latest = LoadConfig(configPath_);
            if (TaskbarMode()) latest["taskbarPositionOffset"] = Int(config_,"taskbarPositionOffset",0,0,32000);
            else {
                latest["windowLeft"] = bounds.left; latest["windowTop"] = bounds.top;
                config_["windowLeft"] = bounds.left; config_["windowTop"] = bounds.top;
            }
            SaveConfig(configPath_,latest);
        } catch (const std::exception& ex) { Log(directory_,std::string("Save position: ") + ex.what()); }
    }
    void OpenSettings() {
        if (settingsProcess_) return;
        std::wstring helper = executable_.substr(0,executable_.find_last_of(L"\\/")) + L"\\PinPulse.Settings.exe";
        std::wstring command = L"\"" + helper + L"\" --settings --config-dir \"" + directory_ + L"\" --owner-window " + std::to_wstring(reinterpret_cast<UINT_PTR>(window_));
        STARTUPINFOW startup{}; startup.cb = sizeof(startup); PROCESS_INFORMATION process{};
        if (!CreateProcessW(helper.c_str(),&command[0],nullptr,nullptr,FALSE,0,nullptr,directory_.c_str(),&startup,&process)) {
            MessageBoxW(window_,Text(L"找不到设置程序，请将 PinPulse.Settings.exe 放在主程序旁。",L"Place PinPulse.Settings.exe beside PinPulse.exe."),L"PinPulse",MB_OK | MB_ICONWARNING); return;
        }
        CloseHandle(process.hThread); settingsProcess_ = process.hProcess;
        if (!TaskbarMode()) SetWindowPos(window_,HWND_NOTOPMOST,0,0,0,0,SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        SetTimer(window_,SettingsTimer,500,nullptr);
    }
    void CheckSettings() {
        if (!settingsProcess_ || WaitForSingleObject(settingsProcess_,0) != WAIT_OBJECT_0) return;
        CloseHandle(settingsProcess_); settingsProcess_ = nullptr; KillTimer(window_,SettingsTimer);
        ReloadConfig();
    }
    void Menu() {
        HMENU menu = CreatePopupMenu();
        AppendMenuW(menu,MF_STRING,Toggle,Text(L"显示／隐藏",L"Show / hide"));
        AppendMenuW(menu,MF_STRING,Refresh,Text(L"立即刷新",L"Refresh now"));
        AppendMenuW(menu,MF_STRING,Settings,Text(L"设置…",L"Settings..."));
        AppendMenuW(menu,MF_STRING,Reload,Text(L"重新加载配置",L"Reload configuration"));
        AppendMenuW(menu,MF_STRING,Folder,Text(L"打开配置目录",L"Open configuration folder"));
        AppendMenuW(menu,MF_SEPARATOR,0,nullptr);
        AppendMenuW(menu,MF_STRING,Exit,Text(L"退出",L"Exit"));
        POINT point; GetCursorPos(&point); SetForegroundWindow(window_);
        menuOpen_ = true;
        UINT action = TrackPopupMenu(menu,TPM_RETURNCMD | TPM_RIGHTBUTTON,point.x,point.y,0,window_,nullptr);
        menuOpen_ = false;
        DestroyMenu(menu); PostMessageW(window_,WM_NULL,0,0);
        switch (action) {
        case Toggle:
            hidden_ = !hidden_;
            if (hidden_) ShowWindow(window_,SW_HIDE);
            else {
                Render();
                if (!TaskbarMode()) { ShowWindow(window_,SW_SHOWNOACTIVATE); EnsureTopmost(); }
            }
            break;
        case Refresh: RequestRefresh(true); break;
        case Settings: OpenSettings(); break;
        case Reload: ReloadConfig(); break;
        case Folder: ShellExecuteW(window_,L"open",directory_.c_str(),nullptr,nullptr,SW_SHOWNORMAL); break;
        case Exit: PostMessageW(window_,WM_CLOSE,0,0); break;
        }
    }
    void PublishPreview() {
        if (!previewMap_) {
            std::wstring name = L"Local\\PinPulse.DisplayPreview." + std::to_wstring(reinterpret_cast<UINT_PTR>(window_));
            previewMap_ = CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,PreviewCapacity,name.c_str());
            if (previewMap_) previewView_ = static_cast<unsigned char*>(MapViewOfFile(previewMap_,FILE_MAP_WRITE,0,0,PreviewCapacity));
        }
        if (!previewView_) return;
        std::string json = Json{{"values",content_.previewValues},{"templates",content_.previewTemplates},{"dpi",DpiScale()}}.dump();
        auto sequence = reinterpret_cast<volatile LONG*>(previewView_);
        InterlockedIncrement(sequence);
        DWORD length = json.size() <= PreviewCapacity-8 ? static_cast<DWORD>(json.size()) : 0;
        if (length) std::memcpy(previewView_+8,json.data(),length);
        std::memcpy(previewView_+4,&length,sizeof(length));
        InterlockedIncrement(sequence);
    }
    void Render() {
        if (!window_) return;
        if (TaskbarMode()) {
            taskbarAvailable_ = TaskbarArea(taskbarArea_);
            if (!taskbarAvailable_) {
                if (IsWindowVisible(window_)) ShowWindow(window_,SW_HIDE);
                return;
            }
        }
        PublishPreview();
        using namespace Gdiplus;
        float dpi = DpiScale(), padX = 10 * dpi, padY = 4 * dpi;
        int maxWidth = WidthLimit(), maxHeight = Int(config_,"windowMaxHeight",0,0,4000);
        if (TaskbarMode()) {
            int availableWidth = taskbarArea_.right-taskbarArea_.left;
            int availableHeight = taskbarArea_.bottom-taskbarArea_.top;
            maxWidth = maxWidth > 0 ? std::min(maxWidth,availableWidth) : availableWidth;
            maxHeight = std::min(maxHeight > 0 ? maxHeight : availableHeight,availableHeight);
        }
        std::string separator = DecodeEscapes(String(config_,"itemSeparator","   "));
        bool wrap = ShouldWrapDisplay(config_,separator);
        std::wstring familyName = Wide(String(config_,"windowFontFamily",String(config_,"taskbarFontFamily","Microsoft YaHei UI")));
        FontFamily family(familyName.c_str());
        int points = Int(config_,"windowFontSize",Int(config_,"taskbarFontSize",10,6,36),6,36);
        bool bold = Bool(config_,"windowFontBold",Bool(config_,"taskbarFontBold",false));
        Font font(family.GetLastStatus() == Ok ? &family : FontFamily::GenericSansSerif(),points * dpi * 96 / 72.0f,bold ? FontStyleBold : FontStyleRegular,UnitPixel);
        std::string alignment = String(config_,"windowTextAlignment","center");
        std::wstring text = Wide(content_.text);
        Bitmap measure(1,1,PixelFormat32bppPARGB); Graphics measuring(&measure); measuring.SetTextRenderingHint(TextRenderingHintAntiAliasGridFit);
        TextLayout textLayout = MeasureDisplayText(measuring,font,text,content_.wrapItems,Wide(separator),dpi,maxWidth,maxHeight,wrap,alignment,content_.gridRows);
        text = textLayout.text;
        int width = textLayout.width;
        float textHeight = textLayout.textHeight;
        MONITORINFO monitor{sizeof(monitor)}; GetMonitorInfoW(MonitorFromWindow(window_,MONITOR_DEFAULTTONEAREST),&monitor);
        float imageWidth = 0, imageHeight = 0;
        for (const auto& image : content_.images) { imageWidth = std::max(imageWidth,static_cast<float>(image->bitmap->GetWidth())); imageHeight += image->bitmap->GetHeight(); }
        float scale = 1;
        int safeWidth = maxWidth > 0 ? maxWidth : monitor.rcWork.right-monitor.rcWork.left;
        int safeHeight = maxHeight > 0 ? maxHeight : monitor.rcWork.bottom-monitor.rcWork.top;
        if (imageWidth > 0 && imageHeight > 0) {
            scale = std::max(0.001f,std::min({1.0f,std::max(1.0f,safeWidth-padX*2)/imageWidth,std::max(1.0f,safeHeight-padY*2-textHeight-4*dpi)/imageHeight}));
            width = std::min(safeWidth,std::max(width,static_cast<int>(std::ceil(imageWidth*scale+padX*2))));
        }
        int height = std::max(static_cast<int>(28*dpi),static_cast<int>(std::ceil(textHeight+imageHeight*scale+padY*2+4*dpi)));
        if (maxHeight > 0) height = std::min(height,maxHeight);
        // Bound transient supersampling buffers for unusually long API output.
        width = std::clamp(width,1,std::max(4000,static_cast<int>(monitor.rcWork.right-monitor.rcWork.left)));
        height = std::clamp(height,1,std::max(4000,static_cast<int>(monitor.rcWork.bottom-monitor.rcWork.top)));
        if (TaskbarMode()) {
            width = std::min(width,static_cast<int>(taskbarArea_.right-taskbarArea_.left));
            height = std::min(height,static_cast<int>(taskbarArea_.bottom-taskbarArea_.top));
        }
        // Supersampling benefits text. Image-only content already uses bicubic interpolation.
        int renderScale = !text.empty() && static_cast<uint64_t>(width)*height <= 2000000 ? 3 : 1;
        Bitmap high(width*renderScale,height*renderScale,PixelFormat32bppPARGB);
        if (high.GetLastStatus() != Ok) throw std::runtime_error("Cannot allocate drawing surface");
        {
            Graphics graphics(&high); graphics.Clear(Gdiplus::Color(0,0,0,0)); graphics.ScaleTransform(static_cast<float>(renderScale),static_cast<float>(renderScale));
            graphics.SetTextRenderingHint(TextRenderingHintAntiAliasGridFit); graphics.SetInterpolationMode(InterpolationModeHighQualityBicubic);
            graphics.SetSmoothingMode(SmoothingModeHighQuality); graphics.SetPixelOffsetMode(PixelOffsetModeHighQuality);
            if (!Bool(config_,"windowBackgroundTransparent",true)) {
                SolidBrush background(Color(ParseColor(String(config_,"windowBackgroundColor","#FFFFFF"),RGB(255,255,255)))); graphics.FillRectangle(&background,0,0,width,height);
            }
            SolidBrush brush(Color(error_ ? RGB(190,30,30) : ParseColor(String(config_,"windowFontColor","#000000"),RGB(0,0,0))));
            if (!text.empty()) DrawDisplayText(graphics,font,brush,textLayout,
                RectF(padX,padY,std::max(1.0f,width-padX*2),content_.images.empty() ? height-padY*2 : textHeight),
                alignment,wrap,textLayout.naturalHeight > height || (wrap && maxHeight > 0));
            float y = padY+textHeight;
            for (const auto& image : content_.images) {
                float w = image->bitmap->GetWidth()*scale, h = image->bitmap->GetHeight()*scale;
                graphics.DrawImage(image->bitmap.get(),RectF((width-w)/2,y,w,h)); y += h;
            }
        }
        HDC screen = GetDC(nullptr); if (!screen) throw std::runtime_error("GetDC failed");
        HDC memory = CreateCompatibleDC(screen);
        BITMAPINFO info{}; info.bmiHeader.biSize = sizeof(BITMAPINFOHEADER); info.bmiHeader.biWidth = width; info.bmiHeader.biHeight = -height;
        info.bmiHeader.biPlanes = 1; info.bmiHeader.biBitCount = 32; info.bmiHeader.biCompression = BI_RGB;
        void* pixels = nullptr; HBITMAP dib = CreateDIBSection(screen,&info,DIB_RGB_COLORS,&pixels,nullptr,0);
        HGDIOBJ previous = nullptr;
        if (memory && dib) {
            Bitmap output(width,height,width*4,PixelFormat32bppPARGB,static_cast<BYTE*>(pixels));
            {
                Graphics graphics(&output); graphics.SetCompositingMode(CompositingModeSourceCopy);
                graphics.SetInterpolationMode(InterpolationModeHighQualityBicubic); graphics.SetPixelOffsetMode(PixelOffsetModeHighQuality);
                graphics.DrawImage(&high,Rect(0,0,width,height));
            }
            previous = SelectObject(memory,dib);
            RECT current; GetWindowRect(window_,&current);
            // Keep the window on-screen while allowing intentional placement over the taskbar.
            const RECT& screenBounds = monitor.rcMonitor;
            POINT position{
                std::clamp(current.left,screenBounds.left,std::max(screenBounds.left,screenBounds.right-width)),
                std::clamp(current.top,screenBounds.top,std::max(screenBounds.top,screenBounds.bottom-height))
            }, source{};
            if (TaskbarMode()) {
                bool horizontal = taskbarArea_.right-taskbarArea_.left >= taskbarArea_.bottom-taskbarArea_.top;
                position.x = horizontal ? taskbarArea_.right-width : taskbarArea_.left+(taskbarArea_.right-taskbarArea_.left-width)/2;
                position.y = horizontal ? taskbarArea_.top+(taskbarArea_.bottom-taskbarArea_.top-height)/2 : taskbarArea_.bottom-height;
                int offset = Int(config_,"taskbarPositionOffset",0,0,32000);
                if (horizontal) position.x = std::max(taskbarArea_.left,position.x-offset);
                else position.y = std::max(taskbarArea_.top,position.y-offset);
            }
            SIZE size{width,height};
            BLENDFUNCTION blend{AC_SRC_OVER,0,255,AC_SRC_ALPHA};
            if (!UpdateLayeredWindow(window_,screen,&position,&size,memory,&source,0,&blend,ULW_ALPHA)) Log(directory_,"UpdateLayeredWindow failed");
        }
        if (previous) SelectObject(memory,previous);
        if (dib) DeleteObject(dib); if (memory) DeleteDC(memory); ReleaseDC(nullptr,screen);
        EnsureTopmost();
    }
    LRESULT Message(UINT message, WPARAM wparam, LPARAM lparam) {
        if (message == taskbarCreated_ && tray_.hWnd) { EnsureTrayIcon(true); Render(); return 0; }
        if (message == configChanged_) { ReloadConfig(); return 0; }
        switch (message) {
        case CheckTaskbar:
            checkPosted_ = false;
            if (TaskbarMode()) CheckVisibility();
            return 0;
        case DataReady: { std::unique_ptr<Update> update(reinterpret_cast<Update*>(lparam)); Accept(*update); return 0; }
        case TrayEvent:
            if (lparam == WM_RBUTTONUP) Menu();
            else if (lparam == WM_LBUTTONDBLCLK) OpenSettings();
            return 0;
        case WM_NCHITTEST: return HTCAPTION;
        case WM_MOVING:
            if (TaskbarMode()) {
                RECT area{};
                if (!TaskbarArea(area)) return TRUE;
                auto rect = reinterpret_cast<RECT*>(lparam);
                int width = rect->right-rect->left, height = rect->bottom-rect->top;
                bool horizontal = area.right-area.left >= area.bottom-area.top;
                int x = horizontal ? std::clamp(rect->left,area.left,std::max(area.left,area.right-width)) : area.left+(area.right-area.left-width)/2;
                int y = horizontal ? area.top+(area.bottom-area.top-height)/2 : std::clamp(rect->top,area.top,std::max(area.top,area.bottom-height));
                *rect = RECT{x,y,x+width,y+height};
                config_["taskbarPositionOffset"] = horizontal ? area.right-x-width : area.bottom-y-height;
                return TRUE;
            }
            break;
        case WM_NCLBUTTONDBLCLK: return 0;
        case WM_MOUSEACTIVATE: return MA_NOACTIVATE;
        case WM_CONTEXTMENU: Menu(); return 0;
        case WM_DPICHANGED: {
            auto rect = reinterpret_cast<RECT*>(lparam);
            SetWindowPos(window_,nullptr,rect->left,rect->top,0,0,SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE); Render(); return 0;
        }
        case WM_EXITSIZEMOVE: Render(); SavePosition(); return 0;
        case WM_DISPLAYCHANGE: Render(); return 0;
        case WM_SETTINGCHANGE: if (wparam == SPI_SETWORKAREA) Render(); return 0;
        case WM_MOVE: if (!smoke_ && !TaskbarMode()) SetTimer(window_,PositionTimer,500,nullptr); return 0;
        case WM_TIMER:
            if (wparam == PositionTimer) { KillTimer(window_,PositionTimer); SavePosition(); }
            else if (wparam == SettingsTimer) CheckSettings();
            else if (wparam == SmokeTimer) PostMessageW(window_,WM_CLOSE,0,0);
            else if (wparam == VisibilityTimer) CheckVisibility();
            else if (wparam == TrayTimer) EnsureTrayIcon();
            return 0;
        case WM_CLOSE:
            if (!stopping_) { stopping_ = true; StopWorker(); DestroyWindow(window_); }
            return 0;
        case WM_DESTROY:
            if (taskbarObserver_ == this) TrackTaskbar(false);
            if (trayVisible_) { Shell_NotifyIconW(NIM_DELETE,&tray_); trayVisible_ = false; }
            PostQuitMessage(0); return 0;
        }
        return DefWindowProcW(window_,message,wparam,lparam);
    }
    static LRESULT CALLBACK WindowProc(HWND window,UINT message,WPARAM wparam,LPARAM lparam) {
        App* app = reinterpret_cast<App*>(GetWindowLongPtrW(window,GWLP_USERDATA));
        if (message == WM_NCCREATE) {
            app = static_cast<App*>(reinterpret_cast<CREATESTRUCTW*>(lparam)->lpCreateParams); app->window_ = window;
            SetWindowLongPtrW(window,GWLP_USERDATA,reinterpret_cast<LONG_PTR>(app));
        }
        if (!app) return DefWindowProcW(window,message,wparam,lparam);
        try { return app->Message(message,wparam,lparam); }
        catch (const std::exception& ex) { Log(app->directory_,ex.what()); return 0; }
    }
public:
    App(std::wstring directory, bool smoke) : executable_(ExePath()), directory_(std::move(directory)), configPath_(directory_+L"\\config.json"), smoke_(smoke) {
        config_ = LoadConfig(configPath_);
    }
    ~App() {
        if (worker_.joinable()) StopWorker();
        if (trayVisible_) Shell_NotifyIconW(NIM_DELETE,&tray_);
        if (settingsProcess_) CloseHandle(settingsProcess_);
        if (previewView_) UnmapViewOfFile(previewView_);
        if (previewMap_) CloseHandle(previewMap_);
        if (icon_) DestroyIcon(icon_);
    }
    int Run(HINSTANCE instance) {
        WNDCLASSEXW type{}; type.cbSize = sizeof(type); type.hInstance = instance; type.lpfnWndProc = WindowProc;
        type.lpszClassName = L"PinPulseNativeWindow"; type.hCursor = LoadCursorW(nullptr,IDC_ARROW);
        icon_ = static_cast<HICON>(LoadImageW(instance,MAKEINTRESOURCEW(1),IMAGE_ICON,0,0,LR_DEFAULTSIZE));
        if (!icon_) icon_ = CopyIcon(LoadIconW(nullptr,IDI_APPLICATION)); type.hIcon = icon_;
        if (!RegisterClassExW(&type)) throw std::runtime_error("Cannot register window");
        int x = Int(config_,"windowLeft",GetSystemMetrics(SM_CXSCREEN)/2,-32000,32000), y = Int(config_,"windowTop",GetSystemMetrics(SM_CYSCREEN)/2,-32000,32000);
        RECT position{x,y,x+80,y+28};
        if (!MonitorFromRect(&position,MONITOR_DEFAULTTONULL)) { x = GetSystemMetrics(SM_CXSCREEN)/2; y = GetSystemMetrics(SM_CYSCREEN)/2; }
        window_ = CreateWindowExW(WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST,type.lpszClassName,L"PinPulse",WS_POPUP,x,y,320,34,nullptr,nullptr,instance,this);
        if (!window_) throw std::runtime_error("Cannot create window");
        if (TaskbarMode()) TrackTaskbar(true);
        content_.text = "BTC --   ETH --"; Render();
        tray_.cbSize = sizeof(tray_); tray_.hWnd = window_; tray_.uID = 1;
        tray_.uCallbackMessage = TrayEvent; tray_.hIcon = icon_;
        wcscpy_s(tray_.szTip,L"PinPulse");
        EnsureTrayIcon();
        if (!TaskbarMode()) ShowWindow(window_,SW_SHOWNOACTIVATE);
        // The first ShowWindow can be overridden by a launcher's SW_HIDE startup flag.
        if (!smoke_ && !IsWindowVisible(window_) && (!TaskbarMode() || taskbarAvailable_)) ShowWindow(window_,SW_SHOWNOACTIVATE);
        EnsureTopmost(); SetTimer(window_,VisibilityTimer,TaskbarMode() ? 250 : 2000,nullptr);
        if (!smoke_) { try { SyncStartup(Bool(config_,"startWithWindows",false),executable_); } catch (const std::exception& ex) { Log(directory_,ex.what()); } }
        StartWorker(); RequestRefresh();
        if (smoke_) SetTimer(window_,SmokeTimer,6000,nullptr);
        MSG message; int result;
        while ((result = GetMessageW(&message,nullptr,0,0)) > 0) { TranslateMessage(&message); DispatchMessageW(&message); }
        return result == -1 ? 1 : static_cast<int>(message.wParam);
    }
};
}
int WINAPI wWinMain(HINSTANCE instance,HINSTANCE,PWSTR,int) {
    using SetDpi = BOOL(WINAPI*)(HANDLE);
    auto setDpi = reinterpret_cast<SetDpi>(GetProcAddress(GetModuleHandleW(L"user32.dll"),"SetProcessDpiAwarenessContext"));
    if (setDpi) setDpi(reinterpret_cast<HANDLE>(-4)); else SetProcessDPIAware();
    HRESULT com = CoInitializeEx(nullptr,COINIT_APARTMENTTHREADED);
    Gdiplus::GdiplusStartupInput input; ULONG_PTR gdiplus = 0;
    if (Gdiplus::GdiplusStartup(&gdiplus,&input,nullptr) != Gdiplus::Ok) return 1;
    int exitCode = 0; HANDLE mutex = nullptr;
    try {
        std::wstring executable = ExePath(), directory = executable.substr(0,executable.find_last_of(L"\\/"));
        int argc; LPWSTR* args = CommandLineToArgvW(GetCommandLineW(),&argc); bool smoke = false;
        for (int i = 1; args && i < argc; ++i) {
            if (std::wstring(args[i]) == L"--config-dir" && i + 1 < argc) directory = args[++i];
            else if (std::wstring(args[i]) == L"--smoke-test") smoke = true;
        }
        if (args) LocalFree(args);
        if (!smoke) {
            mutex = CreateMutexW(nullptr,TRUE,L"Local\\PinPulseTaskbarWindowV2");
            if (!mutex) throw std::runtime_error("Cannot create single-instance mutex");
            if (GetLastError() == ERROR_ALREADY_EXISTS) { MessageBoxW(nullptr,L"PinPulse is already running. Check the system tray.",L"PinPulse",MB_OK | MB_ICONINFORMATION); CloseHandle(mutex); mutex = nullptr; }
            else { App app(directory,smoke); exitCode = app.Run(instance); }
        } else { App app(directory,smoke); exitCode = app.Run(instance); }
    } catch (const std::exception& ex) { MessageBoxW(nullptr,Wide(ex.what()).c_str(),L"PinPulse",MB_OK | MB_ICONERROR); exitCode = 1; }
    if (mutex) CloseHandle(mutex);
    Gdiplus::GdiplusShutdown(gdiplus); if (SUCCEEDED(com)) CoUninitialize(); return exitCode;
}
