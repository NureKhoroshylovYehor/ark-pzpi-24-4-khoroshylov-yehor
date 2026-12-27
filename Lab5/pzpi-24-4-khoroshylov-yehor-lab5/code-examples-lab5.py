"""ЛР5. Спільна перевірка Thermal, SIM-01 і SQLite на локальному ПК."""
import argparse
import csv
import json
import os
import secrets
import socket
import sqlite3
import subprocess as sp
import tempfile
import time
from contextlib import closing, contextmanager
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import ProxyHandler, Request, build_opener

ROOT = Path(__file__).resolve().parents[2]
PREFIX = "pzpi-24-4-khoroshylov-yehor-lab"
SERVER = ROOT / "Lab3" / (PREFIX + "3")
CLIENT = ROOT / "Lab4" / (PREFIX + "4")
DLL = SERVER / "bin/Debug/net10.0/Thermal.dll"
SIM = CLIENT / "build/thermal-sim"
HTTP = build_opener(ProxyHandler({}))


def check(ok, message):
    if not ok:
        raise ValueError(message)
    print("OK", message, flush=True)


def build():
    for directory, command in [
        (SERVER, ["dotnet", "restore"]),
        (SERVER, ["dotnet", "build", "--no-restore"]),
        (CLIENT, ["cmake", "-S", ".", "-B", "build"]),
        (CLIENT, ["cmake", "--build", "build", "-j", "4"]),
        (CLIENT, ["ctest", "--test-dir", "build", "--output-on-failure"]),
    ]:
        sp.run(command, cwd=directory, check=True)


def secret():
    return secrets.token_hex(24) + "Ab3!"


def query(db, sql, args=()):
    with closing(sqlite3.connect(db.as_uri() + "?mode=ro", uri=True)) as conn:
        return conn.execute(sql, args).fetchall()


class Stand:
    def __init__(self, folder):
        self.folder = folder
        self.db = folder / "thermal.db"
        self.base = {k: v for k, v in os.environ.items()
                     if not k.upper().startswith(("LAB_", "KESTREL__"))}
        self.env = dict(self.base, LAB_DEMO="1", LAB_DB=str(self.db),
                        LAB_KEY=secret(), LAB_OPERATOR=secret(),
                        LAB_ADMIN=secret(), LAB_REVIEWER=secret())
        with socket.socket() as sock:
            sock.bind(("127.0.0.1", 0))
            self.url = "http://127.0.0.1:" + str(sock.getsockname()[1])

    @contextmanager
    def running(self, database):
        self.tokens = {}
        env = dict(self.env, LAB_DB=str(database))
        with (self.folder / "server.log").open("ab") as log:
            proc = sp.Popen(["dotnet", DLL, "--urls", self.url], cwd=self.folder,
                            env=env, stdout=log, stderr=sp.STDOUT)
            try:
                for _ in range(240):
                    if proc.poll() is not None:
                        raise RuntimeError("Kestrel завершив роботу")
                    try:
                        with HTTP.open(self.url + "/openapi.json", timeout=3) as r:
                            spec = json.load(r)
                        break
                    except OSError:
                        time.sleep(0.1)
                else:
                    raise TimeoutError("Kestrel")
                with HTTP.open(self.url + "/swagger/index.html", timeout=5) as r:
                    check(b"swagger-ui" in r.read().lower() and
                          sum(map(len, spec["paths"].values())) == 42, "Swagger / 42")
                for role in ("operator", "reviewer", "admin"):
                    data = dict(login=role, password=env["LAB_" + role.upper()])
                    self.tokens[role] = self.api("auth/login", data, role=None)["accessToken"]
                yield
            finally:
                proc.terminate()
                try:
                    proc.wait(10)
                except sp.TimeoutExpired:
                    proc.kill()
                    proc.wait()

    def api(self, path, data=None, role="operator", status=200, method=None):
        headers = {"Content-Type": "application/json"}
        if role:
            headers["Authorization"] = "Bearer " + self.tokens[role]
        body = None if data is None else json.dumps(data).encode()
        req = Request(self.url + "/api/" + path, body, headers, method=method)
        try:
            with HTTP.open(req, timeout=10) as r:
                code, raw = r.status, r.read()
        except HTTPError as e:
            code, raw = e.code, e.read()
        if code != status:
            raise ValueError(f"{path}: HTTP {code}, очікувався {status}")
        if "format=csv" in path:
            return raw.decode("utf-8-sig")
        return json.loads(raw) if raw else None

    def client_env(self):
        return dict(self.base, LAB_URL=self.url, LAB_KEY=self.env["LAB_KEY"],
                    LAB_PROFILE=str(self.folder / "profile.json"))

    def sim(self, *args, commands=None):
        return sp.run([SIM, *map(str, args)], env=self.client_env(), text=True,
                      input=commands, capture_output=True, check=True, timeout=30).stdout

    def catalog(self):
        mid = self.api("materials", {"name": "Кераміка К"}, status=201)["id"]
        size = dict(materialId=mid, lengthMm=40, widthMm=20, thicknessMm=2.5)
        self.sample = self.api("samples", dict(code="P-84", geometry=size), status=201)["id"]
        row = self.api(f"samples/{self.sample}")
        check(row["code"] == "P-84" and size.items() <= row.items(), "P-84 / 40 × 20 × 2,5")
        self.device = next(d["id"] for d in self.api("devices")
                           if d["serial"] == "SIM-01" and d["enabled"])
        sensors = self.api(f"devices/{self.device}/sensors")
        check([s["address"] for s in sensors] == ["SIM-A", "SIM-B", "SIM-C"], "SIM-01 / ABC")

    def start(self, count=3, setup="Дві точки"):
        plan = dict(sampleId=self.sample, deviceId=self.device, source="simulated",
                    intervalMs=2000, expectedCount=count, impactMs=0, setup=setup,
                    method="Модельний вплив", pointA="Ліворуч", pointB="Праворуч",
                    contactOk=True)
        sid = self.api("series", plan, status=201)["id"]
        state = self.api(f"series/{sid}/start", method="POST")["state"]
        check(state == "recording", f"№ {sid} / recording")
        return sid

    def finish(self, sid, abort=False):
        path = f"series/{sid}/"
        self.api(path + ("finish?abort=true" if abort else "finish"), method="POST")
        report = self.api(path + "protocol")
        state = "interrupted" if abort else "completed"
        check(report["run"]["state"] == state, f"№ {sid} / {state}")
        return report


