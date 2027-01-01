"""Opt-in two-turn check using a configured OpenCode account and a real model."""
import argparse
import json
import os
from pathlib import Path
import re
import secrets
import subprocess
import tempfile


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("cli", type=Path)
    ap.add_argument("opencode", type=Path)
    ap.add_argument("model", help="provider/model (may incur charges)")
    args = ap.parse_args()
    cli, oc = args.cli.resolve(strict=True), args.opencode.resolve(strict=True)
    with tempfile.TemporaryDirectory(prefix="rally-live-") as tmp:
        root = Path(tmp)
        work, home = root / "project", root / "history"
        work.mkdir()
        home.mkdir()
        env = dict(os.environ, AGENT_RALLY_HOME=str(home), AGENT_RALLY_OPENCODE=str(oc))
        (home / "settings.json").write_text(json.dumps({"Version": 2, "Providers": {
            "opencode": {"TargetEnabled": True, "Model": args.model}}}), encoding="utf8")
        token = secrets.token_hex(6)
        sample = work / "sample.txt"
        sample.write_text(token, encoding="ascii")

        def run(*cmd):
            return subprocess.run(cmd, cwd=work, env=env, capture_output=True,
                                  encoding="utf8", errors="replace", timeout=180)

        def ask(task, *options):
            result = run(cli, "ask", "opencode", "--from", "codex", "--read-only",
                         "--json", "--task", task, *options)
            if result.returncode:
                lines = result.stderr.splitlines()
                code = json.loads(lines[-1]).get("error_code") if lines and lines[-1].startswith("{") else None
                raise SystemExit(f"AgentRally request failed ({code or 'unknown'}).")
            return json.loads(result.stdout)

        if run(oc, "--version").stdout.strip() != "opencode v2.6.7":
            raise SystemExit("Expected OpenCode 2.6.7")
        first = ask("Read sample.txt and reply with only its exact contents.", "--new-session", "--save")
        sid = first["session_id"]
        if not re.fullmatch(r"ses_[0-9a-f]{26}", sid) or first["resumed"]:
            raise SystemExit("Unexpected session identity. Skipping deletion.")
        try:
            if not first["saved"] or first["access"] != "read-only" or first["answer"].strip() != token:
                raise SystemExit("Read-only sample check failed.")
            print("PASS read-only sample", first["actual_model"] or first["model"], flush=True)
            sample.unlink()
            second = ask("Repeat your previous reply exactly, without using tools.", "--resume", sid, "--no-save")
            if (second["session_id"] != sid or not second["resumed"] or second["saved"]
                    or second["answer"].strip() != token):
                raise SystemExit("Session recall check failed.")
            print("PASS session recall without the file")
        finally:
            if run(oc, "session", "delete", "--standalone", sid).returncode:
                raise SystemExit(f"Could not remove test session {sid}")
            print("PASS test session deleted")


if __name__ == "__main__":
    main()
