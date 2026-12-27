#include <Arduino.h>
#include <OneWire.h>
#include <WiFi.h>
#include <WiFiClientSecure.h>
#include <HTTPClient.h>
#include <Preferences.h>
#include <NimBLEDevice.h>
#include <esp_system.h>
#include <esp_sntp.h>
#include <mbedtls/x509_crt.h>
#include <atomic>
#include <ctime>
#include "thermal.hpp"

using namespace thermal;
namespace {
constexpr int dataPin = 4;
constexpr char serviceId[] = "715b0084-1160-4d44-9c36-6ef94c404001";
constexpr char commandId[] = "715b0084-1160-4d44-9c36-6ef94c404002";
constexpr char statusId[]  = "715b0084-1160-4d44-9c36-6ef94c404003";
Device node(false);
OneWire bus(dataPin);
Rom channels[3];
Preferences prefs;
string ca, caBuffer, line;
bool caInput = false, discard = false, changed = false;
bool converting = false, present = false;
uint32_t startTime, conversionTime, nextCycle, wifiDeadline;
int wifiAttempts = 0;
bool scanning = false, wasMissing = false;
std::atomic<bool> timeSet{false};
std::atomic<uint32_t> pairingStart{0};
std::atomic<bool> pairing{false};
std::atomic<int> peer{-1};
QueueHandle_t work, done, commands;
NimBLECharacteristic* stateChar = nullptr;

struct Work {
    Settings cfg;
    string root, body;
    int id = 0;
    bool get = false;
    Reply reply;
};
// Від сигналу work до сигналу done до transfer звертається лише мережева задача.
Work transfer;
bool waiting = false;

bool selectSensor(const Rom& rom) {
    if (!bus.reset()) return false;
    bus.select(rom.data());
    return true;
}

Value readSensor(const Rom& rom) {
    if (!selectSensor(rom)) return {};
    bus.write(0xbe);
    Scratch bytes;
    bus.read_bytes(bytes.data(), bytes.size());
    return decode(bytes);
}

bool scan(bool print) {
    bool seen[3]{};
    Rom rom{};
    bus.reset_search();
    while (bus.search(rom.data())) {
        if (rom[0] != 0x28 || crc8(rom.data(), 7) != rom[7]) continue;
        string s = hexRom(rom);
        if (print) Serial.println(s.c_str());
        for (int i = 0; i < 3; ++i) {
            if (s == node.cfg.address[i]) {
                seen[i] = true;
                channels[i] = rom;
            }
        }
    }
    return seen[0] && seen[1] && seen[2];
}

bool prepareSensors() {
    if (!scan(false)) return false;
    for (const auto& rom : channels) {
        if (!selectSensor(rom)) return false;
        bus.write(0x4e);
        bus.write(75);
        bus.write(70);
        bus.write(0x7f); // 12 біт, без запису в EEPROM.
        if (!readSensor(rom)) return false;
    }
    return true;
}

void publish(const string& event) {
    string text = event + " " + node.status();
    Serial.println(text.c_str());
    stateChar->setValue(text);
    if (peer.load() >= 0) stateChar->notify();
}

void measure(uint32_t now) {
    if (!node.running) { converting = false; return; }
    if (!converting && due(now, nextCycle)) {
        conversionTime = now;
        if (node.last.seq == 0) startTime = now;
        nextCycle = now + node.job.interval;
        present = bus.reset();
        if (present) {
            bus.skip();
            bus.write(0x44); // Спільна команда Convert T.
        }
        converting = true;
    }
    if (!converting || uint32_t(now - conversionTime) < 750) return;
    Triple t{};
    if (present && bus.read_bit()) {
        for (int i = 0; i < 3; ++i) t[i] = readSensor(channels[i]);
    }
    converting = false;
    node.record(int(conversionTime - startTime), t);
    string event = node.running ? "sample" : node.reason;
    if (node.result.warning != '-') event = string("inspect_") + node.result.warning;
    publish(event);
}

Reply request(Work& w) {
    WiFiClientSecure client;
    client.setCACert(w.root.c_str());
    client.setHandshakeTimeout(8);
    HTTPClient http;
    string path = w.get ? "/api/device/active" :
        "/api/series/" + std::to_string(w.id) + "/measurements";
    string url = "https://" + w.cfg.host + ":" + std::to_string(w.cfg.port) + path;
    if (!http.begin(client, url.c_str())) return {};
    http.setConnectTimeout(4000);
    http.setTimeout(6000);
    http.addHeader("X-Device-Key", w.cfg.key.c_str());
    http.addHeader("Content-Type", "application/json");
    int code = w.get ? http.GET() :
        http.POST(reinterpret_cast<uint8_t*>(w.body.data()), w.body.size());
    Reply result{code, ""};
    if (code > 0 && http.getSize() <= 4096) result.body = http.getString().c_str();
    http.end();
    return result;
}

void networkTask(void*) {
    uint8_t signal;
    for (;;) {
        if (xQueueReceive(work, &signal, portMAX_DELAY) == pdTRUE) {
            transfer.reply = request(transfer);
            xQueueSend(done, &signal, portMAX_DELAY);
        }
    }
}

void connectStation() {
    wifiAttempts = 0;
    wasMissing = false;
    wifiDeadline = millis() + 12000;
    WiFi.begin(node.cfg.ssid.c_str(), node.cfg.password.c_str());
}

void network(uint32_t now) {
    uint8_t signal = 1;
    if (waiting && xQueueReceive(done, &signal, 0) == pdTRUE) {
        waiting = false;
        if (transfer.get) {
            bool ready = node.requested && transfer.reply.status == 200 && prepareSensors();
            string event = node.activate(transfer.reply, ready);
            if (node.running) {
                if (prefs.putInt("last", node.job.id) != sizeof(int)) {
                    node.running = false;
                    event = node.reason = "nvs_error";
                } else {
                    nextCycle = millis();
                    converting = false;
                    measure(millis());
                }
            }
            publish(event);
        } else {
            bool ok = node.receive(transfer.id, transfer.reply, now);
            publish(ok ? "ack" : node.retry.blocked.empty() ? "retry" : node.retry.blocked);
        }
        transfer = Work{};
    }
    if (changed || node.cfg.ssid.empty()) return;
    if (scanning && WiFi.scanComplete() != WIFI_SCAN_RUNNING) {
        int found = WiFi.scanComplete();
        scanning = false;
        if (found == 0) wasMissing = true;
        if (found > 0 && wasMissing && WiFi.status() != WL_CONNECTED) {
            wasMissing = false;
            wifiAttempts = 0;
            wifiDeadline = now;
        }
        WiFi.scanDelete();
    }
    if (WiFi.status() != WL_CONNECTED) {
        if (scanning || !due(now, wifiDeadline)) return;
        if (wifiAttempts < node.cfg.retries) {
            ++wifiAttempts;
            WiFi.reconnect();
            wifiDeadline = now + 12000 + node.cfg.delayMs;
        } else if (node.cfg.retries) {
            scanning = WiFi.scanNetworks(true, false, false, 150, 0,
                                        node.cfg.ssid.c_str()) == WIFI_SCAN_RUNNING;
            wifiDeadline = now + 5000;
        }
        return;
    }
    wasMissing = false;
    wifiAttempts = 0;
    wifiDeadline = now;
    if (waiting || !timeSet.load() || time(nullptr) < 1704067200 || ca.empty()) return;
    if (!node.requested && (!node.queue.size() || !node.retry.ready(now))) return;
    transfer.get = node.requested != 0;
    transfer.id = transfer.get ? node.requested : node.job.id;
    transfer.cfg = node.cfg;
    transfer.root = ca;
    if (!transfer.get) {
        transfer.body = node.queue.packet(30);
        if (transfer.body.empty()) {
            node.retry.blocked = "json_memory";
            publish("json_memory");
            return;
        }
    }
    waiting = xQueueSend(work, &signal, 0) == pdTRUE;
}

bool windowOpen() {
    return pairing.load() && uint32_t(millis() - pairingStart.load()) < 60000;
}

struct Connections : NimBLEServerCallbacks {
    void onConnect(NimBLEServer* s, ble_gap_conn_desc* d) override {
        if (!windowOpen() || peer.load() >= 0) s->disconnect(d->conn_handle);
        else NimBLEDevice::startSecurity(d->conn_handle);
    }
    void onAuthenticationComplete(ble_gap_conn_desc* d) override {
        if (!windowOpen() || !d->sec_state.encrypted || !d->sec_state.authenticated) {
            NimBLEDevice::getServer()->disconnect(d->conn_handle);
            return;
        }
        peer.store(d->conn_handle);
        pairing.store(false);
    }
    void onDisconnect(NimBLEServer*, ble_gap_conn_desc* d) override {
        if (peer.load() == d->conn_handle) peer.store(-1);
    }
};

struct Input {
    int peerId;
    char text[21];
};
struct Receiver : NimBLECharacteristicCallbacks {
    void onWrite(NimBLECharacteristic* c, ble_gap_conn_desc* d) override {
        if (d->conn_handle != peer.load() || !d->sec_state.authenticated ||
            !d->sec_state.encrypted) return;
        string value = c->getValue();
        if (value.size() > 20 || value.find('\0') != string::npos) return;
        Input in{d->conn_handle, {}};
        memcpy(in.text, value.data(), value.size());
        xQueueSend(commands, &in, 0);
    }
};

void initBle() {
    NimBLEDevice::init("Thermal-84");
    NimBLEDevice::setSecurityAuth(false, true, true);
    NimBLEDevice::setSecurityIOCap(BLE_HS_IO_DISPLAY_ONLY);
    auto* server = NimBLEDevice::createServer();
    server->advertiseOnDisconnect(false);
    server->setCallbacks(new Connections());
    auto* service = server->createService(serviceId);
    auto* rx = service->createCharacteristic(commandId,
        NIMBLE_PROPERTY::WRITE | NIMBLE_PROPERTY::WRITE_ENC |
        NIMBLE_PROPERTY::WRITE_AUTHEN, 20);
    rx->setCallbacks(new Receiver());
    stateChar = service->createCharacteristic(statusId, NIMBLE_PROPERTY::READ |
        NIMBLE_PROPERTY::READ_ENC | NIMBLE_PROPERTY::READ_AUTHEN | NIMBLE_PROPERTY::NOTIFY);
    service->start();
    NimBLEDevice::getAdvertising()->addServiceUUID(serviceId);
}

void openWindow() {
    if (peer.load() >= 0 || node.cfg.mode != "dual") { publish("denied"); return; }
    uint32_t pin;
    do { pin = 100000 + esp_random() % 900000; } while (pin == 123456);
    NimBLEDevice::setSecurityPasskey(pin);
    pairingStart.store(millis());
    pairing.store(true);
    NimBLEDevice::getAdvertising()->start(60);
    Serial.printf("BLE PIN %06lu (60 s)\n", (unsigned long)pin);
}

bool saveSettings() {
    if (!node.cfg.validate(false).empty() || ca.empty()) return false;
    string data = node.cfg.encode(true);
    if (data.empty()) return false;
    return prefs.putString("settings", data.c_str()) == data.size();
}

void certificateLine(const string& s) {
    if (s == "CA END") {
        mbedtls_x509_crt crt;
        mbedtls_x509_crt_init(&crt);
        bool ok = caBuffer.find("-----BEGIN CERTIFICATE-----") == 0 &&
                  caBuffer.find("PRIVATE KEY") == string::npos &&
                  mbedtls_x509_crt_parse(&crt, (const uint8_t*)caBuffer.c_str(),
                                         caBuffer.size() + 1) == 0;
        mbedtls_x509_crt_free(&crt);
        if (ok && prefs.putString("ca", caBuffer.c_str()) == caBuffer.size()) {
            ca = caBuffer;
            publish("ca_saved");
        } else publish("bad_ca");
        caInput = false;
        caBuffer.clear();
    } else if (caBuffer.size() + s.size() > 3500 || s == "CA CANCEL") {
        caInput = false;
        caBuffer.clear();
        publish("ca_cancelled");
    } else caBuffer += s + "\n";
}

void handle(const string& s, bool ble) {
    if (!ble && caInput) { certificateLine(s); return; }
    if (!ble && (s == "HELP UA" || s == "HELP EN")) {
        Serial.println(s == "HELP UA" ?
            "SCAN пошук | MAP канал | CHECK перевірка | SAVE запис | PAIR зв’язок" :
            "SCAN sensors | MAP channel | CHECK settings | SAVE to NVS | PAIR phone");
        Serial.println(s == "HELP UA" ?
            "START id запуск | STOP зупинка | STATUS стан | RESUME повтор" :
            "START id begin | STOP stop | STATUS state | RESUME retry");
        return;
    }
    if (!ble && s == "CONNECT" && !changed && !node.cfg.ssid.empty() && !waiting) {
        connectStation();
        publish("connecting");
        return;
    }
    if (!ble && s == "PAIR" && !changed) { openWindow(); return; }
    if (!ble && !node.busy() && !waiting) {
        if (s == "SCAN") { publish(scan(true) ? "mapped" : "unmapped"); return; }
        if (s == "CA BEGIN") { caInput = true; caBuffer.clear(); return; }
        if (s == "SAVE") {
            if (!saveSettings()) { publish("save_error"); return; }
            Serial.println("saved");
            Serial.flush();
            ESP.restart();
            return;
        }
    }
    if (s.compare(0, 6, "START ") == 0 && !node.busy()) {
        if (waiting || caInput || changed) { publish("not_ready"); return; }
        if (ca.empty() || !timeSet.load() || WiFi.status() != WL_CONNECTED) {
            publish("check_tls_wifi");
            return;
        }
    }
    if (waiting && !node.busy() && s != "STATUS") { publish("busy"); return; }
    string event = node.command(s, ble, !ble || peer.load() >= 0);
    if (event == "reset") {
        if (!prefs.clear()) { changed = true; publish("nvs_error"); return; }
        ESP.restart();
        return;
    }
    if (event == "updated") changed = true;
    if (s == "SHOW" && !ble) { Serial.println(event.c_str()); return; }
    if (s == "STATUS") {
        if (!ble) Serial.printf("wifi=%d clock=%d ca=%d dirty=%d\n",
            WiFi.status() == WL_CONNECTED, timeSet.load(), !ca.empty(), changed);
        event = "status";
    }
    publish(event);
}

void serialInput() {
    for (int i = 0; i < 64 && Serial.available(); ++i) {
        char c = (char)Serial.read();
        if (c == '\r') continue;
        if (c == '\n') {
            if (discard) publish("line_too_long");
            else if (!line.empty()) handle(line, false);
            line.clear();
            discard = false;
        } else if (line.size() >= 255) discard = true;
        else line += c;
    }
}
} // namespace

void setup() {
    Serial.begin(115200);
    if (!prefs.begin("thermal84", false)) abort();
    node.cfg.restore(prefs.getString("settings", "").c_str(), false);
    node.job.id = prefs.getInt("last", 0);
    ca = prefs.getString("ca", "").c_str();
    work = xQueueCreate(1, 1);
    done = xQueueCreate(1, 1);
    commands = xQueueCreate(5, sizeof(Input));
    if (!work || !done || !commands) abort();
    WiFi.persistent(false);
    WiFi.mode(WIFI_STA);
    WiFi.setAutoReconnect(false);
    sntp_set_time_sync_notification_cb([](timeval*){ timeSet.store(true); });
    configTime(0, 0, "pool.ntp.org", "time.cloudflare.com");
    if (!node.cfg.ssid.empty()) connectStation();
    initBle();
    if (xTaskCreatePinnedToCore(networkTask, "https", 12288, nullptr, 1,
                                nullptr, 0) != pdPASS) abort();
    publish("ready");
}

void loop() {
    measure(millis());
    network(millis());
    serialInput();
    Input in{};
    if (xQueueReceive(commands, &in, 0) && in.peerId == peer.load()) handle(in.text, true);
    delay(1);
}
