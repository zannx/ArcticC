"""Exercise the bundled ArcticC SDK on the host. Only loopback sockets are used."""

import argparse
import html
import http.client
import json
import re
import shutil
import socket
import sqlite3
import subprocess
import tempfile
import time
import zipfile
from contextlib import closing, contextmanager
from pathlib import Path
from urllib.parse import urlencode


SDK = Path(__file__).resolve().parent
HOST = "127.0.0.1"


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def run(cli, *args, stdin=""):
    result = subprocess.run([*cli, *args], input=stdin, encoding="utf-8",
                            capture_output=True, timeout=30)
    require(result.returncode == 0, f"{args}\n{result.stdout}{result.stderr}")
    return result.stdout


@contextmanager
def server(cli, command, *, cwd=None):
    with socket.socket() as reservation:
        reservation.bind((HOST, 0))
        port = reservation.getsockname()[1]
    with subprocess.Popen([*cli, *command(str(port))], encoding="utf-8", cwd=cwd,
                          stdout=subprocess.PIPE, stderr=subprocess.STDOUT) as proc:
        try:
            yield proc, port
        finally:
            if proc.poll() is None:
                proc.kill()


def request(proc, port, method="GET", fields=None, *, target="/", body=None, headers=None, status=200):
    deadline = time.monotonic() + 15
    headers = headers or {}
    if fields is not None:
        body = urlencode(fields)
        headers["Content-Type"] = "application/x-www-form-urlencoded"
    while True:
        if proc.poll() is not None:
            raise RuntimeError(f"Server exited before request\n{proc.stdout.read()}")
        conn = http.client.HTTPConnection(HOST, port, timeout=5)
        try:
            conn.request(method, "/event" if fields is not None else target, body, headers)
            response = conn.getresponse()
            content = response.read().decode("utf-8")
            require(response.status == status, f"{method} {target} expected HTTP {status}, got {response.status}\n{content[:400]}")
            return response.headers.get_content_type(), content
        except ConnectionRefusedError:
            if time.monotonic() >= deadline:
                raise
            time.sleep(0.05)
        finally:
            conn.close()


def desktop(cli):
    with server(cli, lambda p: ["serve", SDK / "desktop", "--port", p]) as (proc, port):
        _, page = request(proc, port)
        token = re.search(r'name="token" value="([^"]+)"', page)
        require(token and "Battery history" in page, "Missing desktop form")
        for handler, readings, expected in [
            ("History", "0,50,100", "▁▅█"),
            ("Latest", "45,70", "███████░░░  70% charged"),
            ("Latest", "101", "Enter 1 to 16 numbers"),
        ]:
            fields = {"token": token[1], "handler": handler, "input": readings}
            _, result = request(proc, port, "POST", fields)
            require(expected in html.unescape(result), f"Missing desktop output: {expected}")


def contact(cli):
    with server(cli, lambda p: ["serve", SDK / "contact", "--port", p]) as (proc, port):
        _, page = request(proc, port)
        token = re.search(r'name="token" value="([^"]+)"', page)
        require(token and 'name="field.city"' in page, "Missing contact form")
        fields = {"token": token[1], "handler": "Preview", "input": "Eva",
                  "field.city": "Bled", "field.notes": "Call on Friday"}
        _, result = request(proc, port, "POST", fields)
        require("Eva from Bled · Call on Friday" in html.unescape(result), "Named field values missing")
        fields.pop("handler")
        _, cleared = request(proc, port, "POST", {**fields, "inputHandler": "Clear"})
        require('name="input" value=""' in cleared and 'name="field.city" value="Bled"' in cleared
                and "Call on Friday" in cleared,
                "Clearing the main input reset named fields")


