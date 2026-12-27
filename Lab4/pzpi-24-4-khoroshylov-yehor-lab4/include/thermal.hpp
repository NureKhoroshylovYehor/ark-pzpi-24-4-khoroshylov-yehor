#pragma once
#include <array>
#include <cstdint>
#include <optional>
#include <string>

namespace thermal {
using std::string;
using Value = std::optional<double>;
using Triple = std::array<Value, 3>;
using Rom = std::array<uint8_t, 8>;
using Scratch = std::array<uint8_t, 9>;
uint8_t crc8(const uint8_t* data, size_t length);
string hexRom(const Rom& rom);
bool parseRom(const string& text, Rom& result);
Value decode(const Scratch& bytes);
bool due(uint32_t now, uint32_t deadline);

struct Settings {
    string host, ssid, password, key, serial;
    std::array<string, 3> address{};
    int port = 443, interval = 2000, count = 30;
    double low = 0.5, high = 2;
    int retries = 3, delayMs = 1000;
    string mode = "dual";
    string addresses() const;
    string validate(bool model) const;
    bool edit(const string& command);
    string encode(bool secrets = false) const;
    bool restore(const string& data, bool model);
};

struct Job {
    int id = 0, interval = 0, count = 0;
    string source, addresses;
    std::optional<int> impact;
    bool matches(const Settings& cfg, bool model) const;
};
bool parseJob(const string& body, Job& result);
struct Point {
    int seq = 0, ms = 0;
    Triple t{};
    int flags = 0;
};
Point sample(int seq, int ms, Triple t);
struct Result {
    Value d, h, k, deltaA, deltaB;
    Triple rate{};
    char suspect = '-', warning = '-';
    int streak = 0;
    string contact;
};
class Analysis {
    Point prev;
    Value h0, k0;
    int streak = 0;
    char suspect = '-';
public:
    Result evaluate(const Point& point, const Job& job, const Settings& cfg);
};

class Outbox {
    std::array<Point, 120> values;
    size_t used = 0, sent = 0;
    int series = 0;
public:
    size_t size() const { return used; }
    bool full() const { return used == values.size(); }
    bool append(int id, const Point& p);
    string packet(size_t limit = 120);
    bool confirm(int id, const string& response);
};

struct Reply {
    int status = 0;
    string body;
};
struct Retry {
    int failures = 0;
    uint32_t next = 0;
    string blocked;
    bool ready(uint32_t now) const;
    void fail(const Settings& cfg, uint32_t now, const Reply& reply);
};
struct Device {
    explicit Device(bool simulated) : model(simulated) {}
    const bool model;
    Settings cfg;
    Job job;
    Analysis analysis;
    Outbox queue;
    Retry retry;
    int requested = 0;
    bool running = false;
    Point last;
    Result result;
    char warning = '-';
    string reason = "idle";
    bool busy() const { return running || requested || queue.size(); }
    string status() const;
    string command(const string& text, bool ble = false, bool allowed = true);
    string activate(const Reply& reply, bool sensorsReady = true);
    bool record(int ms, Triple t);
    bool receive(int series, const Reply& reply, uint32_t now);
};
} // namespace thermal
