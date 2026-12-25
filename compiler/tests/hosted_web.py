#!/usr/bin/env python3
"""Exercise std:web in a compiled hosted executable over IPv4 loopback."""
import argparse
import http.client
import json
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import time
import unittest


HOST = "127.0.0.1"
JSON = {"Content-Type": "Application/Json; charset=utf-8"}
SOURCE = r'''
import "std:web" as web;
import "std:async" as tasks;
import "std:string" as text;

saved = null;
routes = list();
options = args();
port = text.parseNumber(options[0]);

func Home(request) { return web.html("<p>ž</p>"); }
func Script(request) { return web.script("let n = 1;"); }
func Fixed(request) { return web.plain("fixed", 409); }
func Echo(request) { return web.data(request); }
func Save(request) {
    saved = request;
    return web.data(request["body"], 201);
}
func Recall(request) {
    routes[0][1] = "/moved";
    routes[0][2] = "Broken";
    for (i = 0; i < 5000; i = i + 1) { tmp = [i, i + 1]; }
    return web.data(saved);
}
func Large(request) {
    local data = "x";
    for (i = 0; i < 22; i = i + 1) { data = data + data; }
    if (has(request["query"], "extra")) { data = data + "x"; }
    return web.plain(data);
}
func Invalid(request) { return [200, "text/plain\r\nX-Bad: true", "hello"]; }
func Broken(request) { assert(false); }
func Worker(request) { return web.data(tasks.spawn("Echo", 1)); }
func Nested(request) { web.serve(port, routes); }
func Cycle(request) { request["cycle"] = request; return web.data(request); }
func Wrong(a, b = 0) { return web.plain("wrong"); }

if (len(options) == 2) {
    mode = options[1];
    if (mode == "missing") { push(routes, web.route("GET", "/", "Missing")); }
    if (mode == "arity") { push(routes, web.route("GET", "/", "Wrong")); }
    if (mode == "param") { push(routes, web.route("POST", "/:x/:x", "Echo")); }
    if (mode == "shape") {
        push(routes, web.route("GET", "/:one", "Echo"));
        push(routes, web.route("GET", "/:two", "Home"));
    }
    web.serve(port, routes);
}
push(routes, web.route("GET", "/", "Home"));
push(routes, web.route("GET", "/app.js", "Script"));
push(routes, web.route("GET", "/item/fixed", "Fixed"));
push(routes, web.route("GET", "/item/:id", "Echo"));
push(routes, web.route("POST", "/item/:id", "Save"));
push(routes, web.route("GET", "/recall", "Recall"));
push(routes, web.route("GET", "/large", "Large"));
push(routes, web.route("GET", "/invalid", "Invalid"));
push(routes, web.route("GET", "/broken", "Broken"));
push(routes, web.route("GET", "/worker", "Worker"));
push(routes, web.route("GET", "/nested", "Nested"));
push(routes, web.route("GET", "/cycle", "Cycle"));
web.serve(port, routes);
'''