def web(cli):
    for mode, method in [("html", "GET"), ("json", "GET"), ("json", "HEAD")]:
        def start(port):
            return ["run", SDK / "web/main.arcticc", "--", port, mode]

        with server(cli, start) as (proc, port):
            mime, data = request(proc, port, method)
            output, _ = proc.communicate(timeout=10)
            require(proc.returncode == 0 and f"Served {method}" in output, output)
            if mode == "html":
                require(mime == "text/html" and "Ice &amp; Snow" in data, "Invalid HTML")
            else:
                require(mime == "application/json", "Invalid JSON MIME type")
                if method == "GET":
                    require(json.loads(data) == {"station": "Ice & Snow", "temperatureC": -3.5},
                            "Unexpected weather report")
                else:
                    require(data == "", "HEAD must omit the body")


def api(cli):
    with server(cli, lambda p: ["run", SDK / "api/main.arcticc", "--", p]) as (proc, port):
        station = "/stations/%C5%A0kofja%20Loka"
        request(proc, port, target=station, status=404)
        request(proc, port, target="/unknown", status=404)
        request(proc, port, "PUT", target=station, status=405)
        request(proc, port, "GET", headers={"Host": "invalid.test"}, status=400)
        request(proc, port, "POST", target=station, body=b"{}", status=415)
        headers = {"Content-Type": "application/json; charset=utf-8"}
        request(proc, port, "POST", target=station, body=b"{}", status=403,
                headers={**headers, "Origin": "https://invalid.test"})
        for invalid in [b"[", b"[]", b"\xff", b'{"temperatureC":"-10"}', b'{"temperatureC":101}']:
            request(proc, port, "POST", target=station, body=invalid, headers=headers, status=400)
        for invalid in ["/stations/%80", "/stations/%x", "/stations/A%2FB", station + "?unit=F&unit=C"]:
            request(proc, port, target=invalid, status=400)
        for status, value in [(201, 12), (200, 0)]:
            mime, data = request(proc, port, "POST", target=station, headers=headers,
                                 body=json.dumps({"temperatureC": value}), status=status)
            require(mime == "application/json" and json.loads(data)["temperatureC"] == value, data)
        _, data = request(proc, port, target=station + "?unit=F")
        require(json.loads(data) == {"station": "Škofja Loka", "temperature": 32, "unit": "F"}, data)
        require(request(proc, port, "HEAD", target=station)[1] == "", "HEAD returned a body")
        request(proc, port, target=station + "?unit=bad", status=400)
        require("Škofja Loka" in request(proc, port)[1], "Missing station from report")


def orbit(cli):
    with tempfile.TemporaryDirectory() as work:
        for name in ("main.arcticc", "simulation.arcticc", "index.html", "player.js"):
            (Path(work) / name).write_text("unrelated", encoding="utf-8")
        rejected = subprocess.run([*cli, "run", SDK / "orbit/main.arcticc"], cwd=work,
                                  capture_output=True, encoding="utf-8", timeout=6)
        require(rejected.returncode != 0 and "Unrecognized Frost Relay asset" in rejected.stderr,
                rejected.stderr)
    with server(cli, lambda p: ["run", SDK / "orbit/main.arcticc", "--", p], cwd=SDK / "orbit") as (proc, port):
        page = request(proc, port)[1]
        require("Frost Relay" in page and 'id="sound"' in page and 'src="/sound.js"' in page, "Missing game controls")
        mime, sound = request(proc, port, target="/sound.js")
        require(mime == "text/javascript" and "AudioContext" in sound, "Missing audio renderer")
        mime, script = request(proc, port, target="/player.js")
        require(mime == "text/javascript" and "requestAnimationFrame" in script and "gameAudio" in script,
                "Missing renderer")

        def step(left=False, reset=False, ms=48):
            payload = {"ms": ms, "left": left, "right": False, "reset": reset}
            _, data = request(proc, port, "POST", target="/step", body=json.dumps(payload),
                              headers={"Content-Type": "application/json", "Origin": f"http://{HOST}:{port}"})
            return json.loads(data)

        initial = step()
        moved = step(left=True)
        require(initial["state"] == "flying" and moved["sprites"][0][1] < initial["sprites"][0][1],
                "Ship did not move")
        require(step(reset=True) == initial, "Round reset was not deterministic")
        require(step()["flame"] != initial["flame"], "The engine flame is not animated")
        for _ in range(20):
            frame = step(ms=96)
            if frame["score"] > 0:
                break
        require(frame["score"] == 1 and len(frame["sounds"]) == 1 and len(frame["particles"]) == 5,
                "A stationary flight should collect a crystal and trigger sound and particles")
        next_frame = step()
        require(not next_frame["sounds"] and next_frame["particles"] != frame["particles"],
                "Sound should fire once while particles animate")


