"""Tests for live-bridge/mcp_http.py (MCP over HTTP) against a fake bridge: no ArcGIS Pro needed."""
import http.client
import importlib.util
import json
import sys
import threading
from http.server import BaseHTTPRequestHandler, HTTPServer, ThreadingHTTPServer
from pathlib import Path

import pytest

BRIDGE = Path(__file__).resolve().parent.parent / "live-bridge"
sys.path.insert(0, str(BRIDGE))
import mcp_server as srv  # noqa: E402
import mcp_http  # noqa: E402

UI = "http://127.0.0.1:18082"


@pytest.fixture
def web(monkeypatch, tmp_path):
    """A fake ArcGIS bridge plus the HTTP wrapper in front of mcp_server."""
    seen = {"bodies": []}

    class B(BaseHTTPRequestHandler):
        def do_POST(self):
            seen["token"] = self.headers.get("X-Bridge-Token")
            seen["bodies"].append(json.loads(self.rfile.read(int(self.headers["Content-Length"]))))
            out = json.dumps({"ok": True, "data": {"project": "fake.aprx"}}).encode()
            self.send_response(200)
            self.send_header("Content-Length", str(len(out)))
            self.end_headers()
            self.wfile.write(out)

        def log_message(self, *a):
            pass

    fake = HTTPServer(("127.0.0.1", 0), B)
    threading.Thread(target=fake.serve_forever, daemon=True).start()
    token = tmp_path / "t"
    token.write_text("x" * 64)
    settings = tmp_path / "s.json"
    settings.write_text(json.dumps({"port": fake.server_port}))
    monkeypatch.setattr(srv, "TOKEN_PATH", str(token))
    monkeypatch.setattr(srv, "SETTINGS_PATH", str(settings))

    httpd = ThreadingHTTPServer(("127.0.0.1", 0), mcp_http.Handler)
    httpd.daemon_threads = True
    monkeypatch.setattr(mcp_http.Handler, "port", httpd.server_port)
    monkeypatch.setattr(mcp_http.Handler, "allowed_origins", list(mcp_http.DEFAULT_ORIGINS))
    threading.Thread(target=httpd.serve_forever, daemon=True).start()
    yield httpd.server_port, seen
    httpd.shutdown()
    fake.shutdown()


def send(port, method="POST", path="/mcp", body=None, headers=None, host=None):
    c = http.client.HTTPConnection("127.0.0.1", port, timeout=15)
    h = {"Host": host or f"127.0.0.1:{port}"}
    h.update(headers or {})
    data = body if isinstance(body, (bytes, type(None))) else json.dumps(body).encode()
    if data is not None:
        h.setdefault("Content-Type", "application/json")
    c.request(method, path, body=data, headers=h)
    r = c.getresponse()
    raw = r.read()
    out = (r.status, {k.lower(): v for k, v in r.getheaders()}, raw)
    c.close()
    return out


def rpc(method, rid=1, **params):
    return {"jsonrpc": "2.0", "id": rid, "method": method, "params": params}


def test_initialize_gives_session_and_instructions(web):
    port, _ = web
    st, h, raw = send(port, body=rpc("initialize", protocolVersion="2025-06-18"))
    r = json.loads(raw)["result"]
    assert st == 200 and h["content-type"].startswith("application/json")
    assert r["serverInfo"]["name"] == "BridgeAIArcGISPro" and r["instructions"]
    assert len(h["mcp-session-id"]) >= 16


def test_tools_list_has_all_tools(web):
    port, _ = web
    _, _, raw = send(port, body=rpc("tools/list"))
    assert len(json.loads(raw)["result"]["tools"]) == 28


def test_tool_call_reaches_the_bridge_with_token(web):
    port, seen = web
    _, _, raw = send(port, body=rpc("tools/call", name="arcgis_ping", arguments={}))
    res = json.loads(raw)["result"]
    assert not res["isError"] and "fake.aprx" in res["content"][0]["text"]
    assert seen["bodies"][-1]["command"] == "ping" and seen["token"] == "x" * 64


def test_notification_returns_202_without_body(web):
    port, _ = web
    st, _, raw = send(port, body={"jsonrpc": "2.0", "method": "notifications/initialized"})
    assert st == 202 and raw == b""