class HostedWeb(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        temp = tempfile.TemporaryDirectory(prefix="arcticc web ")
        cls.addClassCleanup(temp.cleanup)
        entry = Path(temp.name) / "main.arcticc"
        entry.write_text(SOURCE, encoding="utf-8")
        cls.app = entry.with_name("app.exe" if sys.platform == "win32" else "app")
        result = subprocess.run([*cls.cli, "compile", "--backend", "self", "--verbose", entry, "-o", cls.app],
                                capture_output=True, timeout=60)
        if result.returncode or b"Backend: self (hosted)" not in result.stdout:
            raise RuntimeError((result.stdout, result.stderr))

    def setUp(self):
        with socket.socket() as reservation:
            reservation.bind((HOST, 0))
            self.port = reservation.getsockname()[1]
        self.host = f"{HOST}:{self.port}"
        self.proc = subprocess.Popen([self.app, str(self.port)], stdin=subprocess.DEVNULL,
                                     stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        self.addCleanup(self.stop)
        deadline = time.monotonic() + 10
        while True:
            if self.proc.poll() is not None:
                self.fail(self.proc.stdout.read())
            try:
                with socket.create_connection((HOST, self.port), timeout=1):
                    break
            except ConnectionRefusedError:
                if time.monotonic() >= deadline:
                    raise
                time.sleep(0.05)

    def stop(self):
        if self.proc.poll() is None:
            self.proc.kill()
        self.proc.communicate(timeout=5)

    def request(self, status, target="/", method="GET", body=None, headers=None):
        client = http.client.HTTPConnection(HOST, self.port, timeout=4)
        try:
            client.request(method, target, body, headers or {})
            response = client.getresponse()
            data = response.read()
            self.assertEqual(response.status, status, (method, target, data[:256]))
            if method != "HEAD":
                self.assertEqual(len(data), int(response.headers["Content-Length"]))
            return data, response.headers
        finally:
            client.close()

    def raw(self, status, message):
        with socket.create_connection((HOST, self.port), timeout=4) as client:
            client.sendall(message)
            with client.makefile("rb") as stream:
                self.assertTrue(stream.readline().startswith(f"HTTP/1.1 {status} ".encode()), message[:96])
                return stream.read().split(b"\r\n\r\n", 1)

    def test_registration(self):
        for mode, expected in [("empty", b"at least one route"), ("missing", b"top-level function"),
                               ("arity", b"one request argument"), ("param", b"repeated parameter"),
                               ("shape", b"Duplicate GET route")]:
            with self.subTest(mode=mode):
                result = subprocess.run([self.app, str(self.port), mode], capture_output=True, timeout=6)
                self.assertNotEqual(result.returncode, 0)
                self.assertIn(expected, result.stderr)

    def test_routes_and_headers(self):
        data, headers = self.request(200)
        self.assertEqual(data, "<p>ž</p>".encode())
        self.assertEqual(headers.get_content_type(), "text/html")
        self.assertEqual(headers["X-Content-Type-Options"], "nosniff")
        self.assertIn("script-src 'self'", headers["Content-Security-Policy"])
        self.assertNotIn("Access-Control-Allow-Origin", headers)
        header, body = self.raw(200, f"HEAD / HTTP/1.1\r\nHost: {self.host}\r\n\r\n".encode())
        self.assertIn(f"Content-Length: {len(data)}".encode(), header)
        self.assertEqual(body, b"")
        self.assertEqual(self.request(200, "/app.js")[1].get_content_type(), "text/javascript")
        self.assertEqual(self.request(409, "/item/fixed")[0], b"fixed")
        self.request(404, "/item/")
        self.request(404, "/missing")
        self.assertEqual(self.request(405, "/item/id", "PUT")[1]["Allow"], "GET, HEAD, POST")
        self.assertEqual(self.request(405, "/", "POST")[1]["Allow"], "GET, HEAD")

    def test_request_data_and_lifetime(self):
        path = "/item/%C5%A0kofja%20Loka+"
        target = path + "?first=a+b%2Bc&flag"
        expected = {"method": "GET", "path": path, "params": {"id": "Škofja Loka+"},
                    "query": {"first": "a b+c", "flag": ""}, "body": None}
        self.assertEqual(json.loads(self.request(200, target)[0]), expected)
        body = {"items": [None, False, 2.5, "č"]}
        origin = f"http://localhost:{self.port}"
        headers = {**JSON, "Host": f"LOCALHOST:{self.port}", "Origin": origin}
        payload = json.dumps(body, ensure_ascii=False).encode().ljust(16384)
        data, response = self.request(201, target, "POST", payload, headers)
        self.assertEqual(response.get_content_type(), "application/json")
        self.assertEqual(json.loads(data), body)
        self.assertEqual(json.loads(self.request(200, "/recall")[0]), {**expected, "body": body, "method": "POST"})
        # Changing the original route descriptor must not change the listener.
        self.request(404, "/moved")
        self.request(200)

    def test_response_limit(self):
        self.assertEqual(len(self.request(200, "/large")[0]), 4 * 1024 * 1024)
        self.assertEqual(json.loads(self.request(500, "/large?extra")[0]), {"error": "Handler failed"})
        self.request(200)

    def test_bad_requests(self):
        for path in ["/item/%2F", "/item/a%5Cb", "/item/%", "/item/%00", "/item/%80", "/item/%C2%85",
                     "/item/a?x=1&%78=2", "/item/a?=1", "/item/a#b", "/" + "a" * 2048]:
            self.request(400, path)
        for data in [b"", b"{", b'"\xff"', b"null true", b"[" * 65 + b"]" * 65]:
            self.request(400, "/item/id", "POST", data, JSON)
        self.request(415, "/item/id", "POST", b"{}")
        self.request(403, headers={"Origin": "https://" + self.host})
        self.request(400, headers={"Host": "invalid.test"})
        msg = f"POST /item/id HTTP/1.1\r\nHost: {self.host}\r\n"
        for status, extra in [(411, ""), (413, "Content-Length: 16385\r\n"), (417, "Expect: 100-continue\r\n"),
                              (400, "Transfer-Encoding: chunked\r\n"), (400, "Host: a\r\n"),
                              (400, "Content-Length: 0\r\nContent-Length: 0\r\n"), (400, "X-a: a\x00b\r\n")]:
            self.raw(status, (msg + extra + "\r\n").encode())
        self.raw(431, b"GET / HTTP/1.1\r\nX-A: ".ljust(16384, b"a"))
        self.request(200)

    def test_idle_client_and_errors(self):
        with socket.create_connection((HOST, self.port), timeout=4) as idle:
            idle.sendall(b"GET / HTTP/1.1\r\n")
            for route in ["/invalid", "/worker", "/nested", "/broken", "/cycle"]:
                data, headers = self.request(500, route)
                self.assertEqual(json.loads(data), {"error": "Handler failed"})
                self.assertNotIn("X-Bad", headers)
            self.request(200, "/recall")
        self.request(200)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, required=True, help="full ArcticC executable or ArcticC.dll")
    cli = parser.parse_args().cli.resolve(strict=True)
    HostedWeb.cli = ["dotnet", cli] if cli.suffix.lower() == ".dll" else [cli]
    unittest.main(argv=[sys.argv[0]], verbosity=2)
