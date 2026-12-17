#include "../native/Core.h"
#include <iostream>
#include <fstream>
#include <stdexcept>
#include <thread>
#include <limits>

using namespace pinpulse;
namespace {
int checks = 0;
void Check(bool passed, const char* name) {
    if (!passed) throw std::runtime_error(std::string("Failed: ") + name);
    ++checks;
}
Json Item(const std::string& url, const std::string& pattern) {
    return Json{{"type","customApi"},{"id","test"},{"name","Test"},{"url",url},{"template",pattern},{"enabled",true}};
}
void RenderParityCases(const std::string& directory) {
    const std::vector<std::string> keys{"item:btc-usd-swap","item:fear-greed","hardware:cpuUsage","hardware:memoryUsage","hardware:gpuUsage","hardware:networkUpload","hardware:networkDownload"};
    const std::vector<std::string> values{"BTC $47414.1","FGI: 5","CPU 9.8%",u8"内存 39.8%","GPU 6.4%",u8"↑ 24.9 K/s",u8"↓ 2.0 K/s"};
    Json rows = Json::array({Json::array({"item:BTC-USD-SWAP","item:fear-greed","hardware:networkUpload"}),
        Json::array({"hardware:cpuUsage","hardware:gpuUsage","hardware:memoryUsage","hardware:networkDownload"})});
    Json config{{"displayRows",rows},{"itemSeparator","   "}};
    std::vector<std::vector<std::string>> gridRows;
    auto content = RenderDisplay(config,keys,values,&gridRows);
    Check(content == u8"BTC $47414.1   FGI: 5   ↑ 24.9 K/s\nCPU 9.8%   GPU 6.4%   内存 39.8%   ↓ 2.0 K/s", "uppercase contract ID stays first in its configured row");
    config["displayExcludedFields"] = Json::array({"ITEM:BTC-USD-SWAP","hardware:networkUpload"});
    auto removed = RenderDisplay(config,keys,values);
    Check(removed == u8"FGI: 5\nCPU 9.8%   GPU 6.4%   内存 39.8%   ↓ 2.0 K/s", "active field removals affect actual native output");
    config["displayTemplate"] = "[{count}] {items}";
    Check(RenderDisplay(config,keys,values).rfind("[5] FGI: 5",0) == 0,"removed fields are excluded from native display count");
    config.erase("displayRows");
    Check(RenderDisplay(config,keys,values).find("BTC") == std::string::npos,"preset layouts also preserve removals");
    Gdiplus::Bitmap bitmap(1,1,PixelFormat32bppPARGB); Gdiplus::Graphics graphics(&bitmap);
    graphics.SetTextRenderingHint(Gdiplus::TextRenderingHintAntiAliasGridFit);
    {
        Gdiplus::Font font(L"Microsoft YaHei UI",10*96/72.0f,Gdiplus::FontStyleRegular,Gdiplus::UnitPixel);
        const std::vector<std::string> readings{"BTC 45239.00 (4.06%)","CPU 8.6%",u8"内存 52.5%","GPU 0.1%",u8"↑ 15.1 K/s",u8"↓ 149.2 K/s"};
        std::wstring horizontal = L"BTC 45239.00 (4.06%)   CPU 8.6%   内存 52.5%   GPU 0.1%   ↑ 15.1 K/s   ↓ 149.2 K/s";
        Json legacy{{"windowTextWrap",true}};
        bool wrap = ShouldWrapDisplay(legacy,"   ");
        auto automatic = MeasureDisplayText(graphics,font,horizontal,readings,L"   ",1,1000,0,wrap);
        auto limited = MeasureDisplayText(graphics,font,horizontal,readings,L"   ",1,520,0,wrap);
        auto oldLayout = MeasureDisplayText(graphics,font,horizontal,readings,L"   ",1,520,0,true);
        Check(!wrap && limited.width == 520 && limited.text == horizontal && limited.height == automatic.height,
            "legacy horizontal config keeps screenshot readings on one line at the width limit");
        Check(automatic.width > 520 && oldLayout.height > automatic.height,
            "screenshot readings exceeded the old taskbar cap and wrapped");
        auto explicitLines = MeasureDisplayText(graphics,font,horizontal+L"\r\nSecond line",readings,L"   ",1,520,0,wrap);
        Check(explicitLines.height > automatic.height && explicitLines.text == horizontal+L"\r\nSecond line",
            "horizontal layout preserves explicit template line breaks when the first line overflows");
        Check(ShouldWrapDisplay(legacy,"\r\n") && ShouldWrapDisplay(Json{{"displayRows",rows}},"   ") &&
            !ShouldWrapDisplay(Json{{"windowTextWrap",false}},"\n"),
            "multiline layouts honor the configured automatic wrapping preference");
        auto narrow = MeasureDisplayText(graphics,font,horizontal,readings,L"   ",1,60,0,wrap);
        Check(narrow.width == 60,"layout measures within a taskbar narrower than the configured width minimum");
    }
    Gdiplus::FontFamily family(L"Malgun Gothic");
    Json results = Json::array();
    for (float dpi : {1.0f,1.5f,2.0f}) for (int width : {0,320}) for (int height : {0,56}) for (bool wrap : {false,true})
        for (const char* alignment : {"left","center","right"}) {
        Gdiplus::Font font(&family,9*dpi*96/72.0f,Gdiplus::FontStyleRegular,Gdiplus::UnitPixel);
        auto layout = MeasureDisplayText(graphics,font,Wide(content),values,L"   ",dpi,width,height,wrap,alignment,gridRows);
        Json cells = Json::array();
        std::vector<TextCell> fields;
        for (const auto& cell : layout.cells) {
            cells.push_back(Json{{"text",Utf8(cell.text)},{"x",cell.bounds.X},{"y",cell.bounds.Y},
                {"width",cell.bounds.Width},{"height",cell.bounds.Height},{"separator",cell.separator}});
            if (!cell.separator) fields.push_back(cell);
        }
        if (width == 0) {
            Check(fields.size() == 7 && fields[0].bounds.X == fields[3].bounds.X &&
                fields[1].bounds.X == fields[4].bounds.X && fields[2].bounds.X == fields[5].bounds.X,
                "custom rows share column positions across different value lengths");
            Check(fields[0].bounds.Width == fields[3].bounds.Width && fields[3].bounds.Y >= fields[0].bounds.GetBottom(),
                "custom row columns share widths and do not overlap vertically");
        }
        results.push_back(Json{{"keys",keys},{"values",values},{"rows",rows},{"content",content},{"text",Utf8(layout.text)},
            {"cells",cells},{"dpi",dpi},{"maxWidth",width},{"maxHeight",height},{"wrap",wrap},{"alignment",alignment},{"width",layout.width},{"height",layout.height},{"naturalHeight",layout.naturalHeight}});
    }
    std::ofstream(directory+"/render-layouts.json") << results.dump(2);
}
void NetworkTests(const std::string& base) {
    Json rowsConfig{{"displayTemplate","[{count}] {items}"},{"itemSeparator"," | "},
        {"displayRows",Json::array({Json::array({"item:eth","item:btc","item:btc"}),Json::array({"hardware:missing"}),Json::array({"count"})})}};
    Check(RenderDisplay(rowsConfig,{"item:btc","item:eth","hardware:cpuUsage"},{"BTC {time}","ETH 3","CPU 20%"}) ==
        "[3] ETH 3 | BTC {time}\n3\nCPU 20%", "custom rows preserve order, skip missing and duplicate refs, append new values, preserve literal tokens");
    rowsConfig.erase("displayRows"); rowsConfig["itemSeparator"] = "\\n";
    Check(RenderDisplay(rowsConfig,{"item:btc","item:eth"},{"BTC","ETH"}) == "[2] BTC\nETH", "legacy display format remains compatible");
    Check(WrapDisplayText(L"BTC 65000 | ETH 3500",{"BTC 65000","ETH 3500"},L" | ",18,
        [](const std::wstring& text) { return static_cast<float>(text.size()); }) == L"BTC 65000\nETH 3500", "width wrapping keeps complete items together");
    HttpClient http;
    auto response = http.Download(Item(base+"/json",""),3);
    Check(response.status == 200, "GET status");
    Json request = Item(base+"/echo", ""); request["method"] = "POST"; request["body"] = u8"{\"中文\":5}"; request["headers"] = Json{{"X-Test","yes"}};
    auto echo = http.Download(request,3);
    Json echoed = Json::parse(echo.bytes);
    Check(echoed["body"] == request["body"] && echoed["header"] == "yes" && echoed["contentType"] == "application/json", "POST body and headers");
    for (const char* method : {"PUT","PATCH","DELETE","HEAD"}) {
        request["method"] = method;
        auto result = http.Download(request,3);
        Check(result.status == 200, "HTTP methods");
    }
    Check(http.Download(Item(base+"/redirect",""),3).status == 200, "relative redirect");
    Json crossRequest = Item(base+"/cross-origin",""); crossRequest["headers"] = Json{{"X-Test","secret"}};
    auto cross = http.Download(crossRequest,3);
    Check(Json::parse(cross.bytes)["header"] == "", "cross-origin credentials absent");
    bool rejected = false;
    try { http.Download(Item(base+"/large",""),3); } catch (...) { rejected = true; }
    Check(rejected,"response size bound");
    {
        auto bounded = http.Download(Item(base+"/bounded",""),3);
        Check(bounded.bytes.size() == MaxResponseBytes && bounded.bytes.front() == 'x' && bounded.bytes.back() == 'x',"response at size limit intact");
        Check(bounded.bytes.capacity() <= MaxResponseBytes,"response capacity stays within size limit");
    }
    rejected = false;
    try { http.Download(Item(base+"/stream-large",""),3); } catch (...) { rejected = true; }
    Check(rejected,"streamed response size bound without Content-Length");
    rejected = false;
    request["headers"] = Json{{"X-Test","a\r\nInjected: yes"}};
    try { http.Download(request,3); } catch (...) { rejected = true; }
    Check(rejected,"header injection rejected");
    MonitorService service; Json config = DefaultConfig();
    Json hardwareOnly{{"language","en-US"},{"items",Json::array()},{"displayTemplate","[{count}] {items}"},
        {"hardware",Json{{"memoryUsage",true},{"memoryUsed",true},{"cpuUsage",true},{"gpuUsage",true},{"gpuMemoryUsed",true},{"refreshSeconds",1}}}};
    Check(!HardwareEnabled(config) && HardwareEnabled(hardwareOnly),"hardware opt-in");
    MonitorService hardwareService;
    auto first = hardwareService.Fetch(hardwareOnly).text;
    Check(first.find("[5] CPU --") == 0 && first.find("RAM used ") != std::string::npos && first.find(" GiB") != std::string::npos,"hardware-only content and memory readings");
    std::this_thread::sleep_for(std::chrono::milliseconds(1100));
    auto second = hardwareService.Fetch(hardwareOnly).text;
    Check(second.find("CPU --") == std::string::npos && second.find("%") != std::string::npos,"CPU sampled from deltas");
    std::cout << "Hardware sample: " << second << '\n';
    hardwareOnly["hardware"] = Json{{"networkUpload",true},{"networkDownload",true},{"refreshSeconds",1}};
    Check(hardwareService.Fetch(hardwareOnly).text == u8"[2] ↑ --   ↓ --","network-only first sample initializes counters");
    std::this_thread::sleep_for(std::chrono::milliseconds(1100));
    auto network = hardwareService.Fetch(hardwareOnly).text;
    Check(network.find(u8"[2] ↑ ") == 0 && network.find(u8"↓ ") != std::string::npos && network.find("/s") != std::string::npos && network.find("--") == std::string::npos,"upload and download sampled from Windows counters");
    std::cout << "Network sample: " << network << '\n';
    hardwareOnly["hardware"] = Json{{"networkDownload",true},{"refreshSeconds",1}};
    Check(hardwareService.Fetch(hardwareOnly).text == u8"[1] ↓ --","upload display can be disabled independently");
    hardwareOnly["hardware"] = Json{{"cpuTemperature",true},{"gpuTemperature",true},{"memoryTemperature",true},{"sensorUrl",base+"/sensors"}};
    Check(hardwareService.Fetch(hardwareOnly).text == u8"[3] CPU temp 62.5 °C   RAM temp 41.0 °C   GPU temp 50.0 °C","temperature provider and count");
    hardwareOnly["hardware"]["sensorUrl"] = base+"/missing";
    Check(hardwareService.Fetch(hardwareOnly).text == "[3] CPU temp --   RAM temp --   GPU temp --","unavailable provider clears temperatures");
    hardwareOnly["hardware"] = Json::object();
    bool noItems = false; try { hardwareService.Fetch(hardwareOnly); } catch (...) { noItems = true; }
    Check(noItems,"disabled hardware does not contribute items");
    config["items"] = Json::array({Item(base+"/json","${$.value:0.00}")});
    config["displayTemplate"] = "[{count}] {items}";
    Check(service.Fetch(config).text == "[1] 12.35","JSON request and display template");
    config["displayRows"] = Json::array({Json::array({"count"}),Json::array({"item:test"})});
    Check(service.Fetch(config).text == "[1] 1\n12.35","API cache values are routed through custom rows");
    config.erase("displayRows");
    config["items"][0]["url"] = base+"/utf16";
    Check(service.Fetch(config).text == "[1] 12.35","UTF-16 response BOM");
    config["items"][0]["url"] = base+"/json";
    config["items"][0]["template"] = "Changed: $.value";
    Check(service.Fetch(config).text == "[1] Changed: 12.345","same ID config change invalidates cache");
    config["items"][0] = Item(base+"/flaky","${$.value}");
    config["items"][0]["intervalSeconds"] = 1;
    Check(service.Fetch(config).text == "[1] 42","initial cache result");
    std::this_thread::sleep_for(std::chrono::milliseconds(1100));
    Check(service.Fetch(config).text == "[1] 42","failed request retains successful cache");
    auto refreshItem = Item(base+"/refresh","${$.value}");
    refreshItem["intervalSeconds"] = 3600;
    auto disabledItem = refreshItem;
    disabledItem["id"] = "disabled";
    disabledItem["enabled"] = false;
    config["items"] = Json::array({refreshItem,disabledItem});
    Check(service.Fetch(config).text == "[1] 1","initial refresh fixture value");
    Check(service.Fetch(config).text == "[1] 1","scheduled refresh skips items that are not due");
    Check(service.Fetch(config,true).text == "[1] 2","manual refresh fetches enabled items before they are due");
    Check(service.Fetch(config,true).text == "[1] 2","failed manual refresh preserves the last successful value");
    Check(service.Fetch(config).text == "[1] 2","scheduled refresh still observes the interval after manual refresh");
    Check(service.Fetch(config,true).text == "[1] 4","another manual refresh can recover before the interval expires");
    config["items"] = Json::array({Item(base+"/image","")});
    auto image = service.Fetch(config);
    Check(image.images.size() == 1 && image.images[0]->bitmap->GetWidth() == 16,"direct image decoded");
    Check(service.Fetch(config).images[0] == image.images[0],"decoded image cache shared");
    config["displayExcludedFields"] = Json::array({"ITEM:TEST"});
    auto hiddenImage = service.Fetch(config);
    Check(hiddenImage.images.empty() && hiddenImage.text == "[0] " && service.CacheSize() == 1,
        "removed image fields stop displaying while data source remains enabled and cached");
    config.erase("displayExcludedFields");
    Check(service.Fetch(config).images.size() == 1,"restoring a removed image field reuses its cached result");
    config["items"][0] = Item(base+"/markdown","${$.text}");
    config["items"][0]["headers"] = Json{{"X-Test","secret"}};
    auto markdown = service.Fetch(config);
    Check(markdown.images.size() == 1 && markdown.text == "[1] Logo ","Markdown image extracted");
    auto imageHeaders = http.Download(Item(base+"/image-header",""),3);
    Check(Json::parse(imageHeaders.bytes)["header"] == "","API headers not forwarded to images");
    config["items"][0] = Item(base+"/data-image","${$.text}");
    Check(service.Fetch(config).images.size() == 1,"base64 image decoded");
    config["items"][0] = Item(base+"/invalid-image","");
    Check(service.Fetch(config).text == "[1] Test: --","invalid image handled");
    config["items"][0] = Json{{"type","httpStatus"},{"name","Site"},{"url",base+"/missing"}};
    Check(service.Fetch(config).text == "[1] Site ERR 404","HTTP status item");
    config["items"][0]["enabled"] = false;
    try { service.Fetch(config); } catch (...) { }
    Check(service.CacheSize() == 0,"disabled cache evicted");
    config["items"] = Json::array({Item(base+"/slow","")});
    MonitorService cancellable;
    cancellable.Update(config);
    std::this_thread::sleep_for(std::chrono::milliseconds(150));
    auto start = std::chrono::steady_clock::now(); cancellable.Stop();
    Check(std::chrono::steady_clock::now()-start < std::chrono::seconds(3),"in-flight request cancelled on exit");
}

void IndependentRefresh(const std::string& base) {
    auto slow = Item(base+"/slow","Slow $.value");
    slow["id"] = "slow";
    slow["intervalSeconds"] = 60;
    auto fast = Item(base+"/independent","Fast $.value");
    fast["id"] = "fast";
    fast["intervalSeconds"] = 2;
    Json config{{"language","en-US"},{"items",Json::array({slow,fast})},
        {"hardware",Json{{"cpuUsage",true},{"refreshSeconds",1}}}};
    MonitorService service;
    auto waitFor = [&](auto predicate, std::chrono::milliseconds timeout) {
        auto deadline = std::chrono::steady_clock::now() + timeout;
        do {
            auto content = service.Update(config);
            if (predicate(content.previewValues)) return true;
            std::this_thread::sleep_for(std::chrono::milliseconds(20));
        } while (std::chrono::steady_clock::now() < deadline);
        return false;
    };
    service.Update(config);
    Check(waitFor([](auto& fields) {
        return fields["item:slow"] == "Test: --" && fields["item:fast"] == "Fast 1";
    },std::chrono::milliseconds(1500)),"fast item publishes while slow request is in flight");
    service.Update(config,true);
    Check(waitFor([](auto& fields) {
        return fields["item:slow"] == "Test: --" && fields["item:fast"] == "Fast 2";
    },std::chrono::milliseconds(1500)),"manual refresh does not wait on a busy item");
    Check(waitFor([](auto& fields) {
        return fields["item:slow"] == "Test: --" && fields["item:fast"] == "Fast 3" &&
            fields["hardware:cpuUsage"].find('%') != std::string::npos;
    },std::chrono::milliseconds(2700)),"hardware and fast item keep their own refresh intervals");
    config["items"][0]["url"] = base+"/independent-reload";
    Check(waitFor([](auto& fields) {
        return fields["item:slow"] == "Slow 99";
    },std::chrono::milliseconds(1500)),"replacing a busy source publishes the new configuration");
}
}
int main(int argc,char** argv) {
    Gdiplus::GdiplusStartupInput input; ULONG_PTR gdiplus;
    if (Gdiplus::GdiplusStartup(&gdiplus,&input,nullptr) != Gdiplus::Ok) return 1;
    int result = 0;
    try {
        if (argc != 4) throw std::runtime_error("Usage: NativeTests fixtures-url config-test-directory base-url");
        std::ifstream file(argv[1]); Json cases = Json::parse(file);
        for (const auto& test : cases["cases"]) Check(RenderJson(test["json"],test["template"]) == test["expected"],"shared template case");
        std::wstring path = Wide(argv[2]) + L"\\config.json";
        Json config = DefaultConfig(); config["extra"] = u8"保留配置";
        SaveConfig(path,config); Check(LoadConfig(path)["extra"] == config["extra"],"UTF-8 config roundtrip");
        config["items"] = Json::array(); config["hardware"] = Json{{"memoryUsage",true}};
        SaveConfig(path,config); Check(LoadConfig(path)["items"].empty() && HardwareEnabled(LoadConfig(path)),"hardware-only config roundtrip");
        Json sensors = Json::parse(R"({"Children":[{"SensorId":"/intelcpu/0/temperature/0","RawValue":62.5},{"SensorId":"/intelcpu/0/temperature/1","RawValue":55},{"SensorId":"/nvidiagpu/0/temperature/0","Value":"50,0 °C"},{"SensorId":"/ram/0/temperature/0","RawValue":41},{"SensorId":"/nvme/0/temperature/0","RawValue":70},{"SensorId":"/amdlasercpu/0/temperature/0","RawValue":null},{"SensorId":"/intelcpu/0/temperature/2","RawValue":999}]})");
        auto temperatures = ParseTemperatures(sensors);
        Check(temperatures.size() == 3 && temperatures["cpuTemperature"] == 62.5 && temperatures["gpuTemperature"] == 50 && temperatures["memoryTemperature"] == 41,"temperature classification, maximum, units and invalid readings");
        Check(FormatNetworkRate(0) == "0.0 B/s" && FormatNetworkRate(1023) == "1023.0 B/s" && FormatNetworkRate(1024) == "1.0 K/s","network byte and K formatting boundaries");
        Check(FormatNetworkRate(1048576) == "1.0 M/s" && FormatNetworkRate(1073741824) == "1.0 G/s","network M and G formatting");
        Check(FormatNetworkRate(-1) == "--" && FormatNetworkRate(std::numeric_limits<double>::quiet_NaN()) == "--","invalid network values unavailable");
        config.erase("items"); config["apiItems"] = Json::array({Json{{"jsonPath","$.value"},{"url","http://localhost"}}});
        SaveConfig(path,config); Check(LoadConfig(path)["items"][0]["template"] == "$.value","legacy config migration");
        Json coin{{"type","coin"},{"symbol","ETH"}}; ApplyItemDefaults(coin);
        Check(String(coin,"template").find("1027") != std::string::npos,"coin defaults");
        Json rate{{"type","exchangeRate"}}; ApplyItemDefaults(rate);
        Check(String(rate,"url") == "https://open.er-api.com/v6/latest/USD","exchange rate defaults");
        RenderParityCases(argv[2]);
        NetworkTests(argv[3]);
        IndependentRefresh(argv[3]);
        std::cout << "Passed " << checks << " native checks (" << sizeof(void*)*8 << " bit).\n";
    } catch (const std::exception& ex) { std::cerr << ex.what() << '\n'; result = 1; }
    Gdiplus::GdiplusShutdown(gdiplus); return result;
}