def control(lab, scenario="control", setup="Дві точки"):
    sid = lab.start(setup=setup)
    output = lab.sim("run", sid, scenario)
    report = lab.finish(sid)
    stats = lab.api(f"series/{sid}/statistics")
    curve = lab.api(f"series/{sid}/curve")
    check(stats == report["statistics"] and curve["points"] == report["points"],
          "curve / statistics / protocol")
    cycles = [json.loads(s) for s in output.splitlines() if s.startswith('{"seq"')]
    local = [(c["D"], c["H"], c["K"], c["speedA"]) for c in cycles]
    server = [(c["d"], c["h"], c["k"], c["speedA"]) for c in stats["cycles"]]
    expected = [(0, 1, 1, None), (0.5, 2, 1.5, 0.5), (1, 4, 3, 1)]
    check(local == server == expected, "SIM-01 / API: D, H, K, speedA")
    for key, values in zip("abc", [(22, 25, 70/3), (22, 24, 68.5/3), (21, 21, 21)]):
        check(tuple(stats[key][k] for k in ("min", "max", "mean")) == values,
              f"{key.upper()} min, max, mean = {values}")
    if scenario == "lost":
        packets = [s.split(" ", 2)[2] for s in output.splitlines() if s.startswith("POST ")]
        check(len(packets) == 2 and packets[0] == packets[1] and
              len(report["points"]) == 3, "Два однакові пакети / 3 записи")
    return sid, report


