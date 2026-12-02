#include "../native/Core.h"
#include <iostream>
#include <fstream>
#include <stdexcept>
#include <thread>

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
void NetworkTests(const std::string& base) {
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
    config["items"] = Json::array({Item(base+"/json","${$.value:0.00}")});
    config["displayTemplate"] = "[{count}] {items}";
    Check(service.Fetch(config).text == "[1] 12.35","JSON request and display template");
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
    config["items"][0] = Item(base+"/image","");
    auto image = service.Fetch(config);
    Check(image.images.size() == 1 && image.images[0]->bitmap->GetWidth() == 16,"direct image decoded");
    Check(service.Fetch(config).images[0] == image.images[0],"decoded image cache shared");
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
    std::thread worker([&]{ try { cancellable.Fetch(config); } catch (...) {} });
    std::this_thread::sleep_for(std::chrono::milliseconds(150));
    auto start = std::chrono::steady_clock::now(); cancellable.Stop(); worker.join();
    Check(std::chrono::steady_clock::now()-start < std::chrono::seconds(3),"in-flight request cancelled on exit");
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
        config.erase("items"); config["apiItems"] = Json::array({Json{{"jsonPath","$.value"},{"url","http://localhost"}}});
        SaveConfig(path,config); Check(LoadConfig(path)["items"][0]["template"] == "$.value","legacy config migration");
        Check(PollSeconds(Json{{"refreshSeconds",300},{"items",Json::array({Json{{"intervalSeconds",10}}})}}) == 10,"minimum poll interval");
        Json coin{{"type","coin"},{"symbol","ETH"}}; ApplyItemDefaults(coin);
        Check(String(coin,"template").find("1027") != std::string::npos,"coin defaults");
        Json rate{{"type","exchangeRate"}}; ApplyItemDefaults(rate);
        Check(String(rate,"url") == "https://open.er-api.com/v6/latest/USD","exchange rate defaults");
        NetworkTests(argv[3]);
        std::cout << "Passed " << checks << " native checks (" << sizeof(void*)*8 << " bit).\n";
    } catch (const std::exception& ex) { std::cerr << ex.what() << '\n'; result = 1; }
    Gdiplus::GdiplusShutdown(gdiplus); return result;
}