def test_batch_returns_a_list(web):
    port, _ = web
    _, _, raw = send(port, body=[rpc("ping", 1), rpc("tools/list", 2)])
    out = json.loads(raw)
    assert [x["id"] for x in out] == [1, 2]


def test_unknown_method_and_tool_are_json_rpc_errors(web):
    port, _ = web
    assert json.loads(send(port, body=rpc("nope"))[2])["error"]["code"] == -32601
    assert json.loads(send(port, body=rpc("tools/call", name="x", arguments={}))[2])["error"]["code"] == -32601


def test_bad_json_and_bad_request(web):
    port, _ = web
    assert send(port, body=b"{not json")[0] == 400
    st, _, raw = send(port, body={"jsonrpc": "2.0", "id": 5})
    assert json.loads(raw)["error"]["code"] == -32600


def test_body_size_limit(web):
    port, _ = web
    assert send(port, body=b"x" * (mcp_http.MAX_BODY + 1))[0] == 413


def test_allowed_origin_gets_cors_and_preflight_works(web):
    port, _ = web
    st, h, _ = send(port, "OPTIONS", headers={"Origin": UI, "Access-Control-Request-Method": "POST"})
    assert st == 204 and h["access-control-allow-origin"] == UI
    assert "content-type" in h["access-control-allow-headers"].lower()
    st, h, _ = send(port, body=rpc("ping"), headers={"Origin": UI})
    assert st == 200 and h["access-control-allow-origin"] == UI and h["vary"] == "Origin"


def test_preflight_allows_new_client_headers_but_not_for_other_origins(web):
    port, _ = web
    ask = {"Origin": UI, "Access-Control-Request-Method": "POST", "Access-Control-Request-Headers": "content-type, mcp-method, mcp-name"}
    st, h, _ = send(port, "OPTIONS", headers=ask)
    allowed = h["access-control-allow-headers"].lower()
    assert st == 204 and "mcp-method" in allowed and "mcp-name" in allowed
    st, h, _ = send(port, "OPTIONS", headers=dict(ask, Origin="https://evil.example"))
    assert st == 403 and "access-control-allow-headers" not in h
    st, h, _ = send(port, "OPTIONS", headers=dict(ask, **{"Access-Control-Request-Headers": "x;drop"}))
    assert "drop" not in h["access-control-allow-headers"].lower()  # odd characters are not echoed


@pytest.mark.parametrize("origin", ["https://evil.example", "http://127.0.0.1:9999", "null", "http://localhost.evil.com:18082"])
def test_other_origins_are_refused_before_anything_runs(web, origin):
    port, seen = web
    st, h, _ = send(port, body=rpc("tools/call", name="arcgis_ping", arguments={}), headers={"Origin": origin})
    assert st == 403 and "access-control-allow-origin" not in h
    assert seen["bodies"] == []  # the bridge was never called


@pytest.mark.parametrize("host", ["evil.example", "127.0.0.1", "127.0.0.1:1", "attacker.com:80"])
def test_wrong_host_header_is_refused(web, host):
    port, seen = web
    assert send(port, body=rpc("ping"), host=host)[0] == 403
    assert seen["bodies"] == []


def test_localhost_name_is_accepted(web):
    port, _ = web
    assert send(port, body=rpc("ping"), host=f"localhost:{port}")[0] == 200


def test_only_the_mcp_path_exists(web):
    port, _ = web
    assert send(port, path="/", body=rpc("ping"))[0] == 404
    assert send(port, path="/mcp/../x", body=rpc("ping"))[0] == 404


def test_get_has_no_event_stream_and_delete_is_ok(web):
    port, _ = web
    st, h, _ = send(port, "GET")
    assert st == 405 and "POST" in h["allow"]
    assert send(port, "DELETE")[0] == 200


def test_extra_origin_can_be_added(web, monkeypatch):
    port, _ = web
    monkeypatch.setattr(mcp_http.Handler, "allowed_origins", mcp_http.DEFAULT_ORIGINS + ["http://127.0.0.1:3000"])
    assert send(port, body=rpc("ping"), headers={"Origin": "http://127.0.0.1:3000"})[0] == 200


def test_unicode_survives(web):
    port, seen = web
    send(port, body=rpc("tools/call", name="arcgis_query", arguments={"layer": "Jalan Nasional \u00e9\u4e2d"}))
    assert seen["bodies"][-1]["layer"] == "Jalan Nasional \u00e9\u4e2d"
