#include "Core.h"
#include <winhttp.h>
#include <shlwapi.h>
#include <algorithm>
#include <cmath>
#include <cstdio>
#include <future>
#include <iomanip>
#include <locale>
#include <set>
#include <sstream>
#include <stdexcept>
#include <thread>

namespace pinpulse {
namespace {
struct Handle {
    HANDLE value;
    ~Handle() { if (value != INVALID_HANDLE_VALUE && value) CloseHandle(value); }
};
struct InternetHandle {
    HINTERNET value;
    ~InternetHandle() { if (value) WinHttpCloseHandle(value); }
};
std::runtime_error Error(const char* operation) {
    return std::runtime_error(std::string(operation) + " (" + std::to_string(GetLastError()) + ")");
}
std::string Trim(std::string value) {
    const auto start = value.find_first_not_of(" \t\r\n");
    return start == std::string::npos ? "" : value.substr(start, value.find_last_not_of(" \t\r\n") - start + 1);
}
std::string Upper(std::string value) {
    for (char& c : value) if (c >= 'a' && c <= 'z') c -= 'a' - 'A';
    return value;
}
std::string Lower(std::string value) {
    for (char& c : value) if (c >= 'A' && c <= 'Z') c += 'a' - 'A';
    return value;
}
void Replace(std::string& value, const std::string& from, const std::string& to) {
    size_t pos = 0;
    while ((pos = value.find(from, pos)) != std::string::npos) {
        value.replace(pos, from.size(), to); pos += to.size();
    }
}
const Json* Recursive(const Json& value, const std::string& key) {
    if (value.is_object()) {
        auto found = value.find(key);
        if (found != value.end()) return &*found;
    }
    if (value.is_structured()) for (const auto& child : value) {
        auto found = Recursive(child, key);
        if (found) return found;
    }
    return nullptr;
}
const Json* Evaluate(const Json& root, const std::string& path) {
    if (path.empty() || path[0] != '$') return nullptr;
    const Json* value = &root;
    size_t pos = 1;
    while (pos < path.size() && value) {
        if (path[pos] == '.') {
            bool recursive = ++pos < path.size() && path[pos] == '.';
            if (recursive) ++pos;
            size_t end = path.find_first_of(".[", pos);
            if (end == std::string::npos) end = path.size();
            std::string key = path.substr(pos, end - pos);
            pos = end;
            if (recursive) value = Recursive(*value, key);
            else if (value->is_object()) {
                auto found = value->find(key); value = found == value->end() ? nullptr : &*found;
            } else value = nullptr;
        } else if (path[pos] == '[') {
            size_t end = path.find(']', pos + 1);
            if (end == std::string::npos) return nullptr;
            std::string key = Trim(path.substr(pos + 1, end - pos - 1));
            pos = end + 1;
            if (key.size() >= 2 && (key[0] == '\'' || key[0] == '"') && key.back() == key[0])
                key = key.substr(1, key.size() - 2);
            if (value->is_object()) {
                auto found = value->find(key); value = found == value->end() ? nullptr : &*found;
            } else if (value->is_array()) {
                try {
                    size_t used = 0; long index = std::stol(key, &used);
                    if (used != key.size()) return nullptr;
                    if (index < 0) index += static_cast<long>(value->size());
                    value = index >= 0 && static_cast<size_t>(index) < value->size() ? &(*value)[index] : nullptr;
                } catch (...) { return nullptr; }
            } else value = nullptr;
        } else return nullptr;
    }
    return value;
}
std::string Format(const Json* value, const std::string& format) {
    if (!value || value->is_null()) return "--";
    if (value->is_string()) return value->get<std::string>();
    if (!value->is_number() || format.empty()) return value->dump();
    double number = value->get<double>();
    std::ostringstream out; out.imbue(std::locale::classic());
    int precision = -1, requiredDecimals = -1; bool grouping = false, percent = false, scientific = false, standardPercent = false;
    if (std::string("fFnNpPeEgGdDxX").find(format[0]) != std::string::npos) {
        if (format.size() > 1) {
            try { size_t n; precision = std::stoi(format.substr(1), &n); if (n != format.size() - 1) throw std::runtime_error("format"); }
            catch (...) { throw std::runtime_error("Invalid numeric format"); }
        } else precision = (format[0] == 'd' || format[0] == 'D' || format[0] == 'x' || format[0] == 'X') ? 0 : (format[0] == 'g' || format[0] == 'G') ? 15 : 2;
        if (format[0] == 'd' || format[0] == 'D' || format[0] == 'x' || format[0] == 'X') {
            if (!value->is_number_integer()) throw std::runtime_error("Integer format requires an integer");
            if (format[0] == 'x' || format[0] == 'X') {
                if (format[0] == 'X') out << std::uppercase;
                out << std::hex << value->get<uint64_t>();
            } else out << value->get<int64_t>();
            std::string digits = out.str(); size_t sign = !digits.empty() && digits[0] == '-' ? 1 : 0;
            if (static_cast<size_t>(std::clamp(precision,0,99)) > digits.size()-sign) digits.insert(sign,precision-(digits.size()-sign),'0');
            return digits;
        }
        grouping = format[0] == 'n' || format[0] == 'N';
        percent = format[0] == 'p' || format[0] == 'P';
        standardPercent = percent;
        scientific = format[0] == 'e' || format[0] == 'E';
        if (format[0] == 'g' || format[0] == 'G') {
            out << std::setprecision(std::clamp(precision, 1, 17)) << number; return out.str();
        }
    } else {
        auto dot = format.find('.'); precision = 0; requiredDecimals = 0;
        if (dot != std::string::npos) for (size_t i = dot+1; i < format.size() && (format[i] == '0' || format[i] == '#'); ++i) {
            ++precision; if (format[i] == '0') requiredDecimals = precision;
        }
        grouping = format.find(',') != std::string::npos;
        percent = format.find('%') != std::string::npos;
    }
    if (percent) number *= 100;
    out << (scientific ? std::scientific : std::fixed) << std::setprecision(std::clamp(precision, 0, 15)) << number;
    std::string text = out.str();
    if (scientific) {
        size_t exponent = text.find('e');
        if (exponent != std::string::npos) {
            if (format[0] == 'E') text[exponent] = 'E';
            while (text.size()-exponent-2 < 3) text.insert(exponent+2,"0");
        }
    }
    if (requiredDecimals >= 0 && precision > requiredDecimals) {
        int removable = precision-requiredDecimals;
        while (removable-- > 0 && !text.empty() && text.back() == '0') text.pop_back();
        if (!text.empty() && text.back() == '.') text.pop_back();
    }
    if (grouping) {
        auto end = text.find('.'); if (end == std::string::npos) end = text.size();
        size_t start = !text.empty() && text[0] == '-' ? 1 : 0;
        while (end > start + 3) { end -= 3; text.insert(end, ","); }
    }
    if (percent) text += standardPercent ? " %" : "%";
    return text;
}
bool ImageSignature(const std::vector<unsigned char>& bytes) {
    return bytes.size() >= 12 && ((bytes[0] == 0x89 && bytes[1] == 'P' && bytes[2] == 'N' && bytes[3] == 'G') ||
        (bytes[0] == 0xff && bytes[1] == 0xd8) || (bytes[0] == 'G' && bytes[1] == 'I' && bytes[2] == 'F') ||
        (bytes[0] == 'B' && bytes[1] == 'M'));
}
std::string QueryHeader(HINTERNET request, DWORD header) {
    DWORD bytes = 0;
    WinHttpQueryHeaders(request, header, WINHTTP_HEADER_NAME_BY_INDEX, nullptr, &bytes, WINHTTP_NO_HEADER_INDEX);
    if (!bytes || bytes > 65536) return "";
    std::wstring result(bytes / sizeof(wchar_t), L'\0');
    if (!WinHttpQueryHeaders(request, header, WINHTTP_HEADER_NAME_BY_INDEX, &result[0], &bytes, WINHTTP_NO_HEADER_INDEX)) return "";
    result.resize(bytes / sizeof(wchar_t));
    while (!result.empty() && result.back() == 0) result.pop_back();
    return Utf8(result);
}
std::string RelativeUrl(const std::string& base, const std::string& path) {
    DWORD length = 32768; std::wstring url(length, L'\0');
    if (FAILED(UrlCombineW(Wide(base).c_str(), Wide(path).c_str(), &url[0], &length, 0))) throw std::runtime_error("Invalid image URL");
    url.resize(length); return Utf8(url);
}
std::vector<unsigned char> DecodeBase64(const std::string& source) {
    if (source.size() > MaxResponseBytes * 4 / 3 + 8) throw std::runtime_error("Image exceeds 10 MB");
    std::vector<unsigned char> result; result.reserve(source.size() / 4 * 3);
    unsigned buffer = 0; int bits = 0; bool padding = false;
    for (unsigned char c : source) {
        if (c == ' ' || c == '\r' || c == '\n' || c == '\t') continue;
        if (c == '=') { padding = true; continue; }
        if (padding) throw std::runtime_error("Invalid base64");
        int n = c >= 'A' && c <= 'Z' ? c - 'A' : c >= 'a' && c <= 'z' ? c - 'a' + 26 : c >= '0' && c <= '9' ? c - '0' + 52 : c == '+' ? 62 : c == '/' ? 63 : -1;
        if (n < 0) throw std::runtime_error("Invalid base64");
        buffer = (buffer << 6) | n; bits += 6;
        if (bits >= 8) { bits -= 8; result.push_back(static_cast<unsigned char>(buffer >> bits)); }
    }
    if (result.size() > MaxResponseBytes) throw std::runtime_error("Image exceeds 10 MB");
    return result;
}
}

std::wstring Wide(const std::string& value) {
    if (value.empty()) return L"";
    int length = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, value.data(), static_cast<int>(value.size()), nullptr, 0);
    if (!length) throw std::runtime_error("Invalid UTF-8");
    std::wstring result(length, L'\0');
    MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, value.data(), static_cast<int>(value.size()), &result[0], length);
    return result;
}
std::string Utf8(const std::wstring& value) {
    if (value.empty()) return "";
    int length = WideCharToMultiByte(CP_UTF8, 0, value.data(), static_cast<int>(value.size()), nullptr, 0, nullptr, nullptr);
    std::string result(length, '\0');
    WideCharToMultiByte(CP_UTF8, 0, value.data(), static_cast<int>(value.size()), &result[0], length, nullptr, nullptr);
    return result;
}
std::string String(const Json& object, const char* name, const std::string& fallback) {
    auto it = object.find(name);
    return it != object.end() && it->is_string() ? it->get<std::string>() : fallback;
}
int Int(const Json& object, const char* name, int fallback, int low, int high) {
    auto it = object.find(name);
    try { return std::clamp(it != object.end() && it->is_number_integer() ? it->get<int>() : fallback, low, high); }
    catch (...) { return std::clamp(fallback, low, high); }
}
bool Bool(const Json& object, const char* name, bool fallback) {
    auto it = object.find(name); return it != object.end() && it->is_boolean() ? it->get<bool>() : fallback;
}
std::string DecodeEscapes(std::string value) {
    Replace(value, "\\r\\n", "\r\n"); Replace(value, "\\n", "\n"); Replace(value, "\\t", "\t"); return value;
}
std::string RenderJson(const std::string& response, const std::string& pattern) {
    if (pattern.empty()) return response;
    Json root = Json::parse(response);
    std::string result; result.reserve(pattern.size());
    for (size_t i = 0; i < pattern.size();) {
        if (pattern[i] != '$') { result += pattern[i++]; continue; }
        if (i + 1 < pattern.size() && pattern[i + 1] == '$') { result += '$'; i += 2; continue; }
        if (i + 1 < pattern.size() && pattern[i + 1] == '{') {
            size_t end = pattern.find('}', i + 2);
            if (end != std::string::npos) {
                std::string token = Trim(pattern.substr(i + 2, end - i - 2));
                size_t colon = std::string::npos; char quote = 0; int bracket = 0;
                for (size_t k = 0; k < token.size(); ++k) {
                    char c = token[k];
                    if (quote) { if (c == quote) quote = 0; }
                    else if (c == '\'' || c == '"') quote = c;
                    else if (c == '[') ++bracket;
                    else if (c == ']') --bracket;
                    else if (c == ':' && bracket == 0) { colon = k; break; }
                }
                result += Format(Evaluate(root, Trim(token.substr(0, colon))), colon == std::string::npos ? "" : Trim(token.substr(colon + 1)));
                i = end + 1; continue;
            }
        }
        size_t end = i + 1; char quote = 0; bool bracket = false;
        while (end < pattern.size()) {
            unsigned char c = pattern[end];
            if (quote) { if (c == quote) quote = 0; }
            else if (bracket) { if (c == '\'' || c == '"') quote = c; else if (c == ']') bracket = false; }
            else if (c == '[') bracket = true;
            else if (!(c == '$' || c == '.' || c == '_' || c == '-' || c >= 128 || isalnum(c))) break;
            ++end;
        }
        if (end > i + 1) { result += Format(Evaluate(root, pattern.substr(i, end - i)), ""); i = end; }
        else result += pattern[i++];
    }
    return result;
}
std::string ItemName(const Json& item, size_t index) {
    std::string name = String(item,"name"); if (name.empty()) name = String(item,"id");
    return name.empty() ? "Item " + std::to_string(index+1) : name;
}
std::string ItemId(const Json& item, size_t index) {
    std::string id = String(item, "id");
    if (id.empty()) id = String(item, "name");
    return Lower(id.empty() ? "item-" + std::to_string(index) : id);
}
void ApplyItemDefaults(Json& item) {
    std::string type = Lower(String(item, "type", "customApi"));
    if (type == "coin") {
        static const std::map<std::string, std::string> coins = {{"BTC","1"},{"ETH","1027"},{"SOL","11733"},{"XRP","52"},{"DOGE","74"},{"ADA","2010"},{"BNB","1839"},{"TRX","1958"},{"DOT","11517"}};
        std::string symbol = Upper(Trim(String(item, "symbol", String(item, "name", "BTC")))); if (symbol.empty()) symbol = "BTC";
        std::string quote = Upper(Trim(String(item, "quoteCurrency", "USD"))); if (quote.empty()) quote = "USD";
        item["symbol"] = symbol; item["quoteCurrency"] = quote;
        if (String(item, "name").empty()) item["name"] = symbol;
        if (String(item, "id").empty()) item["id"] = Lower(symbol);
        auto coin = coins.find(symbol);
        if (coin != coins.end()) {
            item["url"] = "https://api.alternative.me/v2/ticker/?convert=" + quote + "&limit=10"; item["method"] = "GET";
            std::string prefix = "$.data." + coin->second + ".quotes." + quote;
            item["template"] = symbol + " ${" + prefix + ".price:0.00} (${" + prefix + ".percentage_change_24h:0.00}%)";
        }
    } else if (type == "exchangerate") {
        std::string base = Upper(Trim(String(item,"baseCurrency","USD"))), quote = Upper(Trim(String(item,"quoteCurrency","CNY")));
        if (base.empty()) base = "USD"; if (quote.empty()) quote = "CNY";
        item["baseCurrency"] = base; item["quoteCurrency"] = quote;
        if (String(item,"name").empty()) item["name"] = base + "/" + quote;
        if (String(item,"id").empty()) item["id"] = Lower(base + "-" + quote);
        item["url"] = "https://open.er-api.com/v6/latest/" + base; item["method"] = "GET";
        item["template"] = base + "/" + quote + " ${$.rates." + quote + ":0.0000}";
    } else if (type == "httpstatus") {
        if (String(item,"name").empty()) item["name"] = "Website";
        item["method"] = "GET"; item["template"] = "";
    }
}
Json DefaultConfig() {
    return Json{{"language", "zh-CN"},{"windowDisplayMode","floating"},{"refreshSeconds",300},{"requestTimeoutSeconds",10},{"displayTemplate","{items}"},{"itemSeparator","   "},{"startWithWindows",false},
        {"items",Json::array({Json{{"type","coin"},{"symbol","BTC"},{"id","btc"},{"enabled",true}},Json{{"type","coin"},{"symbol","ETH"},{"id","eth"},{"enabled",true}}})}};
}
Json LoadConfig(const std::wstring& path) {
    Handle file{CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, 0, nullptr)};
    if (file.value == INVALID_HANDLE_VALUE) {
        if (GetLastError() == ERROR_FILE_NOT_FOUND) { auto config = DefaultConfig(); SaveConfig(path, config); return config; }
        throw Error("Open config");
    }
    LARGE_INTEGER size{};
    if (!GetFileSizeEx(file.value, &size) || size.QuadPart < 0 || size.QuadPart > MaxResponseBytes) throw std::runtime_error("Config exceeds 10 MB");
    std::string bytes(static_cast<size_t>(size.QuadPart), '\0'); DWORD read = 0;
    if (!ReadFile(file.value, bytes.data(), static_cast<DWORD>(bytes.size()), &read, nullptr) || read != bytes.size()) throw Error("Read config");
    Json config = Json::parse(bytes);
    if (!config.is_object()) throw std::runtime_error("Config must be a JSON object");
    if (!config.contains("items") || !config["items"].is_array()) {
        if (config.contains("apiItems") && config["apiItems"].is_array() && !config["apiItems"].empty()) config["items"] = config["apiItems"];
        else if (config.contains("symbols") && config["symbols"].is_array()) {
            config["items"] = Json::array();
            for (auto& symbol : config["symbols"]) if (symbol.is_string()) config["items"].push_back(Json{{"type","coin"},{"symbol",symbol},{"quoteCurrency",String(config,"currency","USD")}});
        } else config["items"] = DefaultConfig()["items"];
    }
    for (auto& item : config["items"]) if (item.is_object() && !item.contains("template") && item.contains("jsonPath")) item["template"] = item["jsonPath"];
    return config;
}
void SaveConfig(const std::wstring& path, const Json& config) {
    // Replace atomically; a failed write never truncates the user's previous config.
    const std::wstring temp = path + L".tmp-" + std::to_wstring(GetCurrentProcessId());
    std::string bytes = config.dump(2) + "\n";
    try {
        {
            Handle file{CreateFileW(temp.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr)};
            if (file.value == INVALID_HANDLE_VALUE) throw Error("Create config");
            DWORD written;
            if (!WriteFile(file.value, bytes.data(), static_cast<DWORD>(bytes.size()), &written, nullptr) || written != bytes.size() || !FlushFileBuffers(file.value)) throw Error("Write config");
        }
        if (!MoveFileExW(temp.c_str(), path.c_str(), MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH)) throw Error("Replace config");
    } catch (...) { DeleteFileW(temp.c_str()); throw; }
}
Image::Image(const std::vector<unsigned char>& bytes) {
    IStream* stream = SHCreateMemStream(bytes.data(), static_cast<UINT>(bytes.size()));
    if (!stream) throw std::runtime_error("Cannot create image stream");
    std::unique_ptr<IStream, void(*)(IStream*)> owner(stream, [](IStream* p){ p->Release(); });
    std::unique_ptr<Gdiplus::Bitmap> source(Gdiplus::Bitmap::FromStream(stream));
    if (!source || source->GetLastStatus() != Gdiplus::Ok || !source->GetWidth() || !source->GetHeight() ||
        static_cast<uint64_t>(source->GetWidth()) * source->GetHeight() > 20000000) throw std::runtime_error("Invalid image or image exceeds 20 million pixels");
    bitmap.reset(source->Clone(0, 0, source->GetWidth(), source->GetHeight(), PixelFormat32bppPARGB));
    if (!bitmap || bitmap->GetLastStatus() != Gdiplus::Ok) throw std::runtime_error("Cannot decode image");
}
HttpClient::HttpClient() {
    session_ = WinHttpOpen(L"PinPulse/0.2", WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY, WINHTTP_NO_PROXY_NAME, WINHTTP_NO_PROXY_BYPASS, 0);
    if (!session_) throw Error("WinHttpOpen");
}
HttpClient::~HttpClient() { Stop(); if (session_) WinHttpCloseHandle(session_); }
void HttpClient::Stop() {
    stopping_ = true;
    std::lock_guard<std::mutex> lock(requestMutex_);
    if (active_) { WinHttpCloseHandle(active_); active_ = nullptr; }
}
Response HttpClient::Download(const Json& original, int fallbackTimeout, bool statusOnly) {
    Json item = original;
    for (int redirects = 0; redirects <= 5; ++redirects) {
        Response response = DownloadOnce(item, fallbackTimeout, statusOnly);
        if (response.status != 301 && response.status != 302 && response.status != 303 && response.status != 307 && response.status != 308) return response;
        if (response.location.empty() || redirects == 5) throw std::runtime_error("Invalid redirect or too many redirects");
        std::string previous = String(item,"url"), next = RelativeUrl(previous,response.location);
        auto origin = [](const std::string& url) {
            auto scheme = url.find("://"); if (scheme == std::string::npos) return std::string();
            return Lower(url.substr(0,url.find_first_of("/?#",scheme+3)));
        };
        if (Lower(previous).rfind("https://",0) == 0 && Lower(next).rfind("https://",0) != 0) throw std::runtime_error("HTTPS redirect downgrade refused");
        if (origin(previous) != origin(next) && item.contains("headers") && item["headers"].is_object()) {
            // Custom API credentials must never leak to a different origin.
            item.erase("headers");
        }
        if (response.status == 303 || ((response.status == 301 || response.status == 302) && Upper(String(item,"method","GET")) == "POST")) {
            item["method"] = "GET"; item.erase("body");
        }
        item["url"] = next;
    }
    throw std::runtime_error("Too many redirects");
}
Response HttpClient::DownloadOnce(const Json& item, int fallbackTimeout, bool statusOnly) {
    if (stopping_) throw std::runtime_error("Stopping");
    std::wstring url = Wide(String(item,"url")); URL_COMPONENTS parts{}; parts.dwStructSize = sizeof(parts);
    parts.dwSchemeLength = parts.dwHostNameLength = parts.dwUrlPathLength = parts.dwExtraInfoLength = static_cast<DWORD>(-1);
    if (!WinHttpCrackUrl(url.c_str(), 0, 0, &parts) || (parts.nScheme != INTERNET_SCHEME_HTTP && parts.nScheme != INTERNET_SCHEME_HTTPS) || parts.dwUserNameLength || parts.dwPasswordLength) throw std::runtime_error("URL must use HTTP or HTTPS");
    std::wstring host(parts.lpszHostName, parts.dwHostNameLength);
    InternetHandle connection{WinHttpConnect(session_, host.c_str(), parts.nPort, 0)};
    if (!connection.value) throw Error("WinHttpConnect");
    std::wstring path(parts.lpszUrlPath, parts.dwUrlPathLength); if (path.empty()) path = L"/";
    if (parts.dwExtraInfoLength) path.append(parts.lpszExtraInfo, parts.dwExtraInfoLength);
    auto fragment = path.find(L'#'); if (fragment != std::wstring::npos) path.resize(fragment);
    std::wstring method = Wide(Upper(String(item,"method","GET")));
    HINTERNET request = WinHttpOpenRequest(connection.value, method.c_str(), path.c_str(), nullptr, WINHTTP_NO_REFERER, WINHTTP_DEFAULT_ACCEPT_TYPES, parts.nScheme == INTERNET_SCHEME_HTTPS ? WINHTTP_FLAG_SECURE : 0);
    if (!request) throw Error("WinHttpOpenRequest");
    {
        std::lock_guard<std::mutex> lock(requestMutex_);
        if (stopping_) { WinHttpCloseHandle(request); throw std::runtime_error("Stopping"); }
        active_ = request;
    }
    auto close = [this, request](void*) {
        std::lock_guard<std::mutex> lock(requestMutex_);
        if (active_ == request) { active_ = nullptr; WinHttpCloseHandle(request); }
    };
    std::unique_ptr<void, decltype(close)> requestOwner(request, close);
    int timeout = Int(item,"timeoutSeconds",0,0,120); if (!timeout) timeout = fallbackTimeout;
    timeout = std::clamp(timeout, 1, 120) * 1000;
    WinHttpSetTimeouts(request, timeout, timeout, timeout, timeout);
    // Refuse HTTPS downgrades and automatic credential forwarding across redirects.
    DWORD policy = WINHTTP_OPTION_REDIRECT_POLICY_NEVER;
    WinHttpSetOption(request, WINHTTP_OPTION_REDIRECT_POLICY, &policy, sizeof(policy));
    if (item.contains("headers") && item["headers"].is_object()) for (auto header = item["headers"].begin(); header != item["headers"].end(); ++header) {
        if (!header.value().is_string()) continue;
        std::string value = header.value().get<std::string>();
        if (header.key().find_first_of("\r\n:") != std::string::npos || value.find_first_of("\r\n") != std::string::npos) throw std::runtime_error("Invalid HTTP header");
        std::wstring line = Wide(header.key() + ": " + value);
        if (!WinHttpAddRequestHeaders(request, line.c_str(), static_cast<DWORD>(-1), WINHTTP_ADDREQ_FLAG_ADD | WINHTTP_ADDREQ_FLAG_REPLACE)) throw Error("Add HTTP header");
    }
    std::string body = method != L"GET" && method != L"HEAD" ? String(item,"body") : "";
    if (body.size() > MaxResponseBytes) throw std::runtime_error("Request body exceeds 10 MB");
    if (!body.empty() && (!item.contains("headers") || !item["headers"].contains("Content-Type")))
        WinHttpAddRequestHeaders(request, L"Content-Type: application/json", static_cast<DWORD>(-1), WINHTTP_ADDREQ_FLAG_ADD_IF_NEW);
    if (!WinHttpSendRequest(request, WINHTTP_NO_ADDITIONAL_HEADERS, 0, body.empty() ? WINHTTP_NO_REQUEST_DATA : &body[0], static_cast<DWORD>(body.size()), static_cast<DWORD>(body.size()), 0) || !WinHttpReceiveResponse(request, nullptr)) throw Error("HTTP request");
    Response response; DWORD size = sizeof(response.status);
    if (!WinHttpQueryHeaders(request, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER, WINHTTP_HEADER_NAME_BY_INDEX, &response.status, &size, WINHTTP_NO_HEADER_INDEX)) throw Error("HTTP status");
    response.location = QueryHeader(request, WINHTTP_QUERY_LOCATION);
    response.type = QueryHeader(request, WINHTTP_QUERY_CONTENT_TYPE);
    if (!statusOnly && response.status < 300) {
        std::string length = QueryHeader(request, WINHTTP_QUERY_CONTENT_LENGTH);
        if (!length.empty()) { try { if (std::stoull(length) > MaxResponseBytes) throw std::runtime_error("Response exceeds 10 MB"); } catch (const std::invalid_argument&) {} }
        unsigned char buffer[8192]; DWORD read;
        const auto started = std::chrono::steady_clock::now();
        do {
            if (stopping_) throw std::runtime_error("Stopping");
            if (!WinHttpReadData(request, buffer, sizeof(buffer), &read)) throw Error("Read HTTP response");
            if (response.bytes.size() + read > MaxResponseBytes) throw std::runtime_error("Response exceeds 10 MB");
            // Cap geometric growth at the response limit (10 MiB must not reserve 16 MiB).
            const size_t required = response.bytes.size() + read;
            if (required > response.bytes.capacity())
                response.bytes.reserve(std::min(MaxResponseBytes, std::max(required, response.bytes.capacity() * 2)));
            response.bytes.insert(response.bytes.end(), buffer, buffer + read);
            if (std::chrono::steady_clock::now() - started > std::chrono::milliseconds(timeout)) throw std::runtime_error("Response timeout");
        } while (read);
    }
    return response;
}
static Content RenderItem(HttpClient& http, const Json& item, int timeout, size_t index) {
    Content result;
    if (Lower(String(item,"type")) == "httpstatus") {
        auto started = std::chrono::steady_clock::now();
        try {
            auto response = http.Download(item, timeout, true);
            auto ms = std::chrono::duration_cast<std::chrono::milliseconds>(std::chrono::steady_clock::now() - started).count();
            result.text = ItemName(item,index) + (response.status < 400 ? " OK " + std::to_string(ms) + "ms" : " ERR " + std::to_string(response.status));
        } catch (...) { result.text = ItemName(item,index) + " ERR"; }
        return result;
    }
    Response response = http.Download(item, timeout);
    if (response.status >= 400) throw std::runtime_error("HTTP " + std::to_string(response.status));
    if (Lower(response.type).rfind("image/",0) == 0 || ImageSignature(response.bytes)) {
        result.images.push_back(std::make_shared<Image>(response.bytes)); return result;
    }
    std::string raw(response.bytes.begin(),response.bytes.end());
    if (raw.size() >= 3 && raw.compare(0,3,"\xef\xbb\xbf") == 0) raw.erase(0,3);
    else if (response.bytes.size() >= 2 && ((response.bytes[0] == 0xff && response.bytes[1] == 0xfe) || (response.bytes[0] == 0xfe && response.bytes[1] == 0xff))) {
        if (response.bytes.size() % 2) throw std::runtime_error("Invalid UTF-16 response");
        std::wstring decoded; decoded.reserve(response.bytes.size()/2-1);
        bool little = response.bytes[0] == 0xff;
        for (size_t i = 2; i < response.bytes.size(); i += 2)
            decoded += static_cast<wchar_t>(little ? response.bytes[i] | (response.bytes[i+1] << 8) : (response.bytes[i] << 8) | response.bytes[i+1]);
        raw = Utf8(decoded);
    }
    // The decoded text owns the response now; release the download buffer before JSON parsing.
    std::vector<unsigned char>().swap(response.bytes);
    result.text = RenderJson(raw, DecodeEscapes(String(item,"template",String(item,"jsonPath"))));
    Wide(result.text); // Validate text before handing it to the window thread.
    size_t pos = 0;
    while ((pos = result.text.find("![",pos)) != std::string::npos) {
        size_t middle = result.text.find("](",pos+2); if (middle == std::string::npos) break;
        size_t end = result.text.find(')',middle+2); if (end == std::string::npos) break;
        std::string source = result.text.substr(middle+2,end-middle-2);
        std::vector<unsigned char> bytes;
        if (source.rfind("data:image/",0) == 0) {
            size_t comma = source.find(',');
            if (comma == std::string::npos || source.substr(0,comma).find(";base64") == std::string::npos) throw std::runtime_error("Invalid image data URI");
            bytes = DecodeBase64(source.substr(comma+1));
        } else {
            // Do not forward API authorization headers to image hosts.
            Json image{{"url",RelativeUrl(String(item,"url"),source)},{"timeoutSeconds",Int(item,"timeoutSeconds",0,0,120)}};
            auto downloaded = http.Download(image, timeout);
            if (downloaded.status >= 400) throw std::runtime_error("Image request failed");
            bytes = std::move(downloaded.bytes);
        }
        result.images.push_back(std::make_shared<Image>(bytes));
        result.text.erase(pos,end-pos+1);
    }
    return result;
}
std::wstring WrapDisplayText(const std::wstring& text, const std::vector<std::string>& items,
    const std::wstring& separator, float width, const std::function<float(const std::wstring&)>& measure) {
    if (items.empty() || width <= 0) return text;
    std::vector<std::wstring> groups;
    for (const auto& item : items) if (!item.empty() && item.find_first_of("\r\n") == std::string::npos) groups.push_back(Wide(item));
    std::wstring output, line;
    for (size_t pos = 0; pos < text.size();) {
        const std::wstring* item = nullptr;
        for (const auto& value : groups)
            if ((!item || value.size() > item->size()) && text.compare(pos,value.size(),value) == 0) item = &value;
        if (!item) {
            wchar_t ch = text[pos++]; output += ch;
            if (ch == L'\r' || ch == L'\n') line.clear(); else line += ch;
            continue;
        }
        if (line.find_first_not_of(L" \t") != std::wstring::npos && measure(line+*item) > width) {
            if (!separator.empty() && separator.find(L'\n') == std::wstring::npos && line.size() >= separator.size() &&
                line.compare(line.size()-separator.size(),separator.size(),separator) == 0) output.resize(output.size()-separator.size());
            output += L'\n'; line.clear();
        }
        output += *item; line += *item; pos += item->size();
    }
    return output;
}

