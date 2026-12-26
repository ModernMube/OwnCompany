#!/usr/bin/env python3
"""Stands in for the Claude Code program: same options, same output lines, but the answers come from the test's script."""
import json, os, subprocess, sys, time, urllib.error, urllib.request

args = sys.argv[1:]
plan_file = os.path.abspath(__file__) + ".plan"
used = json.load(open(os.path.abspath(__file__) + ".usage"))
bad = [k for k in os.environ if k.startswith("ANTHROPIC_") and k != "ANTHROPIC_CONFIG_DIR"]
assert not bad and os.environ["ANTHROPIC_CONFIG_DIR"], "pay-per-use credentials would be visible"

if args[:2] == ["auth", "status"]:
    plan = open(plan_file).read()
    print(json.dumps({"loggedIn": plan != "none", "authMethod": "none" if plan == "none" else "claude.ai",
                      "subscriptionType": None if plan == "none" else plan, "loginExpiresAt": "2099-01-01T10:00:00.000Z"}))
    sys.exit(0)
if args[:2] == ["auth", "login"]:
    time.sleep(1)
    open(plan_file, "w").write("pro")
    sys.exit(0)


def option(name):
    return args[args.index(name) + 1] if name in args else None


def emit(**line):
    print(json.dumps(line), flush=True)


def finish(text, reason, **more):
    if "limit" not in more:
        emit(type="rate_limit_event", rate_limit_info={"status": "allowed", "rateLimitType": "five_hour", "isUsingOverage": False, "unifiedWindows": {
            k: {"utilization": used[k] / 100, "resetsAt": used[k + "_resets"], "status": "allowed"} for k in ("five_hour", "seven_day")}})
    more.pop("limit", None)
    emit(type="result", subtype="success", result=text, stop_reason=reason,
         usage={"input_tokens": 100, "output_tokens": 20, "cache_creation_input_tokens": 0}, **more)
    sys.exit(1 if more.get("is_error") else 0)


request = sys.stdin.read()
if request == "/usage":
    for name, k in (("Current session", "five_hour"), ("Current week (all models)", "seven_day")):
        day = time.strftime("%b %d at %I:%M%p", time.gmtime(used[k + "_resets"])).replace(" 0", " ").replace("AM", "am").replace("PM", "pm")
        print(f"{name}: {used[k]}% used \u00b7 9m of 5h \u00b7 resets {day} (UTC)")
    sys.exit(0)

bridge = None
if option("--mcp-config"):
    server = json.loads(option("--mcp-config"))["mcpServers"]["company"]
    bridge = subprocess.Popen([server["command"], *server["args"]], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True,
                              env={**os.environ, **server["env"]})


def rpc(method, params):
    bridge.stdin.write(json.dumps({"jsonrpc": "2.0", "id": 1, "method": method, "params": params}) + "\n")
    bridge.stdin.flush()
    return json.loads(bridge.stdout.readline())["result"]


if bridge:
    rpc("initialize", {"protocolVersion": "2025-11-25", "capabilities": {}})
    bridge.stdin.write('{"jsonrpc":"2.0","method":"notifications/initialized"}\n')
    offered = ["mcp__company__" + t["name"] for t in rpc("tools/list", {})["tools"]]
    built_in = [option("--tools")] if option("--tools") else []
    assert offered + built_in == option("--allowedTools").split(",")

messages = [{"role": "user", "content": request}]
while True:
    body = json.dumps({"system": option("--system-prompt"), "model": option("--model"), "effort": option("--effort"), "messages": messages}).encode()
    try:
        answer = json.load(urllib.request.urlopen(urllib.request.Request("FAKE_URL/v1/messages", body, {"Content-Type": "application/json"})))
    except urllib.error.HTTPError:
        emit(type="assistant", error="overloaded")
        finish("Overloaded", "stop_sequence", is_error=True)
    if "limit" in answer:
        emit(type="rate_limit_event", rate_limit_info=answer["limit"])
        if answer["limit"].get("isUsingOverage"):
            time.sleep(30)
        emit(type="assistant", error="rate_limit")
        finish("You've hit your limit", "stop_sequence", is_error=True, limit=True)
    calls = [b for b in answer["content"] if b["type"] == "tool_use"]
    if not calls:
        finish("".join(b.get("text", "") for b in answer["content"]), answer["stop_reason"])
    results = []
    for c in calls:
        if c["name"] == "WebSearch":
            assert c["name"] in built_in
            found = json.dumps([{"title": "x", "url": u} for u in c["input"]["found"]])
            results.append({"type": "tool_result", "content": f'Web search results for query: "{c["input"]["query"]}"\n\nLinks: {found}'})
        else:
            results.append({"type": "tool_result", **rpc("tools/call", {"name": c["name"], "arguments": c["input"]})})
    emit(type="user", message={"role": "user", "content": results})
    messages += [{"role": "assistant", "content": answer["content"]}, {"role": "user", "content": results}]