def outage(lab, realtime):
    sid = lab.start(30)
    if realtime:
        # Команди надходять до одного процесу. До ONLINE пакет не йде на сервер.
        with sp.Popen([SIM, "console"], text=True, stdin=sp.PIPE, stdout=sp.PIPE,
                      env=lab.client_env()) as proc:
            try:
                proc.stdin.write(f"BLE START {sid}\nOFFLINE\n")
                proc.stdin.flush()
                while True:
                    line = proc.stdout.readline()
                    if not line:
                        raise RuntimeError("SIM-01 не перейшов у режим OFFLINE")
                    if line.strip() == "offline":
                        break
                start = time.monotonic()
                for i in range(30):
                    time.sleep(max(0, start + 2*i - time.monotonic()))
                    proc.stdin.write("STEP\nFLUSH\n")
                    proc.stdin.flush()
                    point = json.loads(proc.stdout.readline())
                    state = proc.stdout.readline()
                    if point["pending"] != i+1 or f"q={i+1} " not in state:
                        raise ValueError("Невідповідність довжини черги")
                    print(f"STEP {point['ms']} ms pending={point['pending']}")
                time.sleep(max(0, start + 60 - time.monotonic()))
                count = query(lab.db, "SELECT COUNT(*) FROM Measurements WHERE SeriesId=?", (sid,))
                check(count == [(0,)], "До ONLINE в базі 0 відліків")
                print(f"OFFLINE {time.monotonic() - start:.3f} s")
                output, _ = proc.communicate("ONLINE\nFLUSH\nQUIT\n", timeout=15)
                check(proc.returncode == 0 and "seq=30 q=30" in state, "Черга 30")
            finally:
                if proc.poll() is None:
                    proc.kill()
    else:
        output = lab.sim("run", sid, "outage")
        check("RESTORED t=60000 pending=30" in output, "60 с модельного часу")
    lines = [s for s in output.splitlines() if s.startswith("POST ")]
    check(len(lines) == 1, "Один пакет після відновлення")
    packet = lines[0].split(" ", 2)[2]
    target = lab.url + f"/api/series/{sid}/measurements"
    headers = {"Content-Type": "application/json", "X-Device-Key": lab.env["LAB_KEY"]}
    with HTTP.open(Request(target, packet.encode(), headers), timeout=10) as r:
        ack = json.load(r)["accepted"]
    check(ack == list(range(1, 31)) and "seq=30 q=0" in output, "Повтор 1–30, q=0")
    rows = query(lab.db, "SELECT Seq, ElapsedMs FROM Measurements "
                 "WHERE SeriesId=? ORDER BY Seq", (sid,))
    expected = [(i + 1, 2000 * i) for i in range(30)]
    check(rows == expected, "SC-3 / SQLite: 30 різних номерів")
    report = lab.finish(sid)
    check(report["points"] == json.loads(packet) and not report["missing"],
          "Пакет збігається з протоколом")
    return sid, report


def passport(lab, a, b, c):
    def compare(second):
        path = f"series/compare?ids={a}&ids={second}&offsetMs=4000"
        return lab.api(path)

    pair, other = compare(b), compare(c)
    check([row["h"] for row in pair["rows"]] == [4, 4] and pair["spread"] == 0,
          "4 с / H = 4 і 4 °C / R = 0 °C")
    check(other["warning"] == "incompatible" and other["spread"] is None,
          "Інші умови / incompatible / null")
    draft = dict(sampleId=lab.sample, seriesIds=[a, b], summary="P-84. Розмах 0 °C",
                 conditions="Крок 2 с, дві точки", limitations="Програмна модель SIM-01")
    lab.api("passports", dict(draft, seriesIds=[a, c]), status=409)
    item = lab.api("passports", draft, status=201)["passport"]
    path = f"passports/{item['id']}"
    check(lab.api(path, role="reviewer")["passport"]["state"] == "draft", "draft")
    lab.api(path + "/approve", {"demonstration": False}, "reviewer", 409)
    approved = lab.api(path + "/approve", {"demonstration": True}, "reviewer")
    lab.api(path + "/return", {"remark": "Повторний перегляд"}, "reviewer", 409)
    check(approved["state"] == "demo_approved" and approved["source"] == "simulated"
          and lab.api(path)["passport"] == approved, "demo_approved / simulated")
    return path, approved, draft


def administration(lab, first):
    lab.api("admin/users", status=403)
    user = dict(login="observer", password=secret(), role="operator")
    uid = lab.api("admin/users", user, "admin", 201)["id"]
    access = dict(role="reviewer", blocked=True)
    account = lab.api(f"admin/users/{uid}", access, "admin", method="PUT")
    lab.api("auth/login", dict(login=user["login"], password=user["password"]), None, 401)
    check(account["role"] == "reviewer" and account["blocked"], "observer / reviewer / blocked")
    device = dict(serial="SIM-02", source="simulated", key=secret())
    did = lab.api("admin/devices", device, "admin", 201)["id"]
    path = f"admin/devices/{did}"
    channels = [dict(channel=c, address="NEXT-" + c) for c in "ABC"]
    lab.api(path + "/sensors", channels, "admin", 204, "PUT")
    lab.api(path + "/state", {"enabled": True}, "admin", 204, "PUT")
    check(any(d["id"] == did and d["enabled"] for d in lab.api("devices")), "SIM-02 / enabled")
    options = dict(version=1, intervalMs=3000)
    lab.api("admin/settings", dict(options, intervalMs=0), "admin", 400, "PUT")
    lab.api("admin/settings", options, "admin", method="PUT")
    check(lab.api("admin/settings", role="admin") == options and
          lab.api(f"series/{first}")["intervalMs"] == 2000, "3000 мс / історичний крок 2000 мс")
    actions = {e["action"] for e in lab.api("admin/audit", role="admin")}
    check({"user.block", "user.role", "device.enable", "settings.update"} <= actions,
          "Журнал дій / " + ", ".join(sorted(actions)))