Gdiplus::StringAlignment TextAlignment(const std::string& value) {
    auto alignment = Lower(Trim(value));
    return alignment == "left" ? Gdiplus::StringAlignmentNear : alignment == "right" ? Gdiplus::StringAlignmentFar : Gdiplus::StringAlignmentCenter;
}
float AlignmentFactor(const std::string& value) {
    auto alignment = TextAlignment(value);
    return alignment == Gdiplus::StringAlignmentNear ? 0 : alignment == Gdiplus::StringAlignmentFar ? 1 : .5f;
}
TextLayout MeasureDisplayGrid(Gdiplus::Graphics& graphics, Gdiplus::Font& font, const std::wstring& text,
    const std::wstring& separator, float dpi, int maxWidth, int maxHeight, bool wrap, const std::string& alignment,
    const std::vector<std::vector<std::string>>& rows) {
    using namespace Gdiplus;
    TextLayout result; result.text = text;
    size_t columns = 0; for (const auto& row : rows) columns = std::max(columns,row.size());
    std::vector<float> widths(columns);
    StringFormat single(StringFormat::GenericTypographic());
    single.SetFormatFlags(StringFormatFlagsNoWrap | StringFormatFlagsMeasureTrailingSpaces);
    single.SetAlignment(StringAlignmentNear);
    StringFormat format(StringFormat::GenericTypographic());
    format.SetFormatFlags(wrap ? 0 : StringFormatFlagsNoWrap);
    format.SetTrimming(wrap ? StringTrimmingNone : StringTrimmingEllipsisCharacter);
    format.SetAlignment(TextAlignment(alignment)); format.SetLineAlignment(StringAlignmentCenter);
    RectF measured;
    for (const auto& row : rows) for (size_t c = 0; c < row.size(); ++c) {
        auto value = Wide(row[c]);
        graphics.MeasureString(value.c_str(),static_cast<int>(value.size()),&font,PointF(0,0),&single,&measured);
        widths[c] = std::max(widths[c],std::ceil(measured.Width));
    }
    float gap = 0;
    if (!separator.empty()) {
        graphics.MeasureString(separator.c_str(),static_cast<int>(separator.size()),&font,PointF(0,0),&single,&measured);
        gap = std::ceil(measured.Width);
    }
    float naturalWidth = columns ? (columns-1)*gap : 0;
    for (float width : widths) naturalWidth += width;
    result.width = std::max(static_cast<int>(80*dpi),static_cast<int>(std::ceil(naturalWidth + 28*dpi)));
    if (maxWidth > 0) result.width = std::min(result.width,maxWidth);
    result.areaWidth = std::max(1.0f,result.width-20*dpi);
    if (wrap) for (auto& width : widths) width = std::min(width,result.areaWidth);
    std::vector<size_t> starts{0}; size_t groupStart = 0; float groupWidth = 0;
    for (size_t c = 0; c < columns; ++c) {
        if (wrap && c > groupStart && groupWidth+gap+widths[c] > result.areaWidth) {
            starts.push_back(c); groupStart = c; groupWidth = 0;
        }
        groupWidth += (c > groupStart ? gap : 0)+widths[c];
    }
    starts.push_back(columns);
    float y = 0;
    for (const auto& row : rows) for (size_t group = 0; group+1 < starts.size(); ++group) {
        size_t start = starts[group], end = starts[group+1];
        if (start >= row.size()) continue;
        float height = 0, span = 0;
        for (size_t c = start; c < end; ++c) {
            span += (c > start ? gap : 0)+widths[c];
            if (c < row.size()) {
                auto value = Wide(row[c]);
                graphics.MeasureString(value.c_str(),static_cast<int>(value.size()),&font,RectF(0,0,std::max(1.0f,widths[c]),10000),&format,&measured);
                height = std::max(height,std::ceil(measured.Height));
            }
        }
        float x = std::max(0.0f,result.areaWidth-span)*AlignmentFactor(alignment);
        for (size_t c = start; c < end && c < row.size(); ++c) {
            result.cells.push_back({Wide(row[c]),RectF(x,y,widths[c],height),false}); x += widths[c];
            if (c+1 < end && c+1 < row.size()) {
                if (gap > 0) result.cells.push_back({separator,RectF(x,y,gap,height),true});
                x += gap;
            }
        }
        y += height;
    }
    result.textHeight = y;
    result.naturalHeight = std::max(static_cast<int>(28*dpi),static_cast<int>(std::ceil(y+12*dpi)));
    result.height = maxHeight > 0 ? std::min(result.naturalHeight,maxHeight) : result.naturalHeight;
    return result;
}
TextLayout MeasureDisplayText(Gdiplus::Graphics& graphics, Gdiplus::Font& font, const std::wstring& text,
    const std::vector<std::string>& items, const std::wstring& separator, float dpi, int maxWidth, int maxHeight, bool wrap,
    const std::string& alignment, const std::vector<std::vector<std::string>>& rows) {
    using namespace Gdiplus;
    if (!rows.empty() && separator.find_first_of(L"\r\n") == std::wstring::npos)
        return MeasureDisplayGrid(graphics,font,text,separator,dpi,maxWidth,maxHeight,wrap,alignment,rows);
    StringFormat single(StringFormat::GenericTypographic());
    single.SetAlignment(TextAlignment(alignment)); single.SetLineAlignment(StringAlignmentCenter);
    single.SetFormatFlags(StringFormatFlagsNoWrap);
    single.SetTrimming(StringTrimmingEllipsisCharacter);
    StringFormat format(&single);
    format.SetFormatFlags(wrap ? 0 : StringFormatFlagsNoWrap);
    format.SetTrimming(wrap ? StringTrimmingNone : StringTrimmingEllipsisCharacter);
    RectF bounds;
    graphics.MeasureString(text.c_str(),static_cast<int>(text.size()),&font,PointF(0,0),&single,&bounds);
    TextLayout result;
    result.width = std::max(static_cast<int>(80*dpi),static_cast<int>(std::ceil(bounds.Width + 28*dpi)));
    if (maxWidth > 0) result.width = std::min(result.width,maxWidth);
    float available = std::max(1.0f,result.width - 20*dpi);
    result.areaWidth = available;
    result.text = wrap ? WrapDisplayText(text,items,separator,available,[&](const std::wstring& value) {
        RectF measured;
        graphics.MeasureString(value.c_str(),static_cast<int>(value.size()),&font,PointF(0,0),&single,&measured);
        return measured.Width;
    }) : text;
    if (wrap) graphics.MeasureString(result.text.c_str(),static_cast<int>(result.text.size()),&font,RectF(0,0,available,10000),&format,&bounds);
    result.textHeight = text.empty() ? 0 : std::ceil(bounds.Height);
    result.naturalHeight = std::max(static_cast<int>(28*dpi),static_cast<int>(std::ceil(result.textHeight+12*dpi)));
    result.height = maxHeight > 0 ? std::min(result.naturalHeight,maxHeight) : result.naturalHeight;
    return result;
}

