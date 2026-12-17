#pragma once
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#include <objidl.h>
#include <gdiplus.h>
#include <atomic>
#include <chrono>
#include <map>
#include <memory>
#include <mutex>
#include <string>
#include <vector>
#include <functional>
#include "vendor/json.hpp"

namespace pinpulse {
using Json = nlohmann::ordered_json;
constexpr size_t MaxResponseBytes = 10 * 1024 * 1024;
std::wstring Wide(const std::string& value);
std::string Utf8(const std::wstring& value);
std::string DecodeEscapes(std::string value);
std::string RenderJson(const std::string& response, const std::string& pattern);
void ApplyItemDefaults(Json& item);
Json DefaultConfig();
Json LoadConfig(const std::wstring& path);
void SaveConfig(const std::wstring& path, const Json& config);
int Int(const Json& object, const char* name, int fallback, int low, int high);
std::string String(const Json& object, const char* name, const std::string& fallback = "");
bool Bool(const Json& object, const char* name, bool fallback);
std::string ItemId(const Json& item, size_t index);
std::string ItemName(const Json& item, size_t index);
bool HardwareEnabled(const Json& config);
// Returns only recognized temperature sensors, in Celsius; absent sensors stay absent.
Json ParseTemperatures(const Json& tree);
std::string FormatNetworkRate(double bytesPerSecond);
bool ShouldWrapDisplay(const Json& config, const std::string& separator);
std::string RenderDisplay(const Json& config, const std::vector<std::string>& keys, const std::vector<std::string>& values,
    std::vector<std::vector<std::string>>* resolvedRows = nullptr);
std::wstring WrapDisplayText(const std::wstring& text, const std::vector<std::string>& items,
    const std::wstring& separator, float width, const std::function<float(const std::wstring&)>& measure);
struct TextCell { std::wstring text; Gdiplus::RectF bounds; bool separator = false; };
struct TextLayout {
    std::wstring text;
    int width = 0, height = 0, naturalHeight = 0;
    float textHeight = 0;
    float areaWidth = 0;
    std::vector<TextCell> cells;
};
Gdiplus::StringAlignment TextAlignment(const std::string& value);
TextLayout MeasureDisplayText(Gdiplus::Graphics& graphics, Gdiplus::Font& font, const std::wstring& text,
    const std::vector<std::string>& items, const std::wstring& separator, float dpi, int maxWidth, int maxHeight, bool wrap,
    const std::string& alignment = "center", const std::vector<std::vector<std::string>>& rows = {});
void DrawDisplayText(Gdiplus::Graphics& graphics, Gdiplus::Font& font, Gdiplus::Brush& brush, const TextLayout& layout,
    const Gdiplus::RectF& bounds, const std::string& alignment, bool wrap, bool alignTop);

class HardwareMonitor {
    struct State;
    std::unique_ptr<State> state_;
public:
    HardwareMonitor();
    ~HardwareMonitor();
    std::vector<std::string> Read(const Json& config, class HttpClient& http);
};

struct Image {
    std::unique_ptr<Gdiplus::Bitmap> bitmap;
    explicit Image(const std::vector<unsigned char>& bytes);
};
struct Content {
    std::string text;
    std::vector<std::string> wrapItems;
    std::vector<std::vector<std::string>> gridRows;
    std::map<std::string,std::string> previewValues, previewTemplates;
    std::vector<std::shared_ptr<Image>> images;
};
struct Response {
    DWORD status = 0;
    std::string type;
    std::string location;
    std::vector<unsigned char> bytes;
};
// Owns the active request so shutdown can cancel blocking network I/O.
class HttpClient {
    void* session_ = nullptr;
    void* active_ = nullptr;
    std::mutex requestMutex_;
    std::atomic<bool> stopping_{false};
    Response DownloadOnce(const Json& item, int fallbackTimeout, bool statusOnly);
public:
    HttpClient();
    ~HttpClient();
    HttpClient(const HttpClient&) = delete;
    HttpClient& operator=(const HttpClient&) = delete;
    void Stop();
    bool Stopping() const { return stopping_; }
    Response Download(const Json& item, int fallbackTimeout, bool statusOnly = false);
};
class MonitorService {
    struct State;
    std::unique_ptr<State> state_;
public:
    explicit MonitorService(std::function<void()> onCompletion = {});
    ~MonitorService();
    void Stop();
    Content Update(const Json& config, bool forceApiRefresh = false);
    std::chrono::steady_clock::time_point NextRefresh() const;
    Content Fetch(const Json& config, bool forceApiRefresh = false);
    size_t CacheSize() const;
};
}
