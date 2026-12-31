"""Strict compatibility checks for structurally located Douyin methods."""
import re

GAP = r'\s+(?:\.line \d+\s+)*'
SCREEN = "WebcastScreenChatMessage"
BASE_CHAT = {"WebcastChatMessage", "WebcastAudioChatMessage", "WebcastFriendChatMessage"}


def chat_types(body, owner):
    """Read the strings actually flowing into the initializer's stored Set.

    Reject unknown instructions, ambiguous writes, and registers not in the
    array. Merely finding SCREEN in a file is not sufficient.
    """
    code = [line.strip() for line in body.splitlines()
            if line.strip() and not line.strip().startswith((".line ", "#"))]
    if (len(code) < 12 or code[0] != ".method static constructor <clinit>()V"
            or code[-1] != ".end method"):
        raise ValueError("Unknown chat initializer")
    local = re.fullmatch(r'\.locals (\d+)', code[1])
    if not local:
        raise ValueError("Unknown chat local register count")
    locals_count = int(local[1])
    values = {}
    i = 2
    while i < len(code):
        match = re.fullmatch(r'const-string(?:/jumbo)? (v\d+), "(Webcast\w+Message)"', code[i])
        if not match:
            break
        if match[1] in values or int(match[1][1:]) >= locals_count:
            raise ValueError("Ambiguous chat string register")
        values[match[1]] = match[2]
        i += 1
    array = re.fullmatch(r'filled-new-array(\/range)? \{([^}]+)\}, \[Ljava/lang/String;', code[i])
    if not array:
        raise ValueError("Missing chat string array")
    if array[1]:
        span = re.fullmatch(r'v(\d+) \.\. v(\d+)', array[2])
        if not span or int(span[1]) > int(span[2]) or int(span[2]) >= locals_count:
            raise ValueError("Invalid chat array register range")
        registers = [f"v{n}" for n in range(int(span[1]), int(span[2]) + 1)]
    else:
        registers = array[2].split(", ")
    if len(registers) != len(values) or set(registers) != set(values):
        raise ValueError("Chat array does not contain exactly its initialized registers")
    messages = [values[reg] for reg in registers]
    if len(messages) != len(set(messages)) or not BASE_CHAT.issubset(messages):
        raise ValueError("Missing or duplicate base chat types")
    if len(code[i + 1:]) != 6:
        raise ValueError("Unexpected chat initializer tail")
    arr_result = re.fullmatch(r'move-result-object (v\d+)', code[i + 1])
    set_result = re.fullmatch(r'move-result-object (v\d+)', code[i + 3])
    if (not arr_result or not set_result
            or any(int(m[1][1:]) >= locals_count for m in (arr_result, set_result))
            or not re.fullmatch(r'invoke-static \{' + arr_result[1] + r'\}, L\w+;->\w+\(\[Ljava/lang/Object;\)Ljava/util/Set;', code[i + 2])
            or not re.fullmatch(r'sput-object ' + set_result[1] + r', L' + re.escape(owner) + r';->\w+:Ljava/util/Set;', code[i + 4])
            or code[i + 5] != "return-void"):
        raise ValueError("Chat array is not stored as the expected Set")
    return messages


def sdk_guard(dns_class):
    """Match the SDK 29 conditional immediately constructing the located DNS class.

    The register holding SDK_INT moved from v1 to v0 in upstream 1.0.7.
    Follow the same register through the conditional, singleton load and
    constructor rather than assuming an obfuscator's register allocation.
    """
    dns = r'L' + re.escape(dns_class) + r';'
    return (r'if-lt (?P<sdk>v\d+), (?P<minimum>v\d+), :cond_\w+'
            r'(?=' + GAP + r'sget-object (?P=sdk), (?P<singleton>L\w+;)->E:(?P=singleton)'
            + GAP + r'new-instance (?P=sdk), ' + dns + GAP
            + r'invoke-direct \{(?P=sdk), v\d+\}, ' + dns + r'-><init>\(I\)V)')


def find_sdk_guard(body, dns_class):
    pattern = sdk_guard(dns_class)
    matches = list(re.finditer(pattern, body))
    if not matches:
        return None
    if len(matches) != 1:
        raise ValueError('Multiple SDK guards for located DNS class')
    match = matches[0]
    pre = body[:match.start()]
    if (not re.search(r'sget ' + match['sdk'] + r', Landroid/os/Build\$VERSION;->SDK_INT:I', pre)
            or not re.search(r'const/16 ' + match['minimum'] + r', 0x1d\b', pre)):
        raise ValueError('SDK guard inputs do not match expected SDK_INT and API 29')
    return pattern



def patch_chat_initializer(body, owner):
    before = chat_types(body, owner)
    if SCREEN in before:
        return body
    # Retain the exact, original 1.0.6 rewrite for the three-entry layout.
    legacy = (r'\.locals 3' + GAP
              + r'const-string v0, "WebcastAudioChatMessage"' + GAP
              + r'const-string v1, "WebcastFriendChatMessage"' + GAP
              + r'const-string v2, "WebcastChatMessage"' + GAP
              + r'filled-new-array \{v2, v0, v1\}, \[Ljava/lang/String;')
    replacement = (
        '.locals 4\n'
        '    const-string v0, "WebcastAudioChatMessage"\n'
        '    const-string v1, "WebcastFriendChatMessage"\n'
        '    const-string v2, "WebcastChatMessage"\n'
        '    const-string v3, "WebcastScreenChatMessage"\n'
        '    filled-new-array {v2, v0, v1, v3}, [Ljava/lang/String;'
    )
    result, count = re.subn(legacy, replacement, body)
    if count != 1 or chat_types(result, owner) != before + [SCREEN]:
        raise ValueError("Unsupported legacy chat initializer")
    return result


def verify_chat_initializer(root):
    """Re-check the actual stored message Set after the signed APK is decoded."""
    methods = re.compile(r'(?ms)^\.method static constructor <clinit>\(\)V\n.*?^\.end method')
    matches = []
    for path in root.glob("smali*/*.smali"):
        text = path.read_text()
        if not all(message in text for message in BASE_CHAT):
            continue
        for body in methods.findall(text):
            if all(message in body for message in BASE_CHAT):
                matches.append((path, body))
    if len(matches) != 1:
        raise ValueError(f"Expected one rebuilt chat initializer, got {len(matches)}")
    path, body = matches[0]
    messages = chat_types(body, path.stem)
    if SCREEN not in messages:
        raise ValueError("Rebuilt chat Set does not contain WebcastScreenChatMessage")
    print("Verified rebuilt chat Set:", ", ".join(messages))


if __name__ == "__main__":
    import sys
    from pathlib import Path
    verify_chat_initializer(Path(sys.argv[1]))
