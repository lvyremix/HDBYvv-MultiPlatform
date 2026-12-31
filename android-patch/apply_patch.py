"""Locate unique structural anchors, independent of obfuscated class names."""
import re
import shutil
import sys
from pathlib import Path
from compat import find_sdk_guard, patch_chat_initializer

root, helper = map(Path, sys.argv[1:])
H = "Lcom/hdbyvv/fix/DouyinFixHelper;->"
methods = re.compile(r'(?ms)^\.method [^\n]*\n.*?^\.end method')
targets = {}
sdk_candidates = []
def register(key, path, body):
    if key in targets:
        raise ValueError(f"Ambiguous {key}: {targets[key][0]} and {path}")
    targets[key] = (path, body)
    print("Located", key, path.name, body.splitlines()[0])

for path in root.glob("smali*/*.smali"):
    text = path.read_text()
    if not any(x in text for x in ('live.douyin.com','WebcastAudioChatMessage','ttwid=', 'SDK_INT:I','im/fetch','invoke-direct {v0, v3},','Ljava/lang/String;Ljava/lang/String;J)Ljava/lang/String;')):
        continue
    for match in methods.finditer(text):
        body = match[0]
        sig = body.split('\n',1)[0]
        if "live.douyin.com" in body and "->NO_PROXY:" in body:
            register("proxy",path,body)
        if "live.douyin.com" in body and sig.endswith("(Ljava/lang/String;)Ljava/util/List;") and ":pswitch_0" in body:
            register("dns",path,body)
        if "WebcastAudioChatMessage" in body and "WebcastFriendChatMessage" in body and "<clinit>" in sig:
            register("chat",path,body)
        if "ttwid=" in text and sig.endswith("(Ljava/lang/String;)Ljava/util/Map;") and "public static" in sig and ".locals 5" in body:
            register("cookie",path,body)
        if "ttwid=" in body and sig.endswith("()Ljava/util/Map;") and "iget-object p0, p0," in body:
            register("headers",path,body)
        if re.search(r'invoke-direct \{v0, v3\}, (L\w+;)-><init>\(\[B\)V.*?invoke-direct \{v0, v7\}, \1-><init>\(\[B\)V',body,re.S):
            register("gzip",path,body)
        if '/webcast/im/fetch/' in body and 'support_wrds' in body and sig.endswith(';Ljava/lang/String;Ljava/lang/String;J)Ljava/lang/String;'):
            register("url",path,body)
        if '"https://live.douyin.com"' in body and '"referer"' in body and re.search(r'public static \w+\(L\w+;\)L\w+;',sig) and 'iget-object p0, p0,' in body:
            register("im",path,body)
        if "SDK_INT:I" in body and "<clinit>" in sig:
            sdk_candidates.append((path, body))

dns_class = targets["dns"][0].stem
sdk_patterns = {}
for path, body in sdk_candidates:
    pattern = find_sdk_guard(body, dns_class)
    if pattern:
        register("sdk", path, body)
        sdk_patterns["sdk"] = pattern
if "sdk" not in targets:
    raise ValueError("No unique SDK guard for the located DNS class")

def once(body, pattern, replacement):
    hits=list(re.finditer(pattern,body,re.M))
    if len(hits)!=1:
        raise ValueError(f"Expected one {pattern} in {body.splitlines()[0]}, got {len(hits)}")
    return re.sub(pattern,replacement,body,count=1,flags=re.M)

def replace_method(key, new):
    path, old = targets[key]
    text=path.read_text()
    if text.count(old)!=1:
        raise ValueError("Overlapping or duplicate method: "+key)
    if old != new:
        path.write_text(text.replace(old,new))
    targets[key]=(path,new)

def change(key, pattern, replacement):
    replace_method(key, once(targets[key][1], pattern, replacement))

if targets["cookie"][0]!=targets["headers"][0]:
    raise ValueError("Cookie methods disagree")
gap=r'\s+(?:\.line \d+\s+)*'
change("proxy",r'const-string v3, "live\.douyin\.com"'+gap+r'invoke-static \{v2, v3\}, L\w+;->\w+\(Ljava/lang/Object;Ljava/lang/Object;\)Z'+gap+r'move-result v2'+gap+r'if-eqz v2, :cond_\w+', 'const/4 v2, 0x1')
change("proxy",r'sget-object v3, Ljava/net/Proxy;->NO_PROXY:Ljava/net/Proxy;'+gap+r'invoke-virtual \{v2, v3\}, L\w+;->\w+\(Ljava/net/Proxy;\)V', 'nop')
def hook(reg,name,desc):
    return f'invoke-static {{{reg}}}, {H}{name}{desc}\n    move-result-object {reg}'
cookie=hook('p0','ensureCookie','(Ljava/lang/String;)Ljava/lang/String;')
change("cookie",r'^    \.locals 5$',r'\g<0>\n    '+cookie)
change("headers",r'iget-object p0, p0, L\w+;->\w+:Ljava/lang/String;',r'\g<0>\n    '+cookie)
change("gzip",r'invoke-direct \{v0, v3\}, L\w+;-><init>\(\[B\)V',hook("v3","decompressIfGzip","([B)[B")+r'\n    \g<0>')
chat_path, chat_body = targets["chat"]
patched_chat = patch_chat_initializer(chat_body, chat_path.stem)
if patched_chat == chat_body:
    print("Upstream already registers WebcastScreenChatMessage; preserving chat initializer")
replace_method("chat", patched_chat)

change("sdk", sdk_patterns["sdk"], "nop")
change("dns",r':pswitch_0(?='+gap+r'sget-object p0, (L\w+;)->E:\1)',r'\g<0>\n    '+hook('p1','resolveDns','(Ljava/lang/String;)Ljava/util/List;').replace('move-result-object p1','move-result-object p0')+r'\n    return-object p0')
if targets['url'][0]!=targets['im'][0]:
    raise ValueError("IM methods disagree")
change('url',r'iget-object p0, p0, L\w+;->\w+:Ljava/lang/String;'+gap+'return-object p0',lambda m:m[0].replace("return-object p0",hook('p0','patchImFetchUrl','(Ljava/lang/String;)Ljava/lang/String;')+'\n    return-object p0'))
im=targets['im'][1]
ret=im.splitlines()[0].split(')')[-1]
tail=re.findall(r'invoke-virtual \{v0\}, '+re.escape(ret)+r'->\w+\(\)'+re.escape(ret),im)
if not tail:
    raise ValueError('Missing original IM map finalizer')
change('im',r'iget-object p0, p0, L\w+;->\w+:Ljava/util/Map;',r'\g<0>\n    invoke-static {v0, p0}, '+H+'enrichImHeaders(Ljava/util/Map;Ljava/util/Map;)V\n    '+tail[-1]+'\n    move-result-object p0\n    return-object p0')
if len(set(p for p,_ in targets.values()))!=7:
    raise ValueError("Unexpected class overlap")
dirs=sorted(root.glob("smali*"),key=lambda p:(len(p.name),p.name))
shutil.copytree(helper,dirs[-1]/'com/hdbyvv/fix')
print("All seven target classes validated; required patches applied")