def database(cli):
    with tempfile.TemporaryDirectory() as work:
        path = Path(work) / "weather.sqlite"
        example = SDK / "sqlite/main.arcticc"
        for args, expected in [
            ([], "Bled | samples=1 | average=20"),
            (["Bled", "23"], "Bled | samples=2 | average=21.5"),
            (["Škofja Loka", "-5.25"], "Škofja Loka | samples=1 | average=-5.25"),
        ]:
            output = run(cli, "run", example, "--", path, *args)
            require(expected in output, output)
        with closing(sqlite3.connect(path.as_uri() + "?mode=ro", uri=True)) as connection:
            rows = connection.execute("SELECT station, degrees FROM readings ORDER BY id").fetchall()
            require(rows == [("Bled", 20), ("Bled", 23), ("Škofja Loka", -5.25)], rows)


def exports(cli, runtime):
    with tempfile.TemporaryDirectory() as work:
        site = Path(work) / "report.html"
        run(cli, "export", "html", SDK / "site/main.arcticc", "-o", site)
        page = site.read_text(encoding="utf-8")
        require(page.lower().startswith("<!doctype html>") and "Gorske postaje" in page and
                "Število postaj" in page and "<td>Pokljuka</td>" in page and "6.3 °C" in page,
                "Static report export omitted readings")

        module = Path(work) / "measure.wasm"
        run(cli, "export", "wasm", SDK / "wasm/measure.arcticc", "-o", module)
        require(module.read_bytes().startswith(b"\0asm\1\0\0\0"), "Missing WebAssembly module header")
        node = shutil.which("node")
        if node:
            run([node], "-e", """
                const assert = require('node:assert/strict');
                const wasm = new WebAssembly.Module(require('node:fs').readFileSync(process.argv[1]));
                assert.deepEqual(WebAssembly.Module.imports(wasm), []);
                const api = new WebAssembly.Instance(wasm).exports;
                assert.deepEqual(Object.keys(api).sort(), ['energy', 'sumSquares']);
                assert.equal(api.energy(-1, 4), 0);
                assert.equal(api.energy(1.5, -4), 12);
                assert.equal(api.sumSquares(0), 0);
                assert.equal(api.sumSquares(10), 385);
            """, module)
            print("WebAssembly exports executed in Node.js.")
        else:
            print("Node.js unavailable. Checked the WebAssembly header only.")

        if runtime is None:
            candidates = [Path(cli[-1]).with_name("browser-kit.zip"),
                          SDK.parents[1] / "playground/dist/browser-kit.zip"]
            runtime = next((path for path in candidates if path.is_file()), None)
            if runtime is None:
                print("Browser ZIP skipped. Supply --runtime browser-kit.zip to verify it.")
                return
        app = Path(work) / "app.zip"
        source = Path(work) / "main.arcticc"
        source.write_text('import "std:game" as game; print("Živjo", game.axis(true, false));', encoding="utf-8")
        run(cli, "export", "browser", source, "-o", app, "--runtime", runtime)
        with zipfile.ZipFile(runtime) as kit, zipfile.ZipFile(app) as bundle:
            require(sorted(bundle.namelist()) == sorted(kit.namelist() + ["main.arcticc"]),
                    "Browser export did not retain the runtime")
            require(bundle.read("main.arcticc") == source.read_bytes(), "Browser source changed")
            for entry in kit.infolist():
                require(bundle.read(entry.filename) == kit.read(entry), f"Runtime file changed: {entry.filename}")
        print("Browser ZIP verified against the supplied runtime.")


