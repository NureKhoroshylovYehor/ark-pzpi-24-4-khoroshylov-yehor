"""Перевірка з незміненим Thermal.dll та окремою тимчасовою базою."""
import argparse
import contextlib
import json
import os
from pathlib import Path
import secrets
import socket
import sqlite3
import subprocess
import tempfile
import time
import urllib.error
import urllib.request

args = argparse.ArgumentParser()
args.add_argument("--server", type=Path, required=True, help="каталог з Thermal.csproj")
args.add_argument("--sim", type=Path, required=True, help="виконувана модель")
args.add_argument("--trace", action="store_true", help="друк відліків моделі")
opt = args.parse_args()
dll = opt.server.resolve() / "bin/Debug/net10.0/Thermal.dll"
exe = opt.sim.resolve()
if not dll.is_file() or not exe.is_file():
    args.error("Спочатку зберіть обидва проєкти")
passed = 0
http = urllib.request.build_opener(urllib.request.ProxyHandler({}))


def check(condition, message):
    global passed
    if not condition:
        raise AssertionError(message)
    passed += 1
    print(f"{passed:02} OK  {message}", flush=True)


def new_value():
    return secrets.token_urlsafe(32) + "Az5!"


def free_port():
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def call(path, data=None, *, method=None, auth=None, key=None, expected=200):
    headers = {"Content-Type": "application/json"}
    if key:
        headers["X-Device-Key"] = key
    if auth:
        headers["Authorization"] = "Bearer " + auth
    body = None if data is None else json.dumps(data).encode()
    req = urllib.request.Request(url + "/api/" + path, body, headers, method=method)
    try:
        with http.open(req, timeout=10) as res:
            code, raw = res.status, res.read()
    except urllib.error.HTTPError as exc:
        code, raw = exc.code, exc.read()
    if code != expected:
        raise AssertionError(f"{path}: очікувався {expected}, отримано {code}")
    return json.loads(raw) if raw else None


def login(role):
    return call("auth/login", {"login": role, "password": env["LAB_" + role.upper()]})["accessToken"]


@contextlib.contextmanager
def server():
    with (temp / "server.log").open("ab") as out:
        process = subprocess.Popen(["dotnet", str(dll), "--urls", url + ";" + tls],
                                   env=env, stdout=out, stderr=subprocess.STDOUT, cwd=temp)
        try:
            for _ in range(240):
                if process.poll() is not None:
                    raise RuntimeError("Kestrel завершився під час запуску")
                try:
                    with http.open(url + "/openapi.json", timeout=2) as r:
                        spec = json.load(r)
                    break
                except OSError:
                    time.sleep(0.1)
            else:
                raise TimeoutError("Kestrel")
            yield spec
        finally:
            process.terminate()
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()


def client(*cmd, code=0, secret=None, secure=False, trust=True, commands=None):
    config = {k: v for k, v in os.environ.items() if not k.upper().startswith("LAB_")}
    config.update(LAB_URL=tls if secure else url, LAB_KEY=secret or key)
    if secure and trust:
        config["LAB_CA"] = str(cert)
    config["LAB_PROFILE"] = str(temp / "profile.json")
    result = subprocess.run([str(exe), *map(str, cmd)], env=config, capture_output=True,
                            timeout=60, text=True, encoding="utf-8", input=commands)
    if opt.trace:
        print(result.stdout)
    if result.returncode != code:
        raise AssertionError((cmd, result.returncode, result.stdout[-400:], result.stderr[-300:]))
    return result.stdout


def plan(n, impact=0, step=2000):
    data = dict(sampleId=sample, deviceId=1, source="simulated", intervalMs=step,
                expectedCount=n, impactMs=impact, pointA="Ліворуч", pointB="Праворуч",
                method="Модельний вплив", setup="Дві точки", contactOk=True)
    run = call("series", data, auth=token, expected=201)
    path = f"series/{run['id']}"
    if call(path + "/start", method="POST", auth=token)["state"] != "recording":
        raise RuntimeError("start")
    return path


def execute(path, scenario, **kwargs):
    return client("run", path.split("/")[1], scenario, **kwargs)


def finish(path):
    call(path + "/finish", method="POST", auth=token)
    return call(path + "/protocol", auth=token)


