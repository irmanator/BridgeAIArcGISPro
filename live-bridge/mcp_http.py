#!/usr/bin/env python3
"""MCP over HTTP for BridgeAIArcGISPro, for clients that cannot launch a stdio server
(for example the llama.cpp web UI, "llama-ui").

It serves the same 28 tools as mcp_server.py (it calls that module's handle()), as
"Streamable HTTP" MCP with plain JSON responses.

    python mcp_http.py                 -> http://127.0.0.1:8766/mcp
    python mcp_http.py --port 9000
    python mcp_http.py --origin http://127.0.0.1:3000     (allow one more web page)

Safety:
  * Listens on 127.0.0.1 only.
  * The Host header must be 127.0.0.1 / localhost with this port (blocks DNS rebinding).
  * A request that carries an Origin header is refused unless that origin is allowed.
    Default allowed: llama-ui on ports 8082 and 18082 (127.0.0.1 and localhost).
    Requests without Origin (curl, scripts, other local programs) are accepted; any local
    program can already start mcp_server.py, so this adds no new exposure.
  * The bridge token stays between mcp_server.py and the ArcGIS Pro add-in; it never crosses HTTP.

Standard library only, so it runs on the Python that ships with ArcGIS Pro.
"""
import argparse
import json
import os
import sys
import uuid
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))  # also works with python -I
import mcp_server  # noqa: E402

DEFAULT_PORT = 8766
PATH = "/mcp"
MAX_BODY = 1024 * 1024
DEFAULT_ORIGINS = [f"http://{h}:{p}" for h in ("127.0.0.1", "localhost") for p in (8082, 18082)]


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    server_version = "BridgeAIArcGISPro-http"
    allowed_origins = DEFAULT_ORIGINS
    port = DEFAULT_PORT

    def log_message(self, fmt, *args):  # quiet; errors go to the bridge log
        pass

    # ---- helpers -------------------------------------------------------------------
    def _origin(self):
        return self.headers.get("Origin")

    def _cors(self):
        o = self._origin()
        if o and o in self.allowed_origins:
            self.send_header("Access-Control-Allow-Origin", o)
            self.send_header("Vary", "Origin")
            self.send_header("Access-Control-Expose-Headers", "Mcp-Session-Id")

    def _send(self, status, body=None, ctype="application/json", extra=None):
        data = b"" if body is None else (body if isinstance(body, bytes) else body.encode("utf-8"))
        self.send_response(status)
        self._cors()
        for k, v in (extra or {}).items():
            self.send_header(k, v)
        if data:
            self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        if data and self.command != "HEAD":
            self.wfile.write(data)

    def _json_error(self, status, code, message, rid=None):
        self._send(status, json.dumps({"jsonrpc": "2.0", "id": rid, "error": {"code": code, "message": message}}))

    def _guard(self):
        """Return True when the request may proceed."""
        host = (self.headers.get("Host") or "").lower()
        if host not in (f"127.0.0.1:{self.port}", f"localhost:{self.port}"):
            self._json_error(403, -32600, "Host not allowed")
            return False
        o = self._origin()
        if o is not None and o not in self.allowed_origins:
            self._json_error(403, -32600, "Origin not allowed")
            return False
        if self.path.split("?", 1)[0] != PATH:
            self._json_error(404, -32600, f"Not found. Use {PATH}")
            return False
        return True

    # ---- verbs ---------------------------------------------------------------------
    def do_OPTIONS(self):
        if not self._guard():
            return
        # Newer MCP clients add headers (for example Mcp-Method). The origin was already checked
        # above, so allow whatever header names the page asks for, plus the usual ones.
        asked = (self.headers.get("Access-Control-Request-Headers") or "").strip()
        allow = "Content-Type, Accept, Authorization, Mcp-Session-Id, Mcp-Protocol-Version, Last-Event-ID"
        if asked and all(c.isalnum() or c in "-, _" for c in asked):
            allow += ", " + asked
        self._send(204, extra={
            "Access-Control-Allow-Methods": "POST, GET, DELETE, OPTIONS",
            "Access-Control-Allow-Headers": allow,
            "Access-Control-Max-Age": "600",
        })

    def do_GET(self):
        if not self._guard():
            return
        # This server never pushes messages, so it offers no event stream (allowed by the spec).
        self._send(405, extra={"Allow": "POST, DELETE, OPTIONS"})

    def do_DELETE(self):
        if not self._guard():
            return
        self._send(200)  # sessions are stateless; nothing to end

    def do_POST(self):
        if not self._guard():
            return
        try:
            n = int(self.headers.get("Content-Length") or 0)
        except ValueError:
            n = -1
        if n < 0 or n > MAX_BODY:
            self._json_error(413, -32600, "Request body too large or length missing")
            return
        raw = self.rfile.read(n) if n else b""
        try:
            msg = json.loads(raw.decode("utf-8-sig"))
        except Exception:
            self._json_error(400, -32700, "Parse error")
            return

        batch = isinstance(msg, list)
        items = msg if batch else [msg]
        replies, sid = [], None
        for req in items:
            if not isinstance(req, dict) or not isinstance(req.get("method"), str):
                replies.append({"jsonrpc": "2.0", "id": req.get("id") if isinstance(req, dict) else None,
                                "error": {"code": -32600, "message": "Invalid Request"}})
                continue
            try:
                resp = mcp_server.handle(req)
            except Exception as e:  # noqa: BLE001
                mcp_server.log(f"http handler error: {e}")
                rid = req.get("id")
                resp = mcp_server.err(rid, -32603, str(e)) if rid is not None else None
            if resp is not None:
                replies.append(resp)
            if req.get("method") == "initialize":
                sid = str(uuid.uuid4())

        extra = {"Mcp-Session-Id": sid} if sid else None
        if not replies:  # only notifications / responses were posted
            self._send(202, extra=extra)
            return
        payload = replies if batch else replies[0]
        self._send(200, json.dumps(payload), extra=extra)


def main(argv=None):
    ap = argparse.ArgumentParser(description="MCP over HTTP for BridgeAIArcGISPro")
    ap.add_argument("--port", type=int, default=int(os.environ.get("BRIDGE_MCP_HTTP_PORT", DEFAULT_PORT)))
    ap.add_argument("--origin", action="append", default=[], metavar="URL",
                    help="allow one more web page origin, e.g. http://127.0.0.1:3000 (repeatable)")
    a = ap.parse_args(argv)
    Handler.port = a.port
    Handler.allowed_origins = DEFAULT_ORIGINS + [o.rstrip("/") for o in a.origin]
    try:
        srv = ThreadingHTTPServer(("127.0.0.1", a.port), Handler)
    except OSError as e:
        sys.exit(f"Cannot listen on 127.0.0.1:{a.port} ({e}). Pick another port with --port.")
    srv.daemon_threads = True
    mcp_server.log(f"http started on 127.0.0.1:{a.port}, bridging to {mcp_server.bridge_url()}")
    print(f"BridgeAIArcGISPro MCP over HTTP: http://127.0.0.1:{a.port}{PATH}")
    print("Allowed web pages:", ", ".join(Handler.allowed_origins))
    print("Leave this window open while you use it. Press Ctrl+C to stop.")
    try:
        srv.serve_forever()
    except KeyboardInterrupt:
        pass


if __name__ == "__main__":
    main()
