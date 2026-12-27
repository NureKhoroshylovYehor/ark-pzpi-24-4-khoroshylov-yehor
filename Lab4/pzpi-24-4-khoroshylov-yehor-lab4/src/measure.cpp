#include "thermal.hpp"
#include <cmath>
#include <cctype>

namespace thermal {
bool due(uint32_t now, uint32_t deadline) {
    return uint32_t(now - deadline) < 0x80000000u;
}

uint8_t crc8(const uint8_t* data, size_t length) {
    uint8_t crc = 0;
    while (length--) {
        crc ^= *data++;
        for (int bit = 0; bit < 8; ++bit)
            crc = (crc >> 1) ^ ((crc & 1) ? 0x8c : 0);
    }
    return crc;
}

string hexRom(const Rom& rom) {
    const char* digits = "0123456789ABCDEF";
    string s;
    for (uint8_t byte : rom) {
        s += digits[byte >> 4];
        s += digits[byte & 15];
    }
    return s;
}

bool parseRom(const string& text, Rom& result) {
    if (text.size() != 16) return false;
    Rom rom{};
    for (size_t i = 0; i < text.size(); ++i) {
        unsigned char c = text[i];
        if (!std::isxdigit(c)) return false;
        int v = std::isdigit(c) ? c - '0' : std::toupper(c) - 'A' + 10;
        rom[i / 2] = (rom[i / 2] << 4) | v;
    }
    if (rom[0] != 0x28 || crc8(rom.data(), 7) != rom[7]) return false;
    result = rom;
    return true;
}

Value decode(const Scratch& b) {
    if (crc8(b.data(), 8) != b[8] || b[4] != 0x7f) return {};
    int raw = (int(b[1]) << 8) | b[0];
    if (raw & 0x8000) raw -= 65536;
    double t = raw / 16.0;
    if (t < -55 || t > 125) return {};
    return t;
}

Point sample(int seq, int ms, Triple t) {
    int flags = 0;
    for (int i = 0; i < 3; ++i) {
        if (!t[i] || !std::isfinite(*t[i]) || *t[i] < -55 || *t[i] > 125) {
            t[i].reset();
            flags |= 1 << i;
        }
    }
    return {seq, ms, t, flags};
}

static Value diff(Value x, Value y) {
    if (!x || !y) return {};
    return *x - *y;
}

Result Analysis::evaluate(const Point& p, const Job& job, const Settings& cfg) {
    Result r;
    r.d = diff(p.t[0], p.t[1]);
    r.h = diff(p.t[0], p.t[2]);
    r.k = diff(p.t[1], p.t[2]);
    int dt = p.ms - prev.ms;
    bool adjacent = prev.seq && p.seq == prev.seq + 1 &&
                    dt > 0 && dt < 2 * job.interval;
    if (adjacent) {
        for (int i = 0; i < 3; ++i) {
            auto change = diff(p.t[i], prev.t[i]);
            if (change) r.rate[i] = *change * 1000.0 / dt;
        }
    }
    prev = p;
    char current = '-';
    if (!job.impact) r.contact = "no_impact";
    else if (p.ms < *job.impact) r.contact = "waiting";
    else if (p.flags) r.contact = "gap";
    else if (!h0) {
        h0 = r.h;
        k0 = r.k;
        r.contact = "baseline";
    } else {
        double a = std::abs(*r.h - *h0);
        double b = std::abs(*r.k - *k0);
        r.deltaA = a;
        r.deltaB = b;
        if (a < cfg.low && b > cfg.high) current = 'A';
        if (b < cfg.low && a > cfg.high) current = 'B';
        r.contact = current == '-' ? "ok" : "watch";
    }
    if (!adjacent || current != suspect || current == '-') streak = 0;
    suspect = current;
    if (current != '-') ++streak;
    r.suspect = suspect;
    r.streak = streak;
    if (streak >= 3) {
        r.warning = suspect;
        r.contact = "inspect";
    }
    return r;
}
} // namespace thermal