def rows(path):
    with contextlib.closing(sqlite3.connect(db.as_uri() + "?mode=ro", uri=True)) as sql:
        return sql.execute("SELECT Seq,ElapsedMs,AC,BC,CC,QualityFlags FROM Measurements "
                           "WHERE SeriesId=? ORDER BY Seq", (int(path.split("/")[1]),)).fetchall()


def packets(out):
    return [json.loads(s.split(" ", 2)[2]) for s in out.splitlines() if s.startswith("POST ")]


def same(path, packet):
    fields = ("seq", "elapsedMs", "aC", "bC", "cC", "qualityFlags")
    return rows(path) == [tuple(p[k] for k in fields) for p in packet]


with tempfile.TemporaryDirectory(prefix="thermal-") as directory:
    temp = Path(directory).resolve()
    cert, private, db = temp / "localhost.pem", temp / "localhost.key", temp / "lab.db"
    subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes",
                    "-keyout", str(private), "-out", str(cert), "-days", "1",
                    "-subj", "/CN=localhost", "-addext", "subjectAltName=DNS:localhost",
                    "-addext", "extendedKeyUsage=serverAuth"], check=True,
                   stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    port = free_port()
    secure_port = free_port()
    while secure_port == port:
        secure_port = free_port()
    url, tls = f"http://127.0.0.1:{port}", f"https://localhost:{secure_port}"
    env = {k: v for k, v in os.environ.items() if not k.upper().startswith("LAB_")}
    key = new_value()
    env.update(LAB_DEMO="1", LAB_DB=str(db), LAB_OPERATOR=new_value(), LAB_ADMIN=new_value(),
               LAB_REVIEWER=new_value(), LAB_KEY=key, Kestrel__Certificates__Default__Path=str(cert),
               Kestrel__Certificates__Default__KeyPath=str(private))
    with server() as spec:
        check(sum(len(v) for v in spec["paths"].values()) == 42, "OpenAPI 42")
        token = login("operator")
        check(call("devices", auth=token)[0] ==
              dict(id=1, serial="SIM-01", source="simulated", enabled=True), "operator / SIM-01")
        check("GET 404 " in client("active"), "no active job -> 404")
        check("GET 401 " in client("active", secret=new_value(), code=2), "bad key -> 401")
        check("GET 0 " in client("active", secure=True, trust=False, code=2), "untrusted TLS refused")
        check("GET 404 " in client("active", secure=True), "trusted HTTPS localhost")
        material = call("materials", {"name": "Кераміка К"}, auth=token, expected=201)["id"]
        geometry = dict(materialId=material, lengthMm=40, widthMm=20, thicknessMm=2.5)
        sample = call("samples", dict(code="P-84", geometry=geometry), auth=token, expected=201)["id"]
        check(call(f"samples/{sample}", auth=token)["thicknessMm"] == 2.5, "material and P-84")
        p = plan(3)
        check("BLE mismatch" in client("run", 999, code=3) and not rows(p), "wrong job refused")
        out = execute(p, "control", secure=True)
        pkt = packets(out)[0]
        check('HTTP 200 {"accepted":[1,2,3]}' in out and "q=0" in out, "HTTPS model -> ACK 1..3")
        check(rows(p) == [(1,0,22,22,21,0), (2,2000,23,22.5,21,0), (3,4000,25,24,21,0)],
              "SQLite control points")
        route = p + "/measurements"
        check(call(route, pkt, key=key)["accepted"] == [1,2,3] and same(p,pkt),
              "replay -> 200, 3 rows")
        check(call(route, [dict(pkt[0], aC=30)], key=key, expected=409)["code"] ==
              "different_value" and same(p,pkt), "409 different_value preserves original")
        check(call(route, [], key=key, expected=400)["code"] == "invalid_packet", "empty -> 400")
        check(call(route, pkt, auth=token, expected=403)["code"] == "http_403", "operator not device")
        admin = login("admin")
        another = new_value()
        other = call("admin/devices", dict(serial="SIM-02", source="simulated", key=another),
                     auth=admin, expected=201)["id"]
        call(f"admin/devices/{other}/sensors", [dict(channel=c,address="OTHER-"+c) for c in "ABC"],
             method="PUT", auth=admin, expected=204)
        call(f"admin/devices/{other}/state", {"enabled":True}, method="PUT", auth=admin, expected=204)
        check(call(route, pkt, key=another, expected=403)["code"] == "http_403",
              "foreign device -> 403")
        control = finish(p)
        st = control["statistics"]
        check(control["points"] == pkt and control["run"]["source"] == "simulated" and
              control["run"]["state"] == "completed", "operator finish / protocol")
        check([c["speedA"] for c in st["cycles"]] == [None,0.5,1] and
              st["a"]["mean"] == 70/3, "server speeds and mean")
        check([st["cycles"][-1][k] for k in "dhk"] == [1,4,3], "server D H K")
        check(call(route, pkt, key=key)["accepted"] == [1,2,3], "identical after finish -> 200")
        check(call(route, [dict(pkt[2],seq=4,elapsedMs=6000)], key=key,
                   expected=409)["code"] == "closed", "new after finish -> 409 closed")
        lost = plan(3)
        out = execute(lost, "lost")
        twice = packets(out)
        check(len(twice) == 2 and twice[0] == twice[1] == pkt and "ACK discarded" in out,
              "lost ACK -> identical retry")
        check(same(lost,pkt) and finish(lost)["points"] == pkt, "lost ACK -> 3 rows")
        outage = plan(30)
        out = execute(outage, "outage")
        data = packets(out)
        check("RESTORED t=60000 pending=30" in out and "POST t=60000 " in out and len(data) == 1,
              "60 s offline -> one batch")
        check([(r[0],r[1]) for r in rows(outage)] == [(i+1,2000*i) for i in range(30)] and
              same(outage,data[0]), "SQLite 30 unique rows, exact values, 0..58000")
        restored = finish(outage)
        check(restored["missing"] == [] and restored["points"] == data[0] and "q=0" in out,
              "SC-3 complete, pending 0")
        fault = plan(3,None)
        out = execute(fault, "fault")
        bad = finish(fault)
        check(rows(fault)[1] == (2,2000,None,0,None,5) and not bad["eligible"],
              "CRC, zero and missing C -> flags 5")
        check("no_impact" in out and "unknown_impact" in bad["limitations"],
              "null impact preserved")
        check(bad["statistics"]["cycles"][-1]["speedA"] is None, "no speed over null")
        for point in "ab":
            path = plan(4)
            out = execute(path, "contact-" + point)
            info = finish(path)
            check("warn=" + point.upper() in out and all(x["qualityFlags"] == 0 for x in info["points"]),
                  "contact " + point.upper() + " local, flags 0")
        stream = plan(3,0,1500)
        out = execute(stream, "stream")
        check(len(packets(out)) == 3 and [r[1] for r in rows(stream)] == [0,1500,3000],
              "stream follows server interval")
        finish(stream)
        full = plan(121)
        out = execute(full, "overflow")
        full_info = finish(full)
        check("state=queue_full seq=120 q=0" in out and len(packets(out)) == 4 and
              same(full, sum(packets(out), [])), "120 saved in four batches, stop reason retained")
        check(full_info["run"]["state"] == "interrupted" and full_info["missing"] == [121],
              "overflow -> interrupted, missing 121")
        session = plan(3)
        sid = session.split("/")[1]
        out = client("console", commands="SET low 0.3\nSAVE\nQUIT\n")
        profile = (temp / "profile.json").read_text(encoding="utf-8")
        check("saved" in out and key not in profile and '"password"' not in profile and
              '"key"' not in profile, "only public profile saved")
        out = client("console", commands=f"LOAD\nSHOW\nBLE START {sid}\nSTEP\nBLE START {sid}\n"
                     "OFFLINE\nSTEP\nFLUSH\nBLE STATUS\nONLINE\nSTEP\nFLUSH\nQUIT\n")
        check("loaded" in out and '"low":0.3' in out, "restore after model restart")
        check("already_running" in out and "seq=2 q=2" in out and same(session, pkt),
              "interactive BLE replay and offline flush")
        finish(session)
        check("GET 404 " in client("active"), "idle after finish")
    with server():
        token = login("operator")
        check(call(p + "/protocol", auth=token) == control, "restart: identical control protocol")
        check(call(outage + "/protocol", auth=token) == restored and same(outage, data[0]),
              "restart: identical SC-3 and SQLite")
    print("PASS", passed)
