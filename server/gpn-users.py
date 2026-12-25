#!/usr/bin/env python3
# Runs on the server as root: who may use it, each with their own password, and who does. Prints one line of ASCII JSON.
#   gpn-users.py config PORT NETWORK...     the whole sing-box configuration (used by setup-server.sh)
#   gpn-users.py add|remove|forget NAME64   NAME64 is the base64 of the UTF-8 name; forget also takes the name off the list
#   gpn-users.py usage UTC_OFFSET_SECONDS
#
# sing-box reads passwords only when it starts, and a restart disconnects everyone. So the configuration always holds
# spare accounts, each behind its own switch (a "selector" outbound) that can be turned while sing-box runs:
# adding someone turns a spare one on, removing turns it off and cuts their connections. Used accounts are never reused.
import base64, json, os, re, secrets, shutil, subprocess, sys, time, urllib.error, urllib.parse, urllib.request

D = "/etc/sing-box/"
LIST, CONFIG = D + "gpn.users", D + "config.json"  # the list must not be *.json: sing-box loads every .json file here
API = "http://127.0.0.1:9090"  # sing-box's control page, reachable only from the server itself
DAYS, SPARE, LOW = 7, 50, 10
PROBE = "198.51.100.1"  # the program connects here once a minute to see if the server answers; it is rejected and is not playing


def read(path):
    with open(path, encoding="utf-8") as f:
        return f.read()


