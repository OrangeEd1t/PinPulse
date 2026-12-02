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
int PollSeconds(const Json& config);

struct Image {
    std::unique_ptr<Gdiplus::Bitmap> bitmap;
    explicit Image(const std::vector<unsigned char>& bytes);
};
struct Content {
    std::string text;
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
    Response Download(const Json& item, int fallbackTimeout, bool statusOnly = false);
};
class MonitorService {
    struct Cache {
        Json source;
        Content content;
        std::chrono::steady_clock::time_point attempted;
    };
    std::map<std::string, Cache> cache_;
    HttpClient http_;
public:
    void Stop() { http_.Stop(); }
    Content Fetch(const Json& config);
    size_t CacheSize() const { return cache_.size(); }
private:
    Content RenderItem(Json item, int timeout, size_t index);
};
}
