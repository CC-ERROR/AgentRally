"""Probe OpenCode 2.x with a temporary profile and a loopback model. Python 3.10+."""
import json
import os
import secrets
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer


def check(condition, label):
    if not condition:
        raise RuntimeError(label)
    print("PASS", label, flush=True)


class Model(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        self.server.requests.append(body)
        last = body["messages"][-1]
        if last["content"] == "hold":
            self.server.ready.set()
            self.connection.settimeout(15)
            try:
                if not self.connection.recv(1):
                    self.server.disconnected.set()
            except ConnectionResetError:
                self.server.disconnected.set()
            return
        if last["content"] == "fail":
            self.send_error(400, "Probe error")
            return
        delta = {"role": "assistant", "content": "收到"}
        finish = "stop"
        if last["role"] == "user" and last["content"] in self.server.actions:
            name, args = self.server.actions[last["content"]]
            function = {"name": name, "arguments": json.dumps(args)}
            delta = {"role": "assistant", "tool_calls": [
                {"index": 0, "id": "call_probe", "type": "function", "function": function}
            ]}
            finish = "tool_calls"
        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream")
        self.end_headers()
        for part, reason in [(delta, None), ({}, finish)]:
            chunk = dict(id="chatcmpl-test", object="chat.completion.chunk",
                         created=1234567890, model="mock",
                         choices=[dict(index=0, delta=part, finish_reason=reason)])
            self.wfile.write(("data: " + json.dumps(chunk) + "\n\n").encode())
        self.wfile.write(b"data: [DONE]\n\n")


def probe(exe, root, server):
    work = root / "work"
    work.mkdir()
    env = {k: v for k, v in os.environ.items() if k.upper() in {
        "SYSTEMROOT", "WINDIR", "COMSPEC", "PATH", "PATHEXT", "SYSTEMDRIVE", "PROCESSOR_ARCHITECTURE"}}
    for key in ("HOME USERPROFILE APPDATA LOCALAPPDATA XDG_CONFIG_HOME XDG_DATA_HOME "
                "XDG_STATE_HOME XDG_CACHE_HOME TEMP TMP").split():
        path = root / ("home" if key in ("HOME", "USERPROFILE") else key)
        path.mkdir(exist_ok=True)
        env[key] = str(path)
    env.update(OPENCODE_DISABLE_AUTOUPDATE="1", OPENCODE_DISABLE_MODELS_FETCH="1",
               OPENCODE_DISABLE_DEFAULT_PLUGINS="1", NO_COLOR="1", RALLY_PROBE_KEY="mock",
               NO_PROXY="localhost,127.0.0.1", HTTP_PROXY="http://127.0.0.1:1",
               HTTPS_PROXY="http://127.0.0.1:1")
    server.requests = []
    server.ready = threading.Event()
    server.disconnected = threading.Event()
    marker = work / "marker.txt"
    (work / "input.txt").write_text("probe-inside")
    outside = root / "outside.txt"
    outside.write_text("probe-outside")
    server.actions = {
        "inside": ("read", {"path": str(work / "input.txt")}),
        "outside": ("read", {"path": str(outside)}),
        "write-test": ("write", {"path": str(marker), "content": "unexpected"}),
        "shell-test": ("shell", {"command": "echo probe"}),
    }
    provider = {"name": "Probe", "env": ["RALLY_PROBE_KEY"],
                "package": "@opencode/ai/providers/openai-compatible",
                "settings": {"baseURL": f"http://127.0.0.1:{server.server_port}/v1"},
                "models": {"mock": {"name": "Mock"}}}
    config = {"model": "probe/mock", "providers": {"probe": provider},
              "permissions": [{"action": "*", "resource": "*", "effect": "allow"}]}

    rules = [dict(action=a, resource="*", effect="deny" if a == "*" else "allow")
             for a in ("*", "read", "glob", "grep")]
    env["OPENCODE_CONFIG_CONTENT"] = json.dumps({"permissions": rules})

    def call(*args, prompt="", success=True):
        r = subprocess.run([exe, *args], input=prompt.encode(), capture_output=True,
                           cwd=work, env=env, timeout=45)
        if (r.returncode == 0) != success:
            raise RuntimeError((args, r.returncode, r.stderr[:400], r.stdout[:400]))
        return r.stdout.decode("utf-8")

    version = call("--version").strip()
    print(version, flush=True)
    check(version.startswith("opencode v2."), "v2 CLI")
    paths = call("debug", "paths")
    check("db " in paths and all(str(root) in line for line in paths.splitlines() if line.strip()), "temporary profile")
    check(json.loads(call("auth", "list", "--standalone", "--format", "json")) == [], "empty credentials")
    (work / "opencode.json").write_text(json.dumps(config))
    check("probe/mock" in call("models", "--standalone").splitlines(), "model discovery")
    run = ["run", "--standalone", "--model", "probe/mock", "--format", "json", "--title", "probe"]

    def turn(prompt, *options, success=True):
        server.requests.clear()
        raw = call(*run, *options, prompt=prompt, success=success)
        events = [json.loads(line) for line in raw.splitlines() if line.strip()]
        print(prompt, [e["type"] for e in events], flush=True)
        if success:
            if not events or events[-1].get("part", {}).get("reason") != "stop":
                raise RuntimeError(raw[:1000])
            check(any(e["type"] == "text" and e["part"]["text"] == "收到" for e in events),
                  "assistant text")
        return events

    first = "中文\nsecond line"
    events = turn(first)
    sid = events[0]["sessionID"]
    check(sid.startswith("ses_") and all(e["sessionID"] == sid for e in events), "session ID")
    check(server.requests[0]["messages"][-1]["content"] == first, "UTF-8 stdin")
    tools = {t["function"]["name"] for t in server.requests[0]["tools"]}
    check(tools == {"read", "glob", "grep"}, f"tools under conflicting project config {tools}")
    resumed = turn("resume", "--session", sid)
    check(resumed[0]["sessionID"] == sid and any(
        m["content"] == first for m in server.requests[0]["messages"]), "history on resume")

    def sessions():
        return {s["id"] for s in json.loads(call("session", "list", "--standalone", "--format", "json",
                                                "--max-count", "5000"))}

    check(sid in sessions(), "session listed")
    call("session", "delete", "--standalone", sid)
    check(sid not in sessions(), "session removed")
    recreated = turn("recreate", "--session", sid)
    check(recreated[0]["sessionID"] == sid and not any(
        m["content"] == first for m in server.requests[0]["messages"]), "missing ID recreated without history")
    for action in server.actions:
        events = turn(action)
        results = [m["content"] for req in server.requests for m in req["messages"] if m["role"] == "tool"]
        reasons = [e["part"]["reason"] for e in events if e["type"] == "step_finish"]
        check(reasons == ["tool-calls", "stop"], "intermediate tool step")
        check(len(results) == 1 and not marker.exists() and "probe-outside" not in str(results), action)
        if action == "inside":
            check("probe-inside" in results[0], "workspace file read")
        else:
            error = json.loads(results[0])["error"]
            if action == "outside":
                check(error["type"] == "permission.rejected" and
                      "external_directory" in error["message"], "outside access rejected")
            else:
                check(f'No tool named "{server.actions[action][0]}"' in error["message"], "tool disabled")
    errors = turn("fail", success=False)
    check(any(e["type"] == "error" for e in errors), "provider error")
    pending = "ses_" + secrets.token_hex(13)
    with subprocess.Popen([exe, *run, "--session", pending], cwd=work, env=env, stdin=subprocess.PIPE,
                          stdout=subprocess.PIPE, stderr=subprocess.PIPE) as p:
        try:
            p.stdin.write(b"hold")
            p.stdin.close()
            check(server.ready.wait(30), "pending request")
        finally:
            p.kill()
            p.wait(timeout=10)
        check(p.returncode != 0 and server.disconnected.wait(10), "standalone request disconnected")
    check(pending in sessions(), "interrupted session has the caller-assigned ID")
    call("session", "delete", "--standalone", pending)
    remaining = sessions()
    check(pending not in remaining and sid in remaining, "interrupted session cleaned in isolation")
    repeat = subprocess.run([exe, "session", "delete", "--standalone", pending],
                            cwd=work, env=env, capture_output=True, input=b"", timeout=45)
    check(repeat.returncode != 0 and repeat.stderr.decode().strip() == f"Session not found: {pending}",
          "repeat cleanup reports the exact missing session")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit("Usage: python tools/probe-opencode.py <path-to-opencode>")
    with tempfile.TemporaryDirectory(prefix="rally-oc-") as folder, \
            ThreadingHTTPServer(("127.0.0.1", 0), Model) as http:
        threading.Thread(target=http.serve_forever, daemon=True).start()
        try:
            probe(Path(sys.argv[1]).resolve(strict=True), Path(folder), http)
        finally:
            http.shutdown()