void DrawDisplayText(Gdiplus::Graphics& graphics, Gdiplus::Font& font, Gdiplus::Brush& brush, const TextLayout& layout,
    const Gdiplus::RectF& bounds, const std::string& alignment, bool wrap, bool alignTop) {
    using namespace Gdiplus;
    StringFormat format(StringFormat::GenericTypographic());
    format.SetFormatFlags(wrap ? 0 : StringFormatFlagsNoWrap);
    format.SetTrimming(wrap ? StringTrimmingNone : StringTrimmingEllipsisCharacter);
    format.SetAlignment(TextAlignment(alignment)); format.SetLineAlignment(alignTop ? StringAlignmentNear : StringAlignmentCenter);
    if (layout.cells.empty()) {
        graphics.DrawString(layout.text.c_str(),static_cast<int>(layout.text.size()),&font,bounds,&format,&brush); return;
    }
    auto state = graphics.Save(); graphics.SetClip(bounds,CombineModeIntersect);
    float x = bounds.X + (bounds.Width-layout.areaWidth)*AlignmentFactor(alignment);
    float y = bounds.Y + (alignTop ? 0 : (bounds.Height-layout.textHeight)/2);
    format.SetLineAlignment(StringAlignmentNear);
    for (const auto& cell : layout.cells) {
        format.SetAlignment(cell.separator ? StringAlignmentNear : TextAlignment(alignment));
        RectF rect = cell.bounds; rect.X += x; rect.Y += y;
        graphics.DrawString(cell.text.c_str(),static_cast<int>(cell.text.size()),&font,rect,&format,&brush);
    }
    graphics.Restore(state);
}