def stop_early(lab):
    sid = lab.start()
    output = lab.sim("console", commands=f"BLE START {sid}\nSTEP\nBLE STOP\nFLUSH\nQUIT\n")
    report = lab.finish(sid, abort=True)
    check("stopped" in output and report["missing"] == [2, 3], "STOP / 1 з 3")


def run(folder, realtime):
    lab = Stand(folder)
    with lab.running(lab.db):
        migrations = query(lab.db, "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY 1")
        check(len(migrations) == 2, f"Міграції {migrations}")
        lab.catalog()
        config = "SET interval 999\nCHECK\nSET interval 2000\nSET low 0.3\nSAVE\nQUIT\n"
        output = lab.sim("console", commands=config)
        check("invalid_schedule" in output and "saved" in output, "999 мс відхилено")
        check('"low":0.3' in lab.sim("console", commands="LOAD\nSHOW\nQUIT\n"), "LOAD 0,3")
        a, original = control(lab)
        b, _ = control(lab, "lost")
        c, _ = control(lab, setup="Інше кріплення")
        ref = dict(seq=1, elapsedMs=0, channel="A", stable=True, referenceC=21.5)
        check(lab.api(f"series/{a}/reference", ref)["deviation"] == 0.5, "e = 0,5 °C")
        path, approved, draft = passport(lab, a, b, c)
        url = f"export?ids={a}&ids={b}"
        bundle = lab.api(url)
        table = list(csv.reader(lab.api(url + "&format=csv").splitlines()))
        check(len(bundle["series"]) == 2 and len(table) == 7, "JSON 2 / CSV 6 + заголовок")
        lab.api("admin/import", bundle, "admin", 400)
        stop_early(lab)
        administration(lab, a)
        sid, recovery = outage(lab, realtime)
    with lab.running(lab.db):
        check(lab.api(f"series/{a}/protocol") == original and
              lab.api(f"series/{sid}/protocol") == recovery, "Перезапуск / два протоколи")
    # Обслуговування бази виконуємо тільки після зупинки Kestrel.
    snapshot, restored = folder / "snapshot", folder / "restored"
    for args in [("backup", snapshot), ("restore", snapshot, restored)]:
        sp.run(["dotnet", DLL, "maintenance", *args], env=lab.env, cwd=folder, check=True)
    copy = restored / "thermal.db"
    check(query(copy, "PRAGMA integrity_check") == [("ok",)] and
          not query(copy, "PRAGMA foreign_key_check"), "SQLite / integrity_check ok / FK 0")
    sql = "SELECT * FROM Measurements ORDER BY SeriesId, Seq"
    records = query(copy, sql)
    check(records == query(lab.db, sql), f"Відновлено {len(records)} відліків")
    with lab.running(copy):
        check(lab.api(path)["passport"] == approved and
              lab.api(f"series/{sid}/protocol") == recovery, "Копія / паспорт і SC-3")
    with lab.running(folder / "import.db"):
        lab.catalog()
        result = lab.api("admin/import", bundle, "admin")
        check(result["imported"] == 2 and all(
            lab.api(f"series/{s['id']}/curve")["points"] == s["points"]
            for s in bundle["series"]), "Імпорт 2 серій / 6 відліків")
        lab.api("passports", draft, status=409)
        lab.api("admin/import", bundle, "admin", 400)
        check(len(lab.api("series")) == 2, "Повтор імпорту відхилено")
    print("PASS Lab5")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", action="store_true", help="зібрати ЛР3 та ЛР4")
    parser.add_argument("--realtime", action="store_true", help="60 с у режимі OFFLINE")
    options = parser.parse_args()
    try:
        if options.build:
            build()
        with tempfile.TemporaryDirectory(prefix="lab5-") as work:
            run(Path(work).resolve(), options.realtime)
    except (OSError, ValueError, RuntimeError, sp.SubprocessError, sqlite3.Error) as exc:
        raise SystemExit(f"Збій перевірки: {exc}") from exc
