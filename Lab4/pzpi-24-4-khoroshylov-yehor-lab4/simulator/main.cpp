#include "thermal.hpp"
#include <ArduinoJson.h>
#include <curl/curl.h>
#include <algorithm>
#include <cstdlib>
#include <iostream>
#include <stdexcept>
#include <vector>
#include <memory>
#include <fstream>
#include <sstream>

using namespace thermal;
namespace {
string env(const char* name, string fallback = "") {
    const char* v = std::getenv(name);
    return v ? v : fallback;
}

size_t collect(char* data, size_t size, size_t count, void* output) {
    auto& text = *static_cast<string*>(output);
    if (text.size() + size * count > 8192) return 0;
    text.append(data, size * count);
    return size * count;
}

class Api {
    string base, ca, key;
public:
    Api(Settings& cfg, bool demo) {
        base = demo ? "http://127.0.0.1:5160" : env("LAB_URL", "http://127.0.0.1:5160");
        ca = env("LAB_CA");
        key = demo ? string(32, 'x') : env("LAB_KEY");
        const string plain = "http://127.0.0.1:", tls = "https://localhost:";
        bool secure = base.compare(0, tls.size(), tls) == 0;
        if (!secure && base.compare(0, plain.size(), plain))
            throw std::runtime_error("Only http://127.0.0.1:port or https://localhost:port");
        string port = base.substr(secure ? tls.size() : plain.size());
        if (port.empty() || port.size() > 5 ||
            port.find_first_not_of("0123456789") != string::npos)
            throw std::runtime_error("Invalid port");
        cfg.host = secure ? "localhost" : "127.0.0.1";
        cfg.port = std::stoi(port);
        cfg.serial = "SIM-01";
        cfg.address = {"SIM-A", "SIM-B", "SIM-C"};
        cfg.key = key;
        string problem = cfg.validate(true);
        if (!problem.empty()) throw std::runtime_error("Invalid setting: " + problem);
    }
    Reply call(const string& path, const string& packet = "") const {
        std::unique_ptr<CURL, decltype(&curl_easy_cleanup)> c(curl_easy_init(), curl_easy_cleanup);
        if (!c) throw std::runtime_error("curl init");
        Reply reply;
        auto* list = curl_slist_append(nullptr, ("X-Device-Key: " + key).c_str());
        list = curl_slist_append(list, "Content-Type: application/json");
        auto h = c.get();
        curl_easy_setopt(h, CURLOPT_URL, (base + "/api/" + path).c_str());
        curl_easy_setopt(h, CURLOPT_HTTPHEADER, list);
        curl_easy_setopt(h, CURLOPT_NOPROXY, "*");
        curl_easy_setopt(h, CURLOPT_TIMEOUT_MS, 7000L);
        curl_easy_setopt(h, CURLOPT_WRITEFUNCTION, collect);
        curl_easy_setopt(h, CURLOPT_WRITEDATA, &reply.body);
        if (!ca.empty()) curl_easy_setopt(h, CURLOPT_CAINFO, ca.c_str());
        if (!packet.empty()) curl_easy_setopt(h, CURLOPT_POSTFIELDS, packet.c_str());
        auto result = curl_easy_perform(h);
        long code = 0;
        if (result == CURLE_OK) curl_easy_getinfo(h, CURLINFO_RESPONSE_CODE, &code);
        else std::cerr << curl_easy_strerror(result) << '\n';
        curl_slist_free_all(list);
        reply.status = (int)code;
        return reply;
    }
};

Triple modelPoint(const string& name, int i) {
    if (i == 0) return {22, 22, 21};
    if (name == "contact-a") return {22, 25, 21};
    if (name == "contact-b") return {25, 22, 21};
    if (name == "fault" && i == 1) {
        Scratch broken{0x70, 0x01, 75, 70, 0x7f, 0xff, 0x0c, 0x10, 0};
        broken[8] = crc8(broken.data(), 8) ^ 1;
        return {decode(broken), 0.0, Value{}};
    }
    if (i == 1) return {23, 22.5, 21};
    if (i == 2) return {25, 24, 21};
    return {25 + (i % 8) / 8.0, 24 + (i % 5) / 4.0, 21};
}

void show(const Device& d) {
    JsonDocument j;
    j["seq"] = d.last.seq;
    j["ms"] = d.last.ms;
    auto put = [&](const char* key, Value x) {
        if (x) j[key] = *x;
        else j[key] = nullptr;
    };
    put("D", d.result.d);
    put("H", d.result.h);
    put("K", d.result.k);
    put("speedA", d.result.rate[0]);
    j["flags"] = d.last.flags;
    j["contact"] = d.result.contact;
    j["warning"] = string(1, d.warning);
    j["pending"] = d.queue.size();
    serializeJson(j, std::cout);
    std::cout << '\n';
}

bool drain(Device& node, const Api& api, bool demo, bool& lose, uint32_t& now) {
    string previous;
    while (node.queue.size()) {
        if (!node.retry.blocked.empty()) return false;
        if (!node.retry.ready(now)) now = node.retry.next;
        string packet = node.queue.packet(30);
        if (packet.empty()) return false;
        if (!previous.empty() && previous != packet)
            throw std::runtime_error("Retry packet changed");
        std::cout << "POST t=" << now << " " << packet << '\n';
        if (demo) return true;
        Reply reply = api.call("series/" + std::to_string(node.job.id) +
                               "/measurements", packet);
        std::cout << "HTTP " << reply.status << " " << reply.body << '\n';
        if (lose && reply.status == 200) {
            lose = false;
            std::cout << "ACK discarded\n";
            reply = {};
        }
        if (!node.receive(node.job.id, reply, now)) previous = packet;
        else previous.clear();
    }
    return true;
}

int console(Device& node, const Api& api) {
    bool online = true, lose = false;
    uint32_t now = 0;
    const Settings defaults = node.cfg;
    const string path = env("LAB_PROFILE");
    std::cout << "SIM-01 | SHOW, CHECK, SET, SAVE, LOAD, START id, STEP, OFFLINE, "
                 "ONLINE, FLUSH, STATUS, STOP, BLE STATUS, QUIT\n";
    string cmd;
    while (std::getline(std::cin, cmd)) {
        if (!cmd.empty() && cmd.back() == '\r') cmd.pop_back();
        if (cmd == "QUIT") {
            if (node.busy()) { std::cout << "busy\n"; continue; }
            break;
        }
        bool ble = cmd.compare(0, 4, "BLE ") == 0;
        if (ble) cmd.erase(0, 4);
        if (!ble && (cmd == "SAVE" || cmd == "LOAD")) {
            if (path.empty() || node.busy()) { std::cout << "profile_unavailable\n"; continue; }
            if (cmd == "SAVE") {
                if (!node.cfg.validate(true).empty()) { std::cout << "invalid\n"; continue; }
                std::ofstream out(path);
                out << node.cfg.encode() << '\n';
                out.close();
                std::cout << (out ? "saved\n" : "write_error\n");
            } else {
                std::ifstream input(path);
                std::ostringstream raw;
                raw << input.rdbuf();
                auto copy = defaults;
                bool ok = copy.restore(raw.str(), true) && copy.host == defaults.host &&
                          copy.port == defaults.port && copy.key == defaults.key;
                if (ok) node.cfg = copy;
                std::cout << (ok ? "loaded\n" : "invalid\n");
            }
            continue;
        }
        if (!ble && cmd == "OFFLINE") { online = false; std::cout << "offline\n"; continue; }
        if (!ble && cmd == "ONLINE") { online = true; std::cout << "online\n"; continue; }
        if (!ble && (cmd == "STEP" || cmd == "STEP fault" || cmd == "STEP A" || cmd == "STEP B")) {
            if (!node.running) { std::cout << "idle\n"; continue; }
            int i = node.last.seq;
            now = i * node.job.interval;
            Triple t = cmd == "STEP" ? modelPoint("control", i) :
                       modelPoint(cmd == "STEP A" ? "contact-a" :
                                  cmd == "STEP B" ? "contact-b" : "fault", 1);
            if (node.record(now, t)) show(node);
            else std::cout << node.status() << '\n';
            continue;
        }
        if (!ble && cmd == "FLUSH") {
            if (online) drain(node, api, false, lose, now);
            std::cout << node.status() << '\n';
            continue;
        }
        if (cmd.compare(0, 4, "SET ") == 0) {
            string field = cmd.substr(4, cmd.find(' ', 4) - 4);
            if (field != "interval" && field != "count" && field != "mode" &&
                field != "retries" && field != "delay" && field != "low" && field != "high") {
                std::cout << "denied\n";
                continue;
            }
        }
        string result = node.command(cmd, ble);
        if (result == "reset") node.cfg = defaults;
        if (result == "checking")
            result = node.activate(online ? api.call("device/active") : Reply{});
        std::cout << result << '\n';
    }
    return node.busy() ? 4 : 0;
}

int run(int argc, char** argv) {
    string mode = argc > 1 ? argv[1] : "demo";
    Device node(true);
    bool demo = mode == "demo";
    if (!demo && mode != "active" && mode != "console" && !(mode == "run" && argc >= 3))
        throw std::runtime_error("thermal-sim demo [scenario] | active | run ID [scenario] | console");
    Api api(node.cfg, demo);
    if (mode == "console") return console(node, api);
    string name = argc > (demo ? 2 : 3) ? argv[demo ? 2 : 3] : "control";
    const std::vector<string> names = {"control", "stream", "contact-a", "contact-b",
                                       "fault", "outage", "lost", "overflow"};
    if (std::find(names.begin(), names.end(), name) == names.end())
        throw std::runtime_error("Unknown scenario");
    int count = name == "outage" ? 30 : name == "overflow" ? 121 :
                name.find("contact-") == 0 ? 4 : 3;
    Reply job;
    if (demo) {
        job = {200, R"({"id":1,"source":"simulated","addresses":"SIM-A,SIM-B,SIM-C",)"
                    R"("intervalMs":2000,"impactMs":0,"expectedCount":)" +
                    std::to_string(count) + "}"};
    } else job = api.call("device/active");
    std::cout << (demo ? "DEMO " : "GET ") << job.status << " " << job.body << '\n';
    if (mode == "active") return job.status == 200 || job.status == 404 ? 0 : 2;
    string start = node.command("START " + string(demo ? "1" : argv[2]), true);
    if (start == "checking") start = node.activate(job);
    std::cout << "BLE " << start << '\n';
    if (!node.running) return 3;
    if ((name == "outage" && (node.job.count != 30 || node.job.interval != 2000)) ||
        (name == "overflow" && node.job.count != 121))
        throw std::runtime_error("Check expectedCount / intervalMs for scenario");
    bool lose = name == "lost";
    uint32_t now = 0;
    for (int i = 0; node.running; ++i) {
        now = i * node.job.interval;
        if (!node.record(now, modelPoint(name, i))) break;
        show(node);
        if (name == "stream" && !demo && !drain(node, api, false, lose, now)) break;
        if (name != "overflow" && name != "outage" && node.queue.size() == 30) {
            if (demo || !drain(node, api, false, lose, now)) break;
        }
    }
    if (name == "outage") {
        now = 60000;
        std::cout << "RESTORED t=60000 pending=" << node.queue.size() << '\n';
    }
    bool ok = drain(node, api, demo, lose, now);
    std::cout << node.status() << '\n';
    return ok && (node.reason == "complete" ||
                  (name == "overflow" && node.reason == "queue_full")) ? 0 : 4;
}
} // namespace

int main(int argc, char** argv) {
    if (curl_global_init(CURL_GLOBAL_DEFAULT) != CURLE_OK) return 1;
    int code;
    try { code = run(argc, argv); }
    catch (const std::exception& e) { std::cerr << e.what() << '\n'; code = 1; }
    curl_global_cleanup();
    return code;
}
