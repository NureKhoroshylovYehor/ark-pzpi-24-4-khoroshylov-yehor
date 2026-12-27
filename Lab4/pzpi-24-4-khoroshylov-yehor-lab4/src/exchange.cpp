#include "thermal.hpp"
#include <ArduinoJson.h>
#include <algorithm>

namespace thermal {
bool parseJob(const string& body, Job& result) {
    JsonDocument d;
    if (deserializeJson(d, body) || !d["id"].is<int>() ||
        !d["intervalMs"].is<int>() || !d["expectedCount"].is<int>() ||
        !d["source"].is<const char*>() || !d["addresses"].is<const char*>() ||
        !d["impactMs"].is<JsonVariant>() ||
        !(d["impactMs"].isNull() || d["impactMs"].is<int>())) return false;
    Job j;
    j.id = d["id"].as<int>();
    j.interval = d["intervalMs"].as<int>();
    j.count = d["expectedCount"].as<int>();
    j.source = d["source"].as<string>();
    j.addresses = d["addresses"].as<string>();
    if (!d["impactMs"].isNull()) j.impact = d["impactMs"].as<int>();
    result = j;
    return true;
}

bool Outbox::append(int id, const Point& p) {
    if (full() || id <= 0 || (used && id != series)) return false;
    if (used && (p.seq <= values[used - 1].seq || p.ms <= values[used - 1].ms))
        return false;
    series = id;
    values[used++] = p;
    return true;
}

string Outbox::packet(size_t limit) {
    // Нові відліки не змінюють межі пакета, що очікує підтвердження.
    if (!sent) sent = std::min(limit, used);
    if (!sent) return "";
    string body = "[";
    const char* names[] = {"aC", "bC", "cC"};
    for (size_t i = 0; i < sent; ++i) {
        const Point& p = values[i];
        JsonDocument d;
        d["seq"] = p.seq;
        d["elapsedMs"] = p.ms;
        for (int j = 0; j < 3; ++j) {
            if (p.t[j]) d[names[j]] = *p.t[j];
            else d[names[j]] = nullptr;
        }
        d["qualityFlags"] = p.flags;
        if (d.overflowed()) return "";
        if (i) body += ',';
        string item;
        serializeJson(d, item);
        body += item;
    }
    return body + "]";
}

bool Outbox::confirm(int id, const string& response) {
    JsonDocument doc;
    if (id != series || !sent || deserializeJson(doc, response)) return false;
    auto list = doc["accepted"].as<JsonArrayConst>();
    if (!list || !list.size() || list.size() > sent) return false;
    bool remove[120]{};
    for (JsonVariantConst v : list) {
        if (!v.is<int>()) return false;
        size_t i = 0;
        while (i < sent && values[i].seq != v.as<int>()) ++i;
        if (i == sent || remove[i]) return false;
        remove[i] = true;
    }
    // Змінюємо чергу тільки після перевірки всіх номерів.
    size_t keep = 0;
    for (size_t i = 0; i < used; ++i)
        if (!remove[i]) values[keep++] = values[i];
    used = keep;
    sent = 0;
    return true;
}

bool Retry::ready(uint32_t now) const {
    return blocked.empty() && (!failures || due(now, next));
}

void Retry::fail(const Settings& cfg, uint32_t now, const Reply& reply) {
    int s = reply.status;
    if (s <= 0 || s == 408 || s == 429 || s >= 500 || s == 200) {
        if (++failures > cfg.retries) blocked = "retry_limit";
        else next = now + std::min(60000, cfg.delayMs << (failures - 1));
    } else {
        blocked = "http_" + std::to_string(s);
        if (s == 409) {
            JsonDocument d;
            if (!deserializeJson(d, reply.body)) {
                if (d["code"] == "closed") blocked = "closed";
                if (d["code"] == "different_value") blocked = "different_value";
            }
        }
    }
}
} // namespace thermal
