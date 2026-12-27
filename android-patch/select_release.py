"""Pick a stable APK by filename, not the upstream's reused release tag."""
import json, os, re, sys
from pathlib import Path

def select(releases):
    found = []
    for r in releases:
        if r["draft"] or r["prerelease"]:
            continue
        for a in r["assets"]:
            m = re.fullmatch(r"HDBYvv-(\d+\.\d+\.\d+)-release-(\d{6})\.apk", a["name"])
            if m:
                found.append((tuple(map(int, m[1].split("."))), m[2], a))
    if not found:
        raise ValueError("No matching stable APK; inspect upstream filenames")
    found.sort(key=lambda t: t[:2], reverse=True)
    version, date, asset = found[0]
    if len(found)>1 and found[1][:2] == (version,date):
        raise ValueError("Ambiguous upstream assets")
    digest = asset.get("digest") or ""
    if not re.fullmatch(r"sha256:[a-f0-9]{64}",digest):
        raise ValueError("Missing upstream SHA256")
    return {"version":".".join(map(str,version)), "date":date, "digest":digest[7:],
            "asset_id":str(int(asset["id"]))}

if __name__ == "__main__":
    item = select(json.loads(Path(sys.argv[1]).read_text()))
    state = json.loads(Path("android-patch/upstream.json").read_text())
    def order(v):
        return tuple(map(int,v["version"].split("."))), v["date"]
    if order(item) < order(state):
        raise ValueError("Refusing rollback")
    if order(item) == order(state) and item["digest"] != state["digest"]:
        raise ValueError("Upstream replaced an existing build; review required")
    item["tag"] = "android-v" + item["version"] + "-" + item["date"] + "-fix1"
    item["build"] = str(order(item)>order(state) or os.getenv("RECHECK")=="true").lower()
    print(item)
    with open(os.environ["GITHUB_OUTPUT"],"a") as f:
        for k,v in item.items():
            print(f"{k}={v}", file=f)
