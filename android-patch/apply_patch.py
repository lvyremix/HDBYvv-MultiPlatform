#!/usr/bin/env python3
"""Deterministically patch decoded HDBYvv-1.0.4 APK smali to fix Douyin danmaku."""
import os
import re
import shutil
import sys


def read_text(path: str) -> str:
    with open(path, "r", encoding="utf-8") as f:
        return f.read().replace("\r\n", "\n")


def write_text(path: str, content: str) -> None:
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(content)


def find_smali(apk_work: str, name: str) -> str:
    for entry in sorted(os.listdir(apk_work)):
        if entry.startswith("smali"):
            candidate = os.path.join(apk_work, entry, name)
            if os.path.exists(candidate):
                return candidate
    raise FileNotFoundError(f"Could not find {name} in {apk_work}")


def patch_vv5(apk_work: str) -> None:
    p = find_smali(apk_work, "vv5.smali")
    txt = read_text(p)
    if "# HDBYvv-fix: enable Douyin DNS resolver" in txt:
        print("[SKIP] vv5.smali already patched")
        return
    old = """    if-lt v1, v4, :cond_2

    .line 45
    .line 46
    sget-object v1, Luv5;->E:Luv5;"""
    new = """    # HDBYvv-fix: enable Douyin DNS resolver on all Android SDK levels (>=23)
    sget-object v1, Luv5;->E:Luv5;"""
    if old not in txt:
        # Handle slight whitespace/line-comment differences
        pattern = re.compile(
            r"if-lt v1, v4, :cond_2\s+(?:\.line \d+\s+)*sget-object v1, Luv5;->E:Luv5;"
        )
        m = pattern.search(txt)
        if not m:
            raise RuntimeError("vv5.smali patch anchor not found")
        txt = txt[: m.start()] + new + txt[m.end() :]
    else:
        txt = txt.replace(old, new, 1)
    write_text(p, txt)
    print("[PATCHED] vv5.smali (enable n22 DNS on all SDK levels)")


def patch_n22(apk_work: str) -> None:
    p = find_smali(apk_work, "n22.smali")
    txt = read_text(p)
    target = """    :pswitch_0
    sget-object p0, Luv5;->E:Luv5;"""
    replacement = """    :pswitch_0
    invoke-static {p1}, Lcom/hdbyvv/fix/DouyinFixHelper;->resolveDns(Ljava/lang/String;)Ljava/util/List;
    move-result-object p0
    return-object p0
    sget-object p0, Luv5;->E:Luv5;"""
    if target not in txt:
        raise RuntimeError("n22.smali :pswitch_0 anchor not found")
    txt = txt.replace(target, replacement, 1)
    write_text(p, txt)
    print("[PATCHED] n22.smali (delegate DNS lookup to DouyinFixHelper.resolveDns)")


def patch_ls6(apk_work: str) -> None:
    p = find_smali(apk_work, "ls6.smali")
    txt = read_text(p)

    # 1) Allow n22 DNS for all ds6.DOUYIN hosts, not just exact "live.douyin.com"
    douyin_host_check = re.compile(
        r'(const-string v3, "live\.douyin\.com"\s+(?:\.line \d+\s+)*'
        r'invoke-static \{v2, v3\}, Lpg4;->W\(Ljava/lang/Object;Ljava/lang/Object;\)Z\s+(?:\.line \d+\s+)*'
        r'move-result v2\s+(?:\.line \d+\s+)*'
        r'if-eqz v2, :cond_14)'
    )
    if not douyin_host_check.search(txt):
        raise RuntimeError("ls6.smali live.douyin.com check not found")
    txt = douyin_host_check.sub("# HDBYvv-fix: apply n22 DNS to all Douyin hosts\n    const/4 v2, 0x1", txt, count=1)

    # 2) Do NOT force Proxy.NO_PROXY unconditionally — let OkHttp respect system proxy when no custom in-app proxy is set
    no_proxy_block = re.compile(
        r"(sget-object v3, Ljava/net/Proxy;->NO_PROXY:Ljava/net/Proxy;\s+(?:\.line \d+\s+)*"
        r"invoke-virtual \{v2, v3\}, Lk06;->e\(Ljava/net/Proxy;\)V)"
    )
    if not no_proxy_block.search(txt):
        raise RuntimeError("ls6.smali NO_PROXY anchor not found")
    txt = no_proxy_block.sub(
        "# HDBYvv-fix: keep system ProxySelector unless custom in-app proxy is configured",
        txt,
        count=1,
    )
    write_text(p, txt)
    print("[PATCHED] ls6.smali (all Douyin hosts DNS + respect system proxy)")


