"""Tiny MCP client for Pixel Art Studio (streamable HTTP)."""
import json, sys, urllib.request, os
URL = "http://127.0.0.1:47821/mcp"
SID_FILE = os.path.join(os.path.dirname(os.path.abspath(__file__)), ".ps_session")
_id = [0]
def _post(msg, sid=None):
    data = json.dumps(msg).encode()
    h = {"Content-Type": "application/json", "Accept": "application/json, text/event-stream"}
    if sid: h["Mcp-Session-Id"] = sid
    req = urllib.request.Request(URL, data=data, headers=h, method="POST")
    with urllib.request.urlopen(req, timeout=120) as r:
        sid = r.headers.get("Mcp-Session-Id") or sid
        body = r.read().decode("utf-8")
    out = None
    for line in body.splitlines():
        if line.startswith("data:"): out = json.loads(line[5:])
    if out is None and body.strip().startswith("{"): out = json.loads(body)
    return out, sid
def session():
    if os.path.exists(SID_FILE):
        return open(SID_FILE).read().strip()
    res, sid = _post({"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"claude-code","version":"1"}}})
    _post({"jsonrpc":"2.0","method":"notifications/initialized"}, sid)
    if sid: open(SID_FILE,"w").write(sid)
    return sid or ""
def rpc(method, params=None):
    _id[0] += 1
    sid = session()
    res, _ = _post({"jsonrpc":"2.0","id":_id[0],"method":method,"params":params or {}}, sid or None)
    return res
def call(_tool, **args):
    name = _tool
    r = rpc("tools/call", {"name": name, "arguments": args})
    if "error" in r: raise RuntimeError(r["error"])
    res = r["result"]
    txt = "\n".join(c.get("text","") for c in res.get("content",[]) if c.get("type")=="text")
    if res.get("isError"): raise RuntimeError(f"{name}: {txt}")
    return txt
if __name__ == "__main__":
    if sys.argv[1] == "init":
        if os.path.exists(SID_FILE): os.remove(SID_FILE)
        r,_ = _post({"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"claude-code","version":"1"}}})
        print(r["result"]["instructions"]); session()
    elif sys.argv[1] == "tools":
        for t in rpc("tools/list")["result"]["tools"]:
            print("##", t["name"], "-", t.get("description",""))
            print("  ", json.dumps(t.get("inputSchema",{}).get("properties",{}))[:700])
    else:
        print(call(sys.argv[1], **json.loads(sys.argv[2] if len(sys.argv)>2 else "{}")))

def view(path, **args):
    import base64
    r = rpc("tools/call", {"name": "view_frame", "arguments": args})["result"]
    for c in r.get("content", []):
        if c.get("type") == "image":
            open(path, "wb").write(base64.b64decode(c["data"])); return path
    raise RuntimeError(str(r)[:400])
