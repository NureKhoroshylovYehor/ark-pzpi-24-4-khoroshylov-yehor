#include "thermal.hpp"
#include <ArduinoJson.h>
#include <cmath>
#include <iostream>
#include <stdexcept>

bool controlExample();
using namespace thermal;
namespace {
int passed = 0;
string group;
void expect(bool ok, const string& label) {
    if (!ok) throw std::runtime_error(group + ": " + label);
    std::cout << ++passed << " [" << group << "] " << label << '\n';
}
const string sim = "SIM-A,SIM-B,SIM-C";
const Triple base{22,22,21}, a{22,25,21}, b{25,22,21}, gap{22,Value{},21};
Settings simulated() {
    Settings c;
    c.serial = "SIM-01";
    c.address = {"SIM-A","SIM-B","SIM-C"};
    c.host = "127.0.0.1";
    c.key.assign(40, 'x');
    return c;
}
string makeRom(int n) {
    Rom r{0x28, (uint8_t)n, 2, 3, 4, 5, 6};
    r[7] = crc8(r.data(), 7);
    return hexRom(r);
}
Reply active(int count = 30) {
    return {200, R"({"id":9,"source":"simulated","addresses":"SIM-A,SIM-B,SIM-C",)"
                 R"("impactMs":0,"intervalMs":2000,"expectedCount":)" +
                 std::to_string(count) + "}"};
}
void math() {
    group = "math";
    Settings cfg;
    Analysis calc;
    Job j{9, 2000, 10, "simulated", sim, 0};
    auto r = calc.evaluate(sample(1, 0, base), j, cfg);
    expect(!r.rate[0] && r.d == 0 && r.h == 1 && r.k == 1, "baseline");
    r = calc.evaluate(sample(2, 2000, {23,22.5,21}), j, cfg);
    expect(r.rate[0] == 0.5 && r.rate[1] == 0.25 && r.rate[2] == 0, "first speeds");
    r = calc.evaluate(sample(3, 4000, {25,24,21}), j, cfg);
    expect(r.rate[0] == 1 && r.d == 1 && r.h == 4 && r.k == 3, "1 4 3 and speed 1");
    r = calc.evaluate(sample(4, 4000, base), j, cfg);
    expect(!r.rate[0], "zero dt");
    r = calc.evaluate(sample(5, 3500, a), j, cfg);
    expect(!r.rate[1], "negative dt");
    r = calc.evaluate(sample(7, 5500, b), j, cfg);
    expect(!r.rate[0], "sequence gap");
    r = calc.evaluate(sample(8, 7500, gap), j, cfg);
    expect(!r.d && r.h == 1 && !r.k && !r.rate[1], "only available pairs");
    r = calc.evaluate(sample(9, 9500, base), j, cfg);
    expect(!r.rate[1] && r.rate[0] == 0, "no carry-over after null");
    r = calc.evaluate(sample(10, 12000, {24.5,22,21}), j, cfg);
    expect(r.rate[0] == 1, "actual dt 2500");
    expect(controlExample(), "compiled example");
}
void contact() {
    group = "contact";
    Settings c;
    Job j{9, 2000, 10, "simulated", sim, 0};
    auto run = [&](std::initializer_list<Triple> rows) {
        Result r;
        Analysis calc;
        int i = 0;
        for (auto t : rows) {
            r = calc.evaluate(sample(i + 1, i * 2000, t), j, c);
            ++i;
        }
        return r;
    };
    expect(run({base,base,base,base}).streak == 0, "normal");
    auto r = run({base,a});
    expect(r.streak == 1 && r.warning == '-', "one A");
    r = run({base,a,a});
    expect(r.streak == 2 && r.warning == '-', "two A");
    r = run({base,a,a,a});
    expect(r.warning == 'A' && r.deltaA == 0 && r.deltaB == 3, "third A");
    expect(run({base,b,b,b}).warning == 'B', "third B");
    expect(run({base,a,a,base,a}).streak == 1, "reset on normal");
    expect(run({base,a,a,gap,a}).streak == 1, "reset on null");
    expect(run({base,a,a,b}).streak == 1, "swap point");
    expect(run({base,a,b,b,b}).warning == 'B', "new streak B");
    expect(run({base,{22.5,25,21}}).streak == 0, "equal low");
    expect(run({base,{22,24,21}}).streak == 0, "equal high");
    expect(run({base,{23,26,22}}).suspect == 'A', "ambient correction");
    expect(run({base,{22,19,21}}).suspect == 'A', "absolute cooling");
    Analysis calc;
    calc.evaluate(sample(1,0,base), j, c);
    calc.evaluate(sample(2,2000,a), j, c);
    expect(calc.evaluate(sample(4,6000,a), j, c).streak == 1, "skipped seq");
    expect(calc.evaluate(sample(5,10000,a), j, c).streak == 1, "two periods");
    c.high = 3.2;
    expect(run({base,a,a,a}).warning == '-', "configured high");
    c.high = 2;
    j.impact = 2000;
    expect(run({base}).contact == "waiting", "before impact");
    expect(run({base,gap,a}).contact == "baseline", "first usable after impact");
    j.impact.reset();
    r = run({base,a,a,a});
    expect(r.warning == '-' && r.contact == "no_impact" && r.h == 1, "unknown impact");
}
void sensors() {
    group = "sensor";
    for (int mask = 0; mask < 8; ++mask) {
        Triple t = base;
        for (int i = 0; i < 3; ++i) if (mask & (1 << i)) t[i].reset();
        expect(sample(1,0,t).flags == mask, "flags " + std::to_string(mask));
    }
    expect(sample(1,0,{0,-55,125}).flags == 0, "zero and limits");
    expect(sample(1,0,{-55.01,125.01,NAN}).flags == 7, "range and NaN");
    Scratch bytes{0x50,0x05,0x4b,0x46,0x7f,0xff,0x0c,0x10,0x1c};
    expect(decode(bytes) == 85, "known scratchpad CRC");
    bytes[1] ^= 1;
    expect(!decode(bytes), "bad CRC");
    bytes[0] = 0x5e; bytes[1] = 0xff; bytes[8] = crc8(bytes.data(), 8);
    expect(decode(bytes) == -10.125, "negative scratchpad");
    bytes[4] = 0x1f; bytes[8] = crc8(bytes.data(), 8);
    expect(!decode(bytes), "wrong resolution");
    Rom rom;
    expect(parseRom(makeRom(1), rom) && hexRom(rom) == makeRom(1), "ROM bytes");
    expect(!parseRom("28aa", rom) && !parseRom("28ZZ123456789012", rom), "ROM format");
    expect(!parseRom("2800000000000000", rom), "ROM CRC");
    expect(due(12, 0xfffffff0u) && !due(0xfffffff0u, 12), "millis rollover");
}
void settings() {
    group = "settings";
    auto c = simulated();
    expect(c.validate(true).empty(), "model");
    c.host = "lab.example.org";
    c.serial = "ESP-84";
    c.ssid = "Test laboratory";
    c.password.assign(12, 'z');
    c.address = {makeRom(1), makeRom(2), makeRom(3)};
    expect(c.validate(false).empty(), "real configuration");
    auto check = [&](string setting, string error) {
        auto copy = c;
        expect(copy.edit("SET " + setting) && copy.validate(false) == error, setting);
    };
    check("interval 999", "schedule");
    check("interval 60001", "schedule");
    check("interval 1000", "");
    check("interval 60000", "");
    check("count 0", "schedule");
    check("count 10000", "");
    check("count 10001", "schedule");
    check("host localhost", "host");
    check("host https://host/path", "host");
    check("port 65536", "port");
    check("mode other", "mode");
    check("retries 9", "retry");
    check("delay 0", "retry");
    check("low 0", "thresholds");
    check("low 2", "thresholds");
    check("high 0.3", "thresholds");
    expect(!c.edit("SET count 2x") && !c.edit("SET low nan"), "bad numeric syntax");
    expect(!c.edit("MAP D " + makeRom(1)), "unknown channel");
    auto copy = c;
    expect(copy.edit("MAP A " + makeRom(2)) && copy.validate(false) == "duplicate",
           "duplicate ROM");
    expect(c.encode().find(c.key) == string::npos &&
           c.encode().find(c.password) == string::npos, "redaction");
    Settings fresh;
    expect(fresh.restore(c.encode(true), false) && fresh.encode() == c.encode() &&
           fresh.key == c.key, "round trip");
    expect(!fresh.restore("{}", false) && fresh.serial == c.serial, "bad storage ignored");
    Job j{9, 2000, 3, "real", c.addresses(), 4000};
    expect(j.matches(c, false), "matching job");
    j.impact = 4001;
    expect(!j.matches(c, false), "impact outside plan");
    j.impact.reset();
    j.addresses = makeRom(2) + "," + makeRom(1) + "," + makeRom(3);
    expect(!j.matches(c, false), "wrong role order");
}
void commands() {
    group = "control";
    Device d(true);
    d.cfg = simulated();
    d.cfg.interval = 5000;
    expect(d.command("CHECK") == "ok" && d.command("SHOW") == d.cfg.encode(), "serial");
    expect(d.command("START 9", true, false) == "denied", "unauthorized BLE");
    expect(d.command("SET interval 3000", true) == "denied", "BLE cannot edit");
    d.command("SET mode local");
    expect(d.command("START 9", true) == "denied", "local only");
    d.command("SET mode dual");
    expect(d.command("START 0") == "bad_id", "bad id");
    d.command("START 8");
    expect(d.activate(active()) == "mismatch" && !d.running, "other series");
    d.command("START 9");
    expect(d.activate({404,""}) == "no_job", "idle API");
    d.command("START 9");
    expect(d.activate(active(), false) == "sensors", "preflight");
    d.command("START 9");
    expect(d.command("STOP") == "cancelled" && d.activate(active()) == "cancelled",
           "cancel pending");
    expect(d.command("START 9", true) == "checking" && d.activate(active(4)) == "started" &&
           d.job.count == 4 && d.job.interval == 2000, "server priority");
    d.record(0, base);
    expect(d.command("START 9", true) == "already_running" && d.last.seq == 1,
           "idempotent start");
    expect(d.command("START 10") == "busy" && d.command("RESET YES") == "busy" &&
           d.command("SET count 3") == "busy", "locked during run");
    expect(d.command("STATUS", true).find("seq=1 q=1") != string::npos, "BLE status");
    expect(d.command("STOP", true) == "stopped" && !d.record(2000, a), "BLE stop");
    expect(d.command("START 10") == "busy", "locked until ACK");
    d.queue.packet();
    d.receive(9, {200,R"({"accepted":[1]})"}, 0);
    expect(d.command("START 9") == "already_done", "no reset after stop");
    expect(d.command("RESET") == "confirm_RESET_YES" && d.cfg.interval == 5000 &&
           d.command("RESET YES") == "reset" && d.cfg.interval == 2000, "confirmed reset");
    auto job = active();
    Job j;
    job.body.replace(job.body.find(":0,"), 3, ":null,");
    expect(parseJob(job.body,j) && !j.impact, "JSON null impact");
    j.source = "real";
    expect(!j.matches(simulated(), true), "reject physical job");
    expect(!parseJob(R"({"id":9})", j), "incomplete JSON");
}
void outbox() {
    group = "queue";
    Outbox q;
    expect(q.size() == 0 && q.packet().empty(), "empty");
    q.append(1, sample(1,0,base));
    q.append(1, sample(2,2000,{Value{},0,-1}));
    string packet = q.packet();
    expect(packet == R"([{"seq":1,"elapsedMs":0,"aC":22,"bC":22,"cC":21,"qualityFlags":0},{"seq":2,"elapsedMs":2000,"aC":null,"bC":0,"cC":-1,"qualityFlags":1}])",
           "exact JSON with null and zero");
    expect(!q.append(2, sample(3,4000,base)), "only one series");
    q.append(1, sample(3,4000,base));
    expect(q.packet() == packet && q.size() == 3, "retry frozen packet");
    expect(!q.confirm(2,R"({"accepted":[1]})"), "foreign ACK");
    expect(!q.confirm(1,R"({"accepted":[1,3]})") && q.size() == 3, "unsent seq");
    expect(!q.confirm(1,R"({"accepted":[2,2]})") && !q.confirm(1,"{}"), "malformed ACK");
    expect(q.confirm(1,R"({"accepted":[2]})") && q.size() == 2, "partial ACK");
    expect(q.packet().find("\"seq\":2") == string::npos &&
           q.confirm(1,R"({"accepted":[3,1]})") && !q.size(), "unordered ACK");
    Device d(true);
    d.cfg = simulated();
    d.command("START 9");
    d.activate(active(121));
    for (int i = 0; i < 120; ++i) d.record(2000*i,base);
    string before = d.queue.packet();
    JsonDocument arr;
    expect(d.queue.full() && !deserializeJson(arr,before) && arr.size() == 120 &&
           arr[119]["elapsedMs"] == 238000, "all 120");
    expect(!d.record(240000,base) && d.reason == "queue_full" &&
           before == d.queue.packet() && d.last.seq == 120, "stop without overwrite");
    JsonDocument ack;
    for (int i = 1; i <= 120; ++i) ack["accepted"].add(i);
    string all;
    serializeJson(ack, all);
    expect(d.receive(9, {200, all}, 240000) && !d.queue.size() && d.reason == "queue_full",
           "drain with reason");
    Retry r;
    r.fail(d.cfg, 0xffffff00u, {503,""});
    expect(!r.ready(743) && r.ready(744), "retry wrap");
    r.fail(d.cfg,744,{0,""});
    r.fail(d.cfg,2744,{0,""});
    r.fail(d.cfg,6744,{0,""});
    expect(r.blocked == "retry_limit", "bounded retry");
    for (int code : {400,401,403,404}) {
        Retry x;
        x.fail(d.cfg,0,{code,""});
        expect(!x.ready(60000), "block " + std::to_string(code));
    }
    for (string code : {"closed","different_value"}) {
        Retry x;
        x.fail(d.cfg,0,{409,"{\"code\":\"" + code + "\"}"});
        expect(x.blocked == code, code);
    }
}
} // namespace

int main() {
    try {
        math(); contact(); sensors(); settings(); commands(); outbox();
        std::cout << "PASS " << passed << '\n';
    } catch (const std::exception& e) {
        std::cerr << "FAIL " << e.what() << '\n';
        return 1;
    }
}