def web_failures(cli):
    with tempfile.TemporaryDirectory() as work:
        path = Path(work) / "main.arcticc"
        declarations = """
import "std:web" as web;
import "std:async" as tasks;
func Good(request) { return web.plain("ok"); }
func Broken(request) { return 7; }
func LongJob(n) { sleep(n); return n; }
func Join(request) { return web.data(tasks.join(job)); }
func Spawn(request) { return web.data(tasks.spawn("LongJob", 1)); }
"""
        for routes, expected in [
            ('web.route("GET", "/x", "Unknown")', "top-level function"),
            ('web.route("POST", "/:x/:x", "Good")', "repeated parameter"),
            ('web.route("GET", "/:a", "Good"), web.route("GET", "/:b", "Good")', "Duplicate GET route"),
        ]:
            path.write_text(declarations + "web.serve(8082, [" + routes + "]);", encoding="utf-8")
            failure = subprocess.run([*cli, "run", path], capture_output=True, encoding="utf-8", timeout=10)
            require(failure.returncode != 0 and expected in failure.stderr, failure.stderr)
        def start(port):
            path.write_text(declarations + f"""
job = tasks.spawn("LongJob", 60000);
web.serve({port}, [web.route("GET", "/bad", "Broken"), web.route("GET", "/", "Good"),
                   web.route("GET", "/join", "Join"), web.route("GET", "/spawn", "Spawn")]);
""", encoding="utf-8")
            return ["run", path]

        with server(cli, start) as (proc, port):
            _, body = request(proc, port, target="/bad", status=500)
            require("Broken" not in body, "Handler details leaked to the client")
            # The short HTTP client timeout catches attempts to wait for the caller's job.
            request(proc, port, target="/join", status=500)
            request(proc, port, target="/spawn", status=500)
            require(request(proc, port)[1] == "ok", "Failed to recover after an invalid reply")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--arcticc", default="arcticc", help="ArcticC CLI executable or DLL")
    parser.add_argument("--runtime", type=Path, help="Matching browser-kit.zip for the browser export check")
    options = parser.parse_args()
    cli = [str(Path(options.arcticc).resolve()) if Path(options.arcticc).is_file() else options.arcticc]
    if options.arcticc.lower().endswith(".dll"):
        cli.insert(0, "dotnet")
    for source in sorted(SDK.glob("*/*.arcticc")):
        run(cli, "check", "--strict", source)
    print(run(cli, "test", SDK / "tests"), end="")
    game = run(cli, "run", SDK / "game/main.arcticc", stdin="w\n?\nd\ns\ns\nd\nd\nw\nw\nd\n")
    for message in ["Blocked", "Try d. Shortest route: 8", "Star found in 8 moves!"]:
        require(message in game, game)
    board = SDK / "microcontroller/main.arcticc"
    require(run(cli, "run", board) == "52 ms  ON\n185 ms  OFF\n", "Switch bounce trace changed")
    sketch = run(cli, "run", board, "--", "sketch")
    for fragment in ["void setup()", "void loop()", "INPUT_PULLUP", "now - changedAt >= debounceMs"]:
        require(fragment in sketch, f"Missing sketch code: {fragment}")
    database(cli)
    exports(cli, options.runtime)
    desktop(cli)
    contact(cli)
    web(cli)
    api(cli)
    orbit(cli)
    web_failures(cli)
    print("SDK passed: SQLite, HTML, WebAssembly, maze, Frost Relay, visual form, HTTP, button simulation and sketch generation.")


if __name__ == "__main__":
    main()
