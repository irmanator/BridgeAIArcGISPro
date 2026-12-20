"""Tests for live-bridge/mcp_server.py against a fake bridge: no ArcGIS Pro needed."""
import importlib.util
import json
import re
import threading
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path

import pytest

BRIDGE = Path(__file__).resolve().parent.parent / "live-bridge"
spec = importlib.util.spec_from_file_location("mcp_server", BRIDGE / "mcp_server.py")
srv = importlib.util.module_from_spec(spec)
spec.loader.exec_module(srv)


def rpc(method, **params):
    return srv.handle({"jsonrpc": "2.0", "id": 1, "method": method, "params": params})


@pytest.fixture
def bridge(monkeypatch, tmp_path):
    seen = {"status": 200, "reply": {"ok": True, "data": {}}}

    class H(BaseHTTPRequestHandler):
        def do_POST(self):
            seen["token"] = self.headers.get("X-Bridge-Token")
            seen["body"] = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
            out = json.dumps(seen["reply"]).encode()
            self.send_response(seen["status"])
            self.send_header("Content-Length", str(len(out)))
            self.end_headers()
            self.wfile.write(out)

        def log_message(self, *a):
            pass

    httpd = HTTPServer(("127.0.0.1", 0), H)
    threading.Thread(target=httpd.serve_forever, daemon=True).start()
    token = tmp_path / "t"
    token.write_text("x" * 64)
    monkeypatch.setattr(srv, "TOKEN_PATH", str(token))
    settings = tmp_path / "s.json"
    settings.write_text(json.dumps({"port": httpd.server_port}))
    monkeypatch.setattr(srv, "SETTINGS_PATH", str(settings))
    yield seen
    httpd.shutdown()
    httpd.server_close()


def test_every_tool_reaches_a_command_the_addin_knows(bridge):
    source = (BRIDGE / "BridgeAIArcGISPro" / "BridgeServer.cs").read_text(encoding="utf-8")
    known = set(re.findall(r'case "(\w+)":', source))
    tools = rpc("tools/list")["result"]["tools"]
    assert len({t["name"] for t in tools}) == len(tools) == 28
    for t in tools:
        assert set(t["inputSchema"]["required"]) <= set(t["inputSchema"]["properties"])
        assert rpc("tools/call", name=t["name"], arguments={})["result"]["isError"] is False
        assert bridge["body"]["command"] in known, t["name"]


def test_versions_and_instructions_match():
    info = rpc("initialize")["result"]
    source = (BRIDGE / "BridgeAIArcGISPro" / "BridgeServer.cs").read_text(encoding="utf-8")
    project = (BRIDGE / "BridgeAIArcGISPro" / "BridgeAIArcGISPro.csproj").read_text(encoding="utf-8")
    version = info["serverInfo"]["version"]
    assert f'Version = "{version}"' in source and f"<Version>{version}<" in project
    assert 0 < len(info["instructions"]) <= 512


def test_forwards_token_and_arguments(bridge):
    rpc("tools/call", name="arcgis_move_element", arguments={"element": "Legend", "dx": 2, "command": "run_gp"})
    assert bridge["token"] == "x" * 64
    assert bridge["body"] == {"command": "move_element", "element": "Legend", "dx": 2}


def test_errors_are_reported(bridge, monkeypatch):
    bridge["reply"] = {"ok": False, "error": "layout not found"}
    assert rpc("tools/call", name="arcgis_ping", arguments={})["result"]["isError"] is True
    bridge["reply"] = {"ok": True, "data": {"succeeded": False}}
    assert rpc("tools/call", name="arcgis_run_gp", arguments={})["result"]["isError"] is True
    bridge["status"] = 403
    assert "HTTP 403" in rpc("tools/call", name="arcgis_ping", arguments={})["result"]["content"][0]["text"]
    Path(srv.SETTINGS_PATH).write_text('{"port": 1}')
    assert "cannot reach" in rpc("tools/call", name="arcgis_ping", arguments={})["result"]["content"][0]["text"]
    assert rpc("tools/call", name="nope")["error"]["code"] == -32601


def test_templates_have_no_serializer_placeholders():
    for f in (BRIDGE / "templates").glob("*.json"):
        def walk(o):
            if isinstance(o, dict):
                for k, v in o.items():
                    assert k == "type" or not (isinstance(v, str) and re.fullmatch(r"CIM\w+", v)), (f.name, k)
                    walk(v)
            elif isinstance(o, list):
                for v in o:
                    walk(v)
        walk(json.loads(f.read_text(encoding="utf-8")))


@pytest.mark.parametrize("content", [None, "", "{}", "[]", '{"port": "x"}'])
def test_unreadable_settings_fall_back_to_the_default_port(monkeypatch, tmp_path, content):
    f = tmp_path / "s.json"
    if content is not None:
        f.write_text(content)
    monkeypatch.setattr(srv, "SETTINGS_PATH", str(f))
    assert srv.bridge_url() == "http://127.0.0.1:4004/"
