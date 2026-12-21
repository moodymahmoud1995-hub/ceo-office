#!/usr/bin/env python3
"""Build helper for مكتب المدير التنفيذي (used by .github/workflows/build.yml).

prepare  works out the next versions from the published feed and packs app/ into shell/Resources/ui.zip
feed     writes latest.json for one release tag (the PC reads it to update itself)
report   prints the Windows self-test result and fails the build when it did not pass

Versions are automatic: a part (the page in app/, or the program in shell/) gets a new number only
when its files changed since the last published build, so nobody has to remember to bump anything.
"""
import argparse, datetime, hashlib, json, os, subprocess, sys, time, urllib.request, zipfile

try:
    sys.stdout.reconfigure(encoding="utf-8")
except Exception:
    pass

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
APP = os.path.join(ROOT, "app")
SHELL = os.path.join(ROOT, "shell")
REPO = os.environ.get("GITHUB_REPOSITORY", "moodymahmoud1995-hub/ceo-office")
STAMP = (2020, 1, 1, 0, 0, 0)


def base(tag):
    return "https://github.com/%s/releases/download/%s/" % (REPO, tag)


def listing(top, keep, skip_dirs=()):
    out = []
    for d, dirs, files in os.walk(top):
        dirs[:] = sorted(x for x in dirs if not x.startswith(".") and x not in skip_dirs)
        for f in files:
            rel = os.path.relpath(os.path.join(d, f), top).replace(os.sep, "/")
            if keep(rel):
                out.append(rel)
    return sorted(out)


def ui_files():
    return listing(APP, lambda r: r != "version.json")


def shell_files():
    return listing(SHELL, lambda r: r.endswith((".cs", ".csproj", ".manifest", ".ico")), ("bin", "obj", "Resources"))


def tree_hash(top, rels):
    h = hashlib.sha256()
    for r in rels:
        with open(os.path.join(top, r), "rb") as f:
            h.update(r.encode("utf-8") + b"\0" + hashlib.sha256(f.read()).digest())
    return h.hexdigest()


def sha256(path):
    with open(path, "rb") as f:
        return hashlib.sha256(f.read()).hexdigest()


def patch(v):
    try:
        return int(str(v).split(".")[2])
    except Exception:
        return 0


def head_subject():
    try:
        return subprocess.run(["git", "log", "-1", "--format=%s"], cwd=ROOT, capture_output=True, text=True, encoding="utf-8").stdout.strip()
    except Exception:
        return ""


def fetch_feed(tag):
    url = base(tag) + "latest.json?t=%d" % time.time()
    try:
        with urllib.request.urlopen(url, timeout=30) as r:
            return json.loads(r.read().decode("utf-8"))
    except Exception as e:
        print("no published feed yet (%s)" % e)
        return None


def entry(z, name, data):
    zi = zipfile.ZipInfo(name, date_time=STAMP)
    zi.compress_type = zipfile.ZIP_DEFLATED
    zi.external_attr = 0o644 << 16
    z.writestr(zi, data)


