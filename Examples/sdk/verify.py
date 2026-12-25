"""Exercise the bundled ArcticC SDK on the host. Only loopback sockets are used."""

import argparse
import html
import http.client
import json
import re
import socket
import subprocess
import time
from contextlib import contextmanager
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
def server(cli, command):
    with socket.socket() as reservation:
        reservation.bind((HOST, 0))
        port = reservation.getsockname()[1]
    with subprocess.Popen([*cli, *command(str(port))], encoding="utf-8",
                          stdout=subprocess.PIPE, stderr=subprocess.STDOUT) as proc:
        try:
            yield proc, port
        finally:
            if proc.poll() is None:
                proc.kill()


def request(proc, port, method="GET", fields=None):
    deadline = time.monotonic() + 15
    body, headers = None, {}
    if fields is not None:
        body = urlencode(fields)
        headers["Content-Type"] = "application/x-www-form-urlencoded"
    while True:
        if proc.poll() is not None:
            raise RuntimeError(f"Server exited before request\n{proc.stdout.read()}")
        conn = http.client.HTTPConnection(HOST, port, timeout=5)
        try:
            conn.request(method, "/event" if fields is not None else "/", body, headers)
            response = conn.getresponse()
            content = response.read().decode("utf-8")
            require(response.status == 200, f"HTTP {response.status}\n{content[:400]}")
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


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--arcticc", default="arcticc", help="ArcticC CLI executable or DLL")
    options = parser.parse_args()
    cli = [options.arcticc]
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
    desktop(cli)
    web(cli)
    print("SDK passed: game, visual form, HTTP GET/HEAD, button simulation and sketch generation.")


if __name__ == "__main__":
    main()
