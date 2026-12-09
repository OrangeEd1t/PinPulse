#include "Core.h"
#include <pdh.h>
#include <pdhmsg.h>
#include <algorithm>
#include <cmath>
#include <cstdio>
#include <functional>

namespace pinpulse {
namespace {
const char* keys[] = {"cpuUsage","cpuTemperature","memoryUsage","memoryUsed","memoryTemperature","gpuUsage","gpuMemoryUsed","gpuTemperature","networkUpload","networkDownload"};
const char* english[] = {"CPU","CPU temp","RAM","RAM used","RAM temp","GPU","VRAM used","GPU temp",u8"↑",u8"↓"};
const char* chinese[] = {"CPU",u8"CPU 温度",u8"内存",u8"已用内存",u8"内存温度","GPU",u8"已用显存",u8"GPU 温度",u8"↑",u8"↓"};
const Json& Options(const Json& config) {
    static const Json empty = Json::object();
    auto it = config.find("hardware");
    return it != config.end() && it->is_object() ? *it : empty;
}
ULONGLONG Ticks(FILETIME time) { return (static_cast<ULONGLONG>(time.dwHighDateTime)<<32) | time.dwLowDateTime; }
// Sum processes sharing the same physical engine, then use the busiest engine.
double ReadCounter(PDH_HCOUNTER counter, bool usage, double divisor = 1) {
    if (!counter) return NAN;
    DWORD bytes = 0, count = 0;
    DWORD format = PDH_FMT_DOUBLE | PDH_FMT_NOCAP100;
    if (PdhGetFormattedCounterArrayW(counter,format,&bytes,&count,nullptr) != PDH_MORE_DATA || bytes > MaxResponseBytes) return NAN;
    std::vector<unsigned char> buffer(bytes);
    auto entries = reinterpret_cast<PDH_FMT_COUNTERVALUE_ITEM_W*>(buffer.data());
    if (PdhGetFormattedCounterArrayW(counter,format,&bytes,&count,entries) != ERROR_SUCCESS) return NAN;
    std::map<std::wstring,double> engines; double total = 0; bool valid = false;
    for (DWORD i = 0; i < count; ++i) {
        const auto& v = entries[i].FmtValue;
        if ((v.CStatus != PDH_CSTATUS_VALID_DATA && v.CStatus != PDH_CSTATUS_NEW_DATA) || !std::isfinite(v.doubleValue) || v.doubleValue < 0) continue;
        valid = true;
        if (usage) {
            std::wstring name = entries[i].szName;
            auto start = name.find(L"luid_");
            if (start != std::wstring::npos) engines[name.substr(start)] += v.doubleValue;
        } else total += v.doubleValue;
    }
    if (!valid) return NAN;
    if (usage) { for (const auto& engine : engines) total = std::max(total,engine.second); return std::min(100.0,total); }
    return total / divisor;
}
}
std::string FormatNetworkRate(double bytesPerSecond) {
    if (!std::isfinite(bytesPerSecond) || bytesPerSecond < 0) return "--";
    const char* units[] = {"B/s","K/s","M/s","G/s"};
    size_t unit = 0;
    while (bytesPerSecond >= 1024 && unit+1 < std::size(units)) { bytesPerSecond /= 1024; ++unit; }
    char number[64]; std::snprintf(number,sizeof(number),"%.1f %s",bytesPerSecond,units[unit]);
    return number;
}
bool HardwareEnabled(const Json& config) {
    const auto& options = Options(config);
    for (auto key : keys) if (Bool(options,key,false)) return true;
    return false;
}
Json ParseTemperatures(const Json& tree) {
    Json result = Json::object();
    std::function<void(const Json&,int)> visit = [&](const Json& node,int depth) {
        if (!node.is_object() || depth > 64) return;
        std::string id = String(node,"SensorId");
        std::transform(id.begin(),id.end(),id.begin(),[](unsigned char c){ return static_cast<char>(std::tolower(c)); });
        if (id.find("/temperature/") != std::string::npos) {
            const char* key = id.find("cpu/") != std::string::npos ? "cpuTemperature" :
                id.find("gpu/") != std::string::npos ? "gpuTemperature" :
                (id.rfind("/ram/",0) == 0 || id.rfind("/memory/",0) == 0) ? "memoryTemperature" : nullptr;
            double value = NAN;
            if (node.contains("RawValue")) {
                if (node["RawValue"].is_number()) value = node["RawValue"].get<double>();
            } else {
                // Older servers only expose formatted values. Do not mistake Fahrenheit for Celsius.
                std::string formatted = String(node,"Value");
                if (formatted.find('C') != std::string::npos) {
                    std::replace(formatted.begin(),formatted.end(),',','.');
                    try { value = std::stod(formatted); } catch (...) {}
                }
            }
            if (key && std::isfinite(value) && value >= -20 && value <= 150 && (!result.contains(key) || value > result[key].get<double>())) result[key] = value;
        }
        if (node.contains("Children") && node["Children"].is_array()) for (const auto& child : node["Children"]) visit(child,depth+1);
    };
    visit(tree,0); return result;
}
struct HardwareMonitor::State {
    Json options, values = Json::object();
    std::chrono::steady_clock::time_point sampled{};
    ULONGLONG idle = 0, total = 0;
    bool cpuReady = false;
    PDH_HQUERY query = nullptr;
    PDH_HCOUNTER gpu = nullptr, memory = nullptr, upload = nullptr, download = nullptr;
    ~State() { if (query) PdhCloseQuery(query); }
};
HardwareMonitor::HardwareMonitor() = default;
HardwareMonitor::~HardwareMonitor() = default;
std::vector<std::string> HardwareMonitor::Read(const Json& config, HttpClient& http) {
    std::vector<std::string> parts;
    if (!HardwareEnabled(config)) { state_.reset(); return parts; }
    const auto& options = Options(config);
    if (!state_ || state_->options != options) {
        state_ = std::make_unique<State>(); state_->options = options;
        if (Bool(options,"gpuUsage",false) || Bool(options,"gpuMemoryUsed",false) || Bool(options,"networkUpload",false) || Bool(options,"networkDownload",false)) {
            if (PdhOpenQueryW(nullptr,0,&state_->query) == ERROR_SUCCESS) {
                if (Bool(options,"gpuUsage",false)) PdhAddEnglishCounterW(state_->query,L"\\GPU Engine(*)\\Utilization Percentage",0,&state_->gpu);
                if (Bool(options,"gpuMemoryUsed",false)) PdhAddEnglishCounterW(state_->query,L"\\GPU Adapter Memory(*)\\Dedicated Usage",0,&state_->memory);
                if (Bool(options,"networkUpload",false)) PdhAddEnglishCounterW(state_->query,L"\\Network Interface(*)\\Bytes Sent/sec",0,&state_->upload);
                if (Bool(options,"networkDownload",false)) PdhAddEnglishCounterW(state_->query,L"\\Network Interface(*)\\Bytes Received/sec",0,&state_->download);
            }
        }
    }
    auto& s = *state_; auto now = std::chrono::steady_clock::now();
    if (s.sampled == std::chrono::steady_clock::time_point{} || now-s.sampled >= std::chrono::seconds(Int(options,"refreshSeconds",2,1,60))) {
        s.sampled = now; s.values = Json::object();
        auto set = [&](const char* key,double value) { if (std::isfinite(value)) s.values[key] = value; };
        if (Bool(options,"cpuUsage",false)) {
            FILETIME idle,kernel,user;
            if (GetSystemTimes(&idle,&kernel,&user)) {
                auto i = Ticks(idle), t = Ticks(kernel)+Ticks(user);
                if (s.cpuReady && t > s.total && i >= s.idle) set("cpuUsage",std::clamp(100.0*(1.0-static_cast<double>(i-s.idle)/(t-s.total)),0.0,100.0));
                s.idle = i; s.total = t; s.cpuReady = true;
            } else s.cpuReady = false;
        }
        if (Bool(options,"memoryUsage",false) || Bool(options,"memoryUsed",false)) {
            MEMORYSTATUSEX memory{}; memory.dwLength = sizeof(memory);
            if (GlobalMemoryStatusEx(&memory) && memory.ullTotalPhys) {
                set("memoryUsage",100.0*(memory.ullTotalPhys-memory.ullAvailPhys)/memory.ullTotalPhys);
                set("memoryUsed",(memory.ullTotalPhys-memory.ullAvailPhys)/(1024.0*1024*1024));
                set("memoryTotal",memory.ullTotalPhys/(1024.0*1024*1024));
            }
        }
        if (s.query && PdhCollectQueryData(s.query) == ERROR_SUCCESS) {
            set("gpuUsage",ReadCounter(s.gpu,true)); set("gpuMemoryUsed",ReadCounter(s.memory,false,1024.0*1024*1024));
            set("networkUpload",ReadCounter(s.upload,false)); set("networkDownload",ReadCounter(s.download,false));
        }
        if (Bool(options,"cpuTemperature",false) || Bool(options,"memoryTemperature",false) || Bool(options,"gpuTemperature",false)) {
            try {
                Json request{{"url",String(options,"sensorUrl","http://127.0.0.1:8085/data.json")},{"timeoutSeconds",1}};
                auto response = http.Download(request,1);
                auto temperatures = ParseTemperatures(Json::parse(response.bytes));
                for (auto it = temperatures.begin(); it != temperatures.end(); ++it) s.values[it.key()] = it.value();
            } catch (...) {} // Never retain a stale temperature when the provider stops.
        }
    }
    bool en = String(config,"language","zh-CN").rfind("en",0) == 0;
    for (size_t i = 0; i < std::size(keys); ++i) if (Bool(options,keys[i],false)) {
        std::string value = "--";
        if (s.values.contains(keys[i])) {
            if (i >= 8) {
                parts.push_back(std::string(en ? english[i] : chinese[i])+" "+FormatNetworkRate(s.values[keys[i]].get<double>()));
                continue;
            }
            char number[64]; std::snprintf(number,sizeof(number),"%.1f",s.values[keys[i]].get<double>()); value = number;
            if (i == 3 && s.values.contains("memoryTotal")) { std::snprintf(number,sizeof(number)," / %.1f",s.values["memoryTotal"].get<double>()); value += number; }
            value += i == 0 || i == 2 || i == 5 ? "%" : i == 3 || i == 6 ? " GiB" : u8" °C";
        }
        parts.push_back(std::string(en ? english[i] : chinese[i])+" "+value);
    }
    return parts;
}
}