def patch_q32(apk_work: str) -> None:
    p = find_smali(apk_work, "q32.smali")
    txt = read_text(p)

    # Hook q32.r(String) -> ensureCookie(p0)
    r_anchor = ".method public static r(Ljava/lang/String;)Ljava/util/Map;\n    .locals 5"
    if r_anchor not in txt:
        raise RuntimeError("q32.smali r() anchor not found")
    txt = txt.replace(
        r_anchor,
        r_anchor
        + "\n    invoke-static {p0}, Lcom/hdbyvv/fix/DouyinFixHelper;->ensureCookie(Ljava/lang/String;)Ljava/lang/String;\n"
        "    move-result-object p0",
        1,
    )

    # Hook q32.p() -> ensureCookie(p0) before building header map
    p_pattern = re.compile(
        r"(\.method public final p\(\)Ljava/util/Map;.*?"
        r"iget-object p0, p0, Lt00;->b0:Ljava/lang/String;)",
        re.S,
    )
    if not p_pattern.search(txt):
        raise RuntimeError("q32.smali p() anchor not found")
    txt = p_pattern.sub(
        r"\1\n    invoke-static {p0}, Lcom/hdbyvv/fix/DouyinFixHelper;->ensureCookie(Ljava/lang/String;)Ljava/lang/String;\n    move-result-object p0",
        txt,
        count=1,
    )

    # Also ensure every fallback occurrence of the expired hardcoded cookie is replaced via ensureCookie when used in r()/p()
    expired = "ttwid=1%7C-iarZDVk8_0yxzazJgJFLbFWyhMwSSenzGlHKjVJK7g%7C1768782434%7C162a803f2ac74f85289a0ec03c550384a62984695dea90c4e45de55145992bc6"
    count = txt.count(expired)
    print(f"[INFO] q32.smali has {count} hardcoded fallback cookie literal(s) (intercepted dynamically by ensureCookie)")

    write_text(p, txt)
    print("[PATCHED] q32.smali (dynamic fresh ttwid via DouyinFixHelper.ensureCookie)")


def patch_s57(apk_work: str) -> None:
    p = find_smali(apk_work, "s57.smali")
    txt = read_text(p)

    # 1) Patch s57.p() return URL via DouyinFixHelper.patchImFetchUrl
    p_return = re.compile(
        r"(\.method public static p\(Lqk1;Ljava/lang/String;Ljava/lang/String;J\)Ljava/lang/String;.*?"
        r"iget-object p0, p0, Ly54;->i:Ljava/lang/String;\s+(?:\.line \d+\s+)*)"
        r"(return-object p0)",
        re.S,
    )
    if not p_return.search(txt):
        raise RuntimeError("s57.smali p() return anchor not found")
    txt = p_return.sub(
        r"\1invoke-static {p0}, Lcom/hdbyvv/fix/DouyinFixHelper;->patchImFetchUrl(Ljava/lang/String;)Ljava/lang/String;\n    move-result-object p0\n    \2",
        txt,
        count=1,
    )

    # 2) Patch s57.q() right after `iget-object p0, p0, Lqk1;->e:Ljava/util/Map;`
    q_anchor = re.compile(
        r"(\.method public static q\(Lqk1;\)Laa5;.*?"
        r"iget-object p0, p0, Lqk1;->e:Ljava/util/Map;)",
        re.S,
    )
    if not q_anchor.search(txt):
        raise RuntimeError("s57.smali q() anchor not found")
    txt = q_anchor.sub(
        r"\1\n"
        r"    invoke-static {v0, p0}, Lcom/hdbyvv/fix/DouyinFixHelper;->enrichImHeaders(Ljava/util/Map;Ljava/util/Map;)V\n"
        r"    invoke-virtual {v0}, Laa5;->b()Laa5;\n"
        r"    move-result-object p0\n"
        r"    return-object p0",
        txt,
        count=1,
    )

    write_text(p, txt)
    print("[PATCHED] s57.smali (fetch_rule=2 URL patch + enrichImHeaders Referer/fresh Cookie)")


