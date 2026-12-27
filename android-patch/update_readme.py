import json
import os
import re
from pathlib import Path

version, date, digest, tag = (os.environ[k] for k in ("VERSION","DATE","DIGEST","TAG"))
url = f"https://github.com/lvyremix/HDBYvv-MultiPlatform/releases/download/{tag}/HDBYvv-{version}-fixed-android.apk"
readme = Path("README.md")
line = f"<!-- android -->[下载 Android {version} 修复版（{date}）]({url})<!-- /android -->"
text, count = re.subn(r"<!-- android -->.*?<!-- /android -->",line,readme.read_text())
if count != 1:
    raise ValueError("Missing or duplicate Android download marker")
readme.write_text(text)
Path("android-patch/upstream.json").write_text(json.dumps(dict(version=version,date=date,digest=digest),indent=2)+"\n")