bool IsDisplayFieldExcluded(const Json& config, const std::string& key) {
    if (!config.contains("displayExcludedFields") || !config["displayExcludedFields"].is_array()) return false;
    const auto normalized = Lower(key);
    for (const auto& field : config["displayExcludedFields"])
        if (field.is_string() && Lower(field.get<std::string>()) == normalized) return true;
    return false;
}
bool HasDisplayRows(const Json& config) {
    auto rows = config.find("displayRows");
    return rows != config.end() && rows->is_array() && !rows->empty();
}
bool ShouldWrapDisplay(const Json& config, const std::string& separator) {
    return Bool(config,"windowTextWrap",Bool(config,"taskbarTextWrap",true)) &&
        (HasDisplayRows(config) || separator == "\n" || separator == "\r\n");
}
std::string RenderDisplay(const Json& config, const std::vector<std::string>& allKeys, const std::vector<std::string>& allParts,
    std::vector<std::vector<std::string>>* resolvedRows) {
    if (resolvedRows) resolvedRows->clear();
    auto outerTemplate = String(config,"displayTemplate","{items}");
    bool captureRows = resolvedRows && DecodeEscapes(outerTemplate.empty() ? "{items}" : outerTemplate) == "{items}";
    std::vector<std::string> keys, parts;
    for (size_t i = 0; i < allKeys.size(); ++i) if (!IsDisplayFieldExcluded(config,allKeys[i])) {
        keys.push_back(allKeys[i]); parts.push_back(allParts[i]);
    }
    std::string separator = DecodeEscapes(String(config,"itemSeparator","   "));
    auto join = [](const std::vector<std::string>& values, const std::string& sep) {
        std::string text;
        for (size_t i = 0; i < values.size(); ++i) { if (i) text += sep; text += values[i]; }
        return text;
    };
    SYSTEMTIME time; GetLocalTime(&time); char date[32], clock[32];
    std::snprintf(date,sizeof(date),"%04d-%02d-%02d",time.wYear,time.wMonth,time.wDay);
    std::snprintf(clock,sizeof(clock),"%02d:%02d:%02d",time.wHour,time.wMinute,time.wSecond);
    std::string joined = join(parts,separator);
    if (HasDisplayRows(config)) {
        std::map<std::string,std::string> fields{{"date",date},{"time",clock},{"count",std::to_string(parts.size())}};
        for (size_t i = 0; i < keys.size(); ++i) fields[Lower(keys[i])] = parts[i];
        std::set<std::string> used; std::vector<std::string> lines;
        for (const auto& row : config["displayRows"]) {
            if (!row.is_array()) continue;
            std::vector<std::string> line;
            for (const auto& field : row) if (field.is_string()) {
                auto key = Lower(field.get<std::string>()); auto found = fields.find(key);
                if (found != fields.end() && used.insert(key).second && !found->second.empty()) line.push_back(found->second);
            }
            if (!line.empty()) {
                lines.push_back(join(line,separator));
                if (captureRows) resolvedRows->push_back(line);
            }
        }
        std::vector<std::string> remaining;
        for (size_t i = 0; i < keys.size(); ++i) if (used.insert(Lower(keys[i])).second && !parts[i].empty()) remaining.push_back(parts[i]);
        if (!remaining.empty()) {
            lines.push_back(join(remaining,separator));
            if (captureRows) resolvedRows->push_back(remaining);
        }
        joined = join(lines,"\n");
    }
    std::string text = DecodeEscapes(String(config,"displayTemplate","{items}")); if (text.empty()) text = "{items}";
    const std::map<std::string,std::string> tokens{{"{items}",joined},{"{count}",std::to_string(parts.size())},{"{date}",date},{"{time}",clock}};
    for (size_t pos = 0; pos < text.size();) {
        bool replaced = false;
        for (const auto& token : tokens) if (text.compare(pos,token.first.size(),token.first) == 0) {
            text.replace(pos,token.first.size(),token.second); pos += token.second.size(); replaced = true; break;
        }
        if (!replaced) ++pos;
    }
    return text;
}

