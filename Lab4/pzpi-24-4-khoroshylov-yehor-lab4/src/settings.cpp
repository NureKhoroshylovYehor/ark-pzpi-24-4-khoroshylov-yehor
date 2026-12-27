#include "thermal.hpp"
#include <ArduinoJson.h>
#include <algorithm>
#include <cctype>
#include <cstdlib>
#include <cmath>
#include <climits>
#include <cerrno>

namespace thermal {
static bool hostName(const string& s) {
    if (s.empty() || s.size() > 253 || s.find('.') == string::npos ||
        !std::isalpha((unsigned char)s.back())) return false;
    int length = 0;
    char prev = 0;
    for (unsigned char c : s) {
        if (c == '.') {
            if (!length || prev == '-') return false;
            length = 0;
        } else {
            if (!std::isalnum(c) && (c != '-' || !length)) return false;
            if (++length > 63) return false;
        }
        prev = c;
    }
    return length > 0;
}

static bool schedule(int interval, int count) {
    return interval >= 1000 && interval <= 60000 && count >= 1 && count <= 10000;
}

string Settings::addresses() const {
    return address[0] + "," + address[1] + "," + address[2];
}

string Settings::validate(bool model) const {
    if (!schedule(interval, count)) return "schedule";
    if (!(low > 0 && low < high && high < 360)) return "thresholds";
    if (retries < 0 || retries > 8 || delayMs < 250 || delayMs > 60000)
        return "retry";
    if (mode != "local" && mode != "dual") return "mode";
    if (port < 1 || port > 65535) return "port";
    if (key.size() < 32 || key.size() > 128 ||
        !std::all_of(key.begin(), key.end(), [](char c){ return c >= '!' && c <= '~'; }))
        return "key";
    if (model) {
        if (host != "localhost" && host != "127.0.0.1") return "host";
        if (serial != "SIM-01" || addresses() != "SIM-A,SIM-B,SIM-C") return "sim";
        return "";
    }
    if (!hostName(host)) return "host";
    if (ssid.empty() || ssid.size() > 32 || password.size() < 8 ||
        password.size() > 63) return "wifi";
    if (serial.empty() || serial.size() > 48 || serial == "SIM-01" ||
        !std::all_of(serial.begin(), serial.end(), [](unsigned char c){
            return std::isalnum(c) || c == '-' || c == '_';
        })) return "serial";
    for (int i = 0; i < 3; ++i) {
        Rom rom;
        if (!parseRom(address[i], rom) || hexRom(rom) != address[i]) return "rom";
        for (int j = 0; j < i; ++j)
            if (address[i] == address[j]) return "duplicate";
    }
    return "";
}

bool Job::matches(const Settings& cfg, bool model) const {
    return id > 0 && source == (model ? "simulated" : "real") &&
           addresses == cfg.addresses() && schedule(interval, count) &&
           (!impact || (*impact >= 0 && *impact <= (count - 1) * interval));
}

static bool integer(const string& s, int& out) {
    if (s.empty() || s.find_first_not_of("0123456789") != string::npos) return false;
    errno = 0;
    long x = std::strtol(s.c_str(), nullptr, 10);
    if (errno || x > INT_MAX) return false;
    out = (int)x;
    return true;
}

static bool number(const string& s, double& out) {
    char* end;
    double x = std::strtod(s.c_str(), &end);
    if (s.empty() || end != s.data() + s.size() || !std::isfinite(x)) return false;
    out = x;
    return true;
}

bool Settings::edit(const string& text) {
    if (text.size() < 7 || text.find_first_of("\r\n") != string::npos ||
        text.find('\0') != string::npos) return false;
    if (text.compare(0, 4, "MAP ") == 0) {
        int i = text[4] - 'A';
        Rom rom;
        if (i < 0 || i > 2 || text[5] != ' ' || !parseRom(text.substr(6), rom))
            return false;
        address[i] = hexRom(rom);
        return true;
    }
    if (text.compare(0, 4, "SET ")) return false;
    auto pos = text.find(' ', 4);
    if (pos == string::npos || pos + 1 == text.size()) return false;
    string field = text.substr(4, pos - 4), value = text.substr(pos + 1);
    if (field == "host") host = value;
    else if (field == "ssid") ssid = value;
    else if (field == "password") password = value;
    else if (field == "key") key = value;
    else if (field == "serial") serial = value;
    else if (field == "mode") mode = value;
    else if (field == "port") return integer(value, port);
    else if (field == "interval") return integer(value, interval);
    else if (field == "count") return integer(value, count);
    else if (field == "retries") return integer(value, retries);
    else if (field == "delay") return integer(value, delayMs);
    else if (field == "low") return number(value, low);
    else if (field == "high") return number(value, high);
    else return false;
    return true;
}

string Settings::encode(bool secrets) const {
    JsonDocument d;
    d["v"] = 1;
    d["host"] = host; d["port"] = port; d["serial"] = serial;
    d["interval"] = interval; d["count"] = count;
    d["low"] = low; d["high"] = high; d["mode"] = mode;
    d["retries"] = retries; d["delay"] = delayMs;
    for (const string& a : address) d["rom"].add(a);
    if (secrets) {
        d["ssid"] = ssid;
        d["password"] = password;
        d["key"] = key;
    }
    string result;
    if (!d.overflowed()) serializeJson(d, result);
    return result;
}

bool Settings::restore(const string& data, bool model) {
    JsonDocument d;
    if (deserializeJson(d, data) || d["v"] != 1 || d["rom"].size() != 3)
        return false;
    Settings next;
    next.host = d["host"] | "";
    next.port = d["port"] | 0;
    next.serial = d["serial"] | "";
    next.interval = d["interval"] | 0;
    next.count = d["count"] | 0;
    next.low = d["low"] | 0.0;
    next.high = d["high"] | 0.0;
    next.mode = d["mode"] | "";
    next.retries = d["retries"] | -1;
    next.delayMs = d["delay"] | 0;
    for (int i = 0; i < 3; ++i) next.address[i] = d["rom"][i] | "";
    next.ssid = d["ssid"] | "";
    next.password = d["password"] | "";
    next.key = d["key"] | "";
    if (model && next.key.empty()) next.key = key;
    if (!next.validate(model).empty()) return false;
    *this = next;
    return true;
}
} // namespace thermal