def write(path, text):
    fd = os.open(path + ".new", os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
    with os.fdopen(fd, "w", encoding="utf-8") as f:
        f.write(text)
    shutil.chown(path + ".new", "sing-box")
    os.replace(path + ".new", path)


# Accounts: {"id", "password", "name" (None = spare or forgotten), "state": "spare" | "on" | "off"}
def load():
    if not os.path.exists(LIST):
        return []
    # Older lists had only name and password; keeping the name as id keeps the history in the log.
    return [a if "id" in a else {"id": a["name"], "password": a["password"], "name": a["name"], "state": "on"} for a in json.loads(read(LIST))]


def spares(accounts):
    return [a for a in accounts if a["state"] == "spare"]


# Tops up the spare accounts. Only useful together with a restart.
def refill(accounts):
    kept = [a for a in accounts if a["name"] or a["state"] == "spare"]
    number = max([int(a["id"][1:]) for a in accounts if re.fullmatch(r"u\d+", a["id"])] + [0])
    while len(spares(kept)) < SPARE:
        number += 1
        kept.append({"id": "u%d" % number, "password": secrets.token_hex(24), "name": None, "state": "spare"})
    return kept


def render(accounts, port, networks):
    def rule(user, outbound):
        return {"auth_user": [user], "ip_cidr": networks, "action": "route", "outbound": outbound}
    return json.dumps({
        "log": {"level": "info", "timestamp": True},
        "inbounds": [{
            "type": "hysteria2", "tag": "in", "listen": "0.0.0.0", "listen_port": port,
            "users": [{"name": "me", "password": read(D + "gpn.pass").strip()}] + [{"name": a["id"], "password": a["password"]} for a in accounts],
            "tls": {"enabled": True, "server_name": "gpn.local", "certificate_path": D + "gpn.crt", "key_path": D + "gpn.key"},
        }],
        "outbounds": [
            {"type": "direct", "tag": "direct"},
            {"type": "socks", "tag": "off", "server": "127.0.0.1", "server_port": 1},  # nothing listens there
        ] + [{"type": "selector", "tag": "s-" + a["id"], "outbounds": ["direct", "off"], "default": "direct" if a["state"] == "on" else "off",
              "interrupt_exist_connections": True} for a in accounts],
        "route": {
            "rules": [rule("me", "direct")] + [rule(a["id"], "s-" + a["id"]) for a in accounts] + [{"ip_cidr": ["0.0.0.0/0", "::/0"], "action": "reject"}],
            "final": "off",  # not "direct": the rules above only match IP addresses, so a connection by domain name ends up here
        },
        "experimental": {"clash_api": {"external_controller": API[7:]}},
    }, indent=1) + "\n"


def api(method, path, body=None):
    request = urllib.request.Request(API + path, None if body is None else json.dumps(body).encode(), {"Content-Type": "application/json"}, method=method)
    with urllib.request.urlopen(request, timeout=5) as r:
        text = r.read()
    return json.loads(text) if text else None


def connections():
    return api("GET", "/connections").get("connections") or []


def restart():
    subprocess.run(["sing-box", "check", "-c", CONFIG], check=True)
    subprocess.run(["systemctl", "restart", "sing-box"], check=True)
    time.sleep(2)
    subprocess.run(["systemctl", "is-active", "-q", "sing-box"], check=True)


# Saves the accounts and turns the switches of the changed ones. Restarts sing-box only if told to or if a switch is missing.
def apply(accounts, changed, must_restart=False):
    old_config, old_list = read(CONFIG), read(LIST) if os.path.exists(LIST) else "[]"
    old = json.loads(old_config)
    networks = next((r["ip_cidr"] for r in old["route"]["rules"] if r["action"] == "route"))
    write(CONFIG, render(accounts, old["inbounds"][0]["listen_port"], networks))
    write(LIST, json.dumps(accounts))
    try:
        if not must_restart:
            try:
                for a in changed:
                    want, path = "direct" if a["state"] == "on" else "off", "/proxies/" + urllib.parse.quote("s-" + a["id"])
                    api("PUT", path, {"name": want})
                    if api("GET", path)["now"] != want:
                        raise OSError("switch did not turn")
                return False
            except OSError:  # includes HTTP errors and a stopped sing-box
                pass
        restart()
        return True
    except Exception:
        write(CONFIG, old_config)
        write(LIST, old_list)
        subprocess.run(["systemctl", "restart", "sing-box"])
        raise


def add(name):
    accounts = load()
    for a in accounts:
        if a["name"] == name and a["state"] == "on":
            return {"password": a["password"], "new": False, "restarted": False}
    empty = not spares(accounts)
    if empty:
        accounts = refill(accounts)
    a = spares(accounts)[0]
    a.update(name=name, state="on")
    restarted = apply(accounts, [a], empty)
    if not restarted and len(spares(accounts)) < LOW and not connections():
        restarted = apply(refill(accounts), [], True)  # nobody is playing: a good moment to top up
    return {"password": a["password"], "new": True, "restarted": restarted}


def remove(name, forget):
    accounts = load()
    mine = [a for a in accounts if a["name"] == name]
    on = [a for a in mine if a["state"] == "on"]
    for a in mine:
        a.update(state="off", name=None if forget else name)
    restarted = apply(accounts, on) if mine else False
    return {"removed": bool(on), "restarted": restarted}


def usage(offset):
    line = re.compile(r"^(\d+\.\d+) .*?\[(\d+) [^\]]*\] inbound/hysteria2\[in\]: (?:inbound (?:packet )?connection from (\S+):(\d+)|\[([^\]]+)\] inbound (?:packet )?connection to (?!" + re.escape(PROBE) + ":))")
    color = re.compile(r"\x1b\[[0-9;]*m")
    accounts = load()
    names = {"me": "me"}
    names.update({a["id"]: a["name"] for a in accounts if a["name"]})
    on = {"me"} | {a["name"] for a in accounts if a["state"] == "on"}
    seen, waiting, owner = {}, {}, {}
    log = subprocess.Popen(["journalctl", "-u", "sing-box", "--since", "-%dd" % DAYS, "-o", "short-unix", "-a", "--no-pager"],
                           stdout=subprocess.PIPE, encoding="utf-8", errors="replace")
    for text in log.stdout:
        m = line.match(color.sub("", text))
        if not m:
            continue
        when, cid, ip, port, user = float(m[1]), m[2], m[3], m[4], m[5]
        if ip:  # the address comes first, the account follows on the next line with the same number
            waiting[cid] = (ip, port)
            continue
        if cid not in waiting:
            continue
        ip, port = waiting.pop(cid)
        name = names.get(user)
        if not name:  # forgotten
            continue
        owner[ip, port] = name
        u = seen.setdefault(name, {"last": 0, "days": set(), "ips": {}, "previous": None, "shared": False})
        # Back at an address used in the last 10 minutes, with another one in between: two places at once.
        if u["previous"] not in (None, ip) and when - u["ips"].get(ip, 0) < 600:
            u["shared"] = True
        u["previous"], u["last"], u["ips"][ip] = ip, when, when
        u["days"].add(int((when + offset) // 86400))
    now = {}
    try:
        for c in connections():
            m = c["metadata"]
            now.setdefault(owner.get((m["sourceIP"], str(m["sourcePort"])), "?"), []).append(m["sourceIP"])
        online = True
    except (OSError, ValueError, KeyError):
        online = False  # the rest is still worth showing
    result = []
    for n in sorted(dict.fromkeys(list(names.values()) + list(now)), key=lambda n: n not in on):
        u, c = seen.get(n), now.get(n, [])
        result.append({"name": n, "removed": n not in on and n != "?", "connections": len(c),
                       "last": int(u["last"]) if u else 0, "days": len(u["days"]) if u else 0, "ips": len(u["ips"]) if u else 0,
                       "shared": len(set(c)) > 1 or bool(u and u["shared"])})
    return {"online_known": online, "spare": len(spares(accounts)), "users": result}


def main():
    cmd, args = (sys.argv[1] if len(sys.argv) > 1 else ""), sys.argv[2:]
    if cmd == "config":
        accounts = load()
        if len(spares(accounts)) < LOW:
            accounts = refill(accounts)
            write(LIST, json.dumps(accounts))
        return print(render(accounts, int(args[0]), args[1:]), end="")
    if cmd == "usage":
        return print(json.dumps(usage(int(args[0]))))
    if cmd not in ("add", "remove", "forget"):
        sys.exit("usage: gpn-users.py config PORT NETWORK... | add|remove|forget NAME64 | usage OFFSET")
    name = base64.b64decode(args[0]).decode("utf-8")
    if not name or len(name) > 30 or name in ("me", "?") or re.search(r'[\x00-\x1f\[\]"\\]', name):
        sys.exit("bad name")
    print(json.dumps(add(name) if cmd == "add" else remove(name, cmd == "forget")))


main()