namespace {
using RefreshClock = std::chrono::steady_clock;
using RefreshTime = RefreshClock::time_point;

template<class Result>
class RefreshJob {
    std::unique_ptr<HttpClient> http_;
    std::thread worker_;
    std::future<Result> pending_;

public:
    const Json source;
    RefreshTime attempted = RefreshTime::min();
    Result result;
    bool refreshAgain = false;

    explicit RefreshJob(Json source, Result initial = {})
        : source(std::move(source)), result(std::move(initial)) {}
    ~RefreshJob() { Cancel(); if (worker_.joinable()) worker_.join(); }

    void Cancel() { if (http_) http_->Stop(); }
    bool Running() const { return pending_.valid(); }
    RefreshTime Due(std::chrono::seconds interval) const {
        if (Running()) return RefreshTime::max();
        if (refreshAgain || attempted == RefreshTime::min()) return RefreshTime::min();
        return attempted + interval;
    }

    void Collect(bool wait = false) {
        if (!Running() || (!wait && pending_.wait_for(std::chrono::seconds(0)) != std::future_status::ready)) return;
        worker_.join();
        try { result = pending_.get(); }
        catch (...) {} // Retain the last successful reading.
    }

    template<class Work>
    void Start(RefreshTime now, const std::function<void()>& wake, Work work) {
        attempted = now;
        refreshAgain = false;
        try {
            if (!http_) http_ = std::make_unique<HttpClient>();
            std::packaged_task<Result()> task([http = http_.get(), work = std::move(work)] { return work(*http); });
            auto pending = task.get_future();
            worker_ = std::thread([task = std::move(task), wake]() mutable {
                const HRESULT com = CoInitializeEx(nullptr,COINIT_MULTITHREADED);
                task();
                if (SUCCEEDED(com)) CoUninitialize();
                if (wake) wake();
            });
            pending_ = std::move(pending);
        } catch (const std::runtime_error&) {} // Try again on the next scheduled refresh.
    }
};

template<class Job>
void Retire(std::unique_ptr<Job> job, std::vector<std::unique_ptr<Job>>& retired) {
    if (!job || !job->Running()) return;
    job->Cancel();
    retired.push_back(std::move(job));
}

template<class Job>
void Reap(std::vector<std::unique_ptr<Job>>& retired) {
    retired.erase(std::remove_if(retired.begin(),retired.end(),[](auto& job) {
        job->Collect();
        return !job->Running();
    }),retired.end());
}

using ApiJob = RefreshJob<Content>;
struct HardwareJob : RefreshJob<std::vector<std::string>> {
    // The sampling state is only accessed by the hardware job, and outlives that job's thread.
    std::shared_ptr<HardwareMonitor> monitor = std::make_shared<HardwareMonitor>();
    using RefreshJob::RefreshJob;
};
}