def patch_j22(apk_work: str) -> None:
    p = find_smali(apk_work, "j22.smali")
    txt = read_text(p)
    target = "    invoke-direct {v0, v3}, Ldm1;-><init>([B)V"
    replacement = (
        "    invoke-static {v3}, Lcom/hdbyvv/fix/DouyinFixHelper;->decompressIfGzip([B)[B\n"
        "    move-result-object v3\n"
        "    invoke-direct {v0, v3}, Ldm1;-><init>([B)V"
    )
    if txt.count(target) != 1:
        raise RuntimeError(f"j22.smali expected 1 dm1 init match, found {txt.count(target)}")
    txt = txt.replace(target, replacement, 1)
    write_text(p, txt)
    print("[PATCHED] j22.smali (gzip auto-decompression before protobuf decode)")


def patch_t22(apk_work: str) -> None:
    p = find_smali(apk_work, "t22.smali")
    txt = read_text(p)
    old = """.method static constructor <clinit>()V
    .locals 3

    .line 1
    const-string v0, "WebcastAudioChatMessage"

    .line 2
    .line 3
    const-string v1, "WebcastFriendChatMessage"

    .line 4
    .line 5
    const-string v2, "WebcastChatMessage"

    .line 6
    .line 7
    filled-new-array {v2, v0, v1}, [Ljava/lang/String;"""
    new = """.method static constructor <clinit>()V
    .locals 4

    const-string v0, "WebcastAudioChatMessage"
    const-string v1, "WebcastFriendChatMessage"
    const-string v2, "WebcastChatMessage"
    const-string v3, "WebcastScreenChatMessage"
    filled-new-array {v2, v0, v1, v3}, [Ljava/lang/String;"""
    if old not in txt:
        raise RuntimeError("t22.smali <clinit> anchor not found")
    txt = txt.replace(old, new, 1)
    write_text(p, txt)
    print("[PATCHED] t22.smali (added WebcastScreenChatMessage)")


def install_helper_smali(helper_smali_dir: str, apk_work: str) -> None:
    # Put helper classes in smali_classes3 (or highest smali_classes*) to avoid 65k method limit in classes.dex
    smali_dirs = sorted(
        [d for d in os.listdir(apk_work) if d.startswith("smali")],
        key=lambda x: (len(x), x),
    )
    target_dir = os.path.join(apk_work, smali_dirs[-1], "com", "hdbyvv", "fix")
    if os.path.exists(target_dir):
        shutil.rmtree(target_dir)
    shutil.copytree(helper_smali_dir, target_dir)
    print(f"[INSTALLED] DouyinFixHelper smali -> {target_dir}")


def main() -> None:
    if len(sys.argv) != 3:
        print("Usage: apply_patch.py <apk_work_dir> <helper_smali_com_hdbyvv_fix_dir>")
        sys.exit(2)
    apk_work = sys.argv[1]
    helper_dir = sys.argv[2]
    install_helper_smali(helper_dir, apk_work)
    patch_vv5(apk_work)
    patch_n22(apk_work)
    patch_ls6(apk_work)
    patch_q32(apk_work)
    patch_s57(apk_work)
    patch_j22(apk_work)
    patch_t22(apk_work)
    print("[SUCCESS] All 7 Smali patches applied cleanly.")


if __name__ == "__main__":
    main()