def make_zip(dst, ui_version, min_shell):
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    with zipfile.ZipFile(dst, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for r in ui_files():
            with open(os.path.join(APP, r), "rb") as f:
                entry(z, r, f.read())
        v = {"ui": ui_version}
        if min_shell:
            v["minShell"] = min_shell
        entry(z, "version.json", json.dumps(v))


def out(**kv):
    for k, v in kv.items():
        print("%s=%s" % (k, v))
    gh = os.environ.get("GITHUB_OUTPUT")
    if gh:
        with open(gh, "a", encoding="utf-8") as f:
            for k, v in kv.items():
                f.write("%s=%s\n" % (k, v))


def prepare(a):
    prev = fetch_feed("ceo-latest")
    with open(os.path.join(APP, "version.json"), encoding="utf-8") as f:
        min_shell = json.load(f).get("minShell")
    uh, sh = tree_hash(APP, ui_files()), tree_hash(SHELL, shell_files())
    p_ui = (prev or {}).get("ui") or {}
    p_sh = (prev or {}).get("shell") or {}
    nxt = "1.0.%d" % (max(patch(p_ui.get("version")), patch(p_sh.get("version"))) + 1)
    ui_v = p_ui["version"] if p_ui.get("hash") == uh and p_ui.get("version") else nxt
    sh_v = p_sh["version"] if p_sh.get("hash") == sh and p_sh.get("version") else nxt
    make_zip(os.path.join(SHELL, "Resources", "ui.zip"), ui_v, min_shell)
    os.makedirs(a.out, exist_ok=True)
    # what's new = the commit message of the change that made the new number
    subj = head_subject()
    ui_n = p_ui.get("notes", "") if ui_v == p_ui.get("version") else subj
    sh_n = p_sh.get("notes", "") if sh_v == p_sh.get("version") else subj
    state = {"ui_version": ui_v, "ui_hash": uh, "ui_notes": ui_n, "shell_version": sh_v, "shell_hash": sh, "shell_notes": sh_n, "min_shell": min_shell}
    with open(os.path.join(a.out, "state.json"), "w", encoding="utf-8") as f:
        json.dump(state, f, indent=1)
    # one number for the whole program on the download page: the newer of its two parts
    rel = max([ui_v, sh_v], key=patch)
    out(ui_version=ui_v, shell_version=sh_v, release_version=rel, ui_changed=str(ui_v != p_ui.get("version")).lower(),
        shell_changed=str(sh_v != p_sh.get("version")).lower())


def feed(a):
    with open(a.state, encoding="utf-8") as f:
        st = json.load(f)
    b = base(a.tag)
    ui = {"version": st["ui_version"], "url": b + "ui.zip", "sha256": sha256(a.zip), "hash": st["ui_hash"], "notes": st.get("ui_notes", "")}
    if st.get("min_shell"):
        ui["minShell"] = st["min_shell"]
    d = {
        "name": "مكتب المدير التنفيذي",
        "ui": ui,
        "shell": {"version": st["shell_version"], "url": b + "CEOOffice.exe", "sha256": sha256(a.exe), "hash": st["shell_hash"], "notes": st.get("shell_notes", "")},
        "built": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "commit": os.environ.get("GITHUB_SHA", ""),
    }
    os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)
    with open(a.out, "w", encoding="utf-8") as f:
        json.dump(d, f, ensure_ascii=False, indent=1)
    print(json.dumps(d, ensure_ascii=False, indent=1))


def notes(a):
    with open(a.state, encoding="utf-8") as f:
        st = json.load(f)
    ns = [n for n in (st.get("ui_notes"), st.get("shell_notes")) if n]
    print("\n".join(dict.fromkeys(ns)) or "تحديث")


def report(a):
    p = os.path.join(a.dir, "report.json")
    log = os.path.join(a.dir, "ceo.log")
    if os.path.exists(log):
        with open(log, encoding="utf-8", errors="replace") as f:
            print(f.read())
    if not os.path.exists(p):
        print("the self-test wrote no report (exit code %s)" % a.code)
        sys.exit(1)
    with open(p, encoding="utf-8") as f:
        r = json.load(f)
    print(json.dumps(r, ensure_ascii=False, indent=1))
    ok = r.get("ok") is True and str(a.code) == "0"
    print("SELF-TEST " + ("PASSED" if ok else "FAILED (exit code %s)" % a.code))
    sys.exit(0 if ok else 1)


def main():
    ap = argparse.ArgumentParser()
    sp = ap.add_subparsers(dest="cmd", required=True)
    p = sp.add_parser("prepare")
    p.add_argument("--out", default="build")
    p = sp.add_parser("feed")
    p.add_argument("--exe", required=True)
    p.add_argument("--zip", required=True)
    p.add_argument("--state", required=True)
    p.add_argument("--tag", required=True)
    p.add_argument("--out", required=True)
    p = sp.add_parser("notes")
    p.add_argument("--state", required=True)
    p = sp.add_parser("report")
    p.add_argument("dir")
    p.add_argument("code")
    a = ap.parse_args()
    {"prepare": prepare, "feed": feed, "notes": notes, "report": report}[a.cmd](a)


if __name__ == "__main__":
    main()