struct MonitorService::State {
    explicit State(std::function<void()> wake) : wake(std::move(wake)) {}

    std::function<void()> wake;
    RefreshTime next = RefreshTime::max();
    using CacheKey = std::pair<std::string,size_t>;
    std::map<CacheKey,std::unique_ptr<ApiJob>> items;
    std::vector<std::unique_ptr<ApiJob>> retiredItems;
    std::unique_ptr<HardwareJob> hardware;
    std::vector<std::unique_ptr<HardwareJob>> retiredHardware;

    Content Refresh(const Json& config, bool forceApiRefresh, bool wait) {
        Reap(retiredItems);
        Reap(retiredHardware);
        next = RefreshTime::max();
        const auto now = RefreshClock::now();

        Json hardwareConfig;
        if (HardwareEnabled(config))
            hardwareConfig = Json{{"hardware",config["hardware"]},{"language",String(config,"language","zh-CN")}};
        if (hardware && hardware->source != hardwareConfig) Retire(std::move(hardware),retiredHardware);
        if (!hardwareConfig.is_null()) {
            if (!hardware) hardware = std::make_unique<HardwareJob>(std::move(hardwareConfig));
            hardware->Collect();
            const auto interval = std::chrono::seconds(Int(hardware->source["hardware"],"refreshSeconds",2,1,60));
            if (hardware->Due(interval) <= now) {
                hardware->Start(now,wake,[monitor = hardware->monitor, source = hardware->source](HttpClient& http) {
                    return monitor->Read(source,http);
                });
            }
            next = std::min(next,hardware->Due(interval));
        }

        std::set<CacheKey> active;
        std::map<std::string,size_t> occurrences;
        std::vector<std::pair<std::string,ApiJob*>> ordered;
        const int defaultInterval = Int(config,"refreshSeconds",300,1,86400);
        const int defaultTimeout = Int(config,"requestTimeoutSeconds",10,1,120);
        if (config.contains("items") && config["items"].is_array()) for (size_t i = 0; i < config["items"].size(); ++i) {
            const auto& item = config["items"][i];
            if (!item.is_object() || !Bool(item,"enabled",true)) continue;
            const std::string id = ItemId(item,i);
            const CacheKey key{id,occurrences[id]++};
            active.insert(key);
            Json source = item;
            ApplyItemDefaults(source);
            source["name"] = ItemName(source,i);

            auto& job = items[key];
            if (job && job->source != source) Retire(std::move(job),retiredItems);
            if (!job) {
                Content placeholder;
                placeholder.text = ItemName(item,i) + ": --";
                job = std::make_unique<ApiJob>(std::move(source),std::move(placeholder));
            }
            job->Collect();
            job->refreshAgain |= forceApiRefresh;
            int seconds = Int(item,"intervalSeconds",0,0,86400);
            const auto interval = std::chrono::seconds(seconds ? seconds : defaultInterval);
            if (job->Due(interval) <= now) {
                job->Start(now,wake,[source = job->source, defaultTimeout, i](HttpClient& http) {
                    return RenderItem(http,source,defaultTimeout,i);
                });
            }
            next = std::min(next,job->Due(interval));
            ordered.emplace_back(id,job.get());
        }
        for (auto it = items.begin(); it != items.end();) {
            if (active.count(it->first)) { ++it; continue; }
            Retire(std::move(it->second),retiredItems);
            it = items.erase(it);
        }

        Content result;
        std::vector<std::string> parts, layoutKeys;
        for (const auto& [id, job] : ordered) {
            if (wait) job->Collect(true);
            const auto field = "item:" + id;
            parts.push_back(job->result.text);
            layoutKeys.push_back(field);
            result.previewTemplates[field] = String(job->source,"template");
            if (!IsDisplayFieldExcluded(config,field))
                result.images.insert(result.images.end(),job->result.images.begin(),job->result.images.end());
        }
        if (hardware) {
            if (wait) hardware->Collect(true);
            const auto& readings = hardware->result;
            if (!readings.empty()) {
                parts.insert(parts.end(),readings.begin(),readings.end());
                const char* metrics[] = {"cpuUsage","cpuTemperature","memoryUsage","memoryUsed","memoryTemperature","gpuUsage","gpuMemoryUsed","gpuTemperature","networkUpload","networkDownload"};
                for (const char* metric : metrics) if (Bool(config["hardware"],metric,false))
                    layoutKeys.push_back(std::string("hardware:")+metric);
            }
        }
        if (parts.empty() && !hardware) throw std::runtime_error("No enabled data items");
        result.text = RenderDisplay(config,layoutKeys,parts,&result.gridRows);
        for (size_t i = 0; i < layoutKeys.size(); ++i) {
            if (!IsDisplayFieldExcluded(config,layoutKeys[i])) result.wrapItems.push_back(parts[i]);
            result.previewValues[layoutKeys[i]] = parts[i];
        }
        return result;
    }
};

MonitorService::MonitorService(std::function<void()> wake) : state_(std::make_unique<State>(std::move(wake))) {}
MonitorService::~MonitorService() { Stop(); }
void MonitorService::Stop() {
    for (auto& entry : state_->items) entry.second->Cancel();
    if (state_->hardware) state_->hardware->Cancel();
    state_->items.clear();
    state_->hardware.reset();
    state_->retiredItems.clear();
    state_->retiredHardware.clear();
}
Content MonitorService::Update(const Json& config, bool forceApiRefresh) { return state_->Refresh(config,forceApiRefresh,false); }
Content MonitorService::Fetch(const Json& config, bool forceApiRefresh) { return state_->Refresh(config,forceApiRefresh,true); }
RefreshTime MonitorService::NextRefresh() const { return state_->next; }
size_t MonitorService::CacheSize() const { return state_->items.size(); }
}
