#!/usr/bin/env bash
set -euo pipefail
export PATH="$(ls -d "$ANDROID_HOME"/build-tools/* | sort -V | tail -1):$PATH"
mkdir -p work/tools work/helper_cls work/out
curl -fLsS --retry 3 -H 'Accept: application/octet-stream' "https://api.github.com/repos/leonwu85/HDBYvv/releases/assets/$ASSET" -o work/upstream.apk
echo "$DIGEST  work/upstream.apk" | sha256sum -c -
cert() {
  apksigner verify --print-certs "$1" | awk '/certificate SHA-256 digest:/ {print $NF}' | sort -u
}
test "$(cert work/upstream.apk)" = c06d6d53ccc0fbcc9709ba4acabacce2caf5492db1e74c79adf3f4e681580c94 || { echo 'Invalid upstream certificate'; exit 1; }
pkg() { aapt dump badging "$1" | sed -n '1p'; }
original=$(pkg work/upstream.apk)
echo "$original"
[[ $original == "package: name='com.hdbyvv.live' versionCode="*" versionName='$VERSION' "* ]]
curl -fsSL -o work/tools/apktool.jar \
  "https://github.com/iBotPeaches/Apktool/releases/download/v2.11.1/apktool_2.11.1.jar"
curl -fsSL -o work/tools/r8.jar \
  "https://dl.google.com/dl/android/maven2/com/android/tools/r8/8.5.35/r8-8.5.35.jar"
curl -fsSL -o work/tools/uber-apk-signer.jar \
  "https://github.com/patrickfav/uber-apk-signer/releases/download/v1.3.0/uber-apk-signer-1.3.0.jar"

sha256sum -c <<'EOF'
56d59c524fc764263ba8d345754d8daf55b1887818b15cd3b594f555d249e2db  work/tools/apktool.jar
4733945987ee0a840fafc34080b135259e01678412e07212b23f706334290294  work/tools/r8.jar
e1299fd6fcf4da527dd53735b56127e8ea922a321128123b9c32d619bba1d835  work/tools/uber-apk-signer.jar
EOF
javac --release 8 -d work/helper_cls android-patch/src/com/hdbyvv/fix/DouyinFixHelper.java
java -cp work/tools/r8.jar com.android.tools.r8.D8 \
  --min-api 23 --output work/helper_dex.zip work/helper_cls/com/hdbyvv/fix/*.class
java -jar work/tools/apktool.jar d -f -r work/helper_dex.zip -o work/helper_smali
java -jar work/tools/apktool.jar d -f work/upstream.apk -o work/apk_work
python3 android-patch/apply_patch.py work/apk_work work/helper_smali/smali/com/hdbyvv/fix
java -jar work/tools/apktool.jar b work/apk_work -o work/unsigned.apk
set -x
zipalign -P 16 -f 4 work/unsigned.apk work/aligned.apk
java -jar work/tools/uber-apk-signer.jar --skipZipAlign --apks work/aligned.apk --out work/signed --allowResign
apk="work/out/HDBYvv-$VERSION-fixed-android.apk"
cp work/signed/*.apk "$apk"
test "$(cert "$apk")" = 1e08a903aef9c3a721510b64ec764d01d3d094eb954161b62544ea8f187b5953
test "$(pkg "$apk" | cut -d"'" -f2,4,6)" = "$(echo "$original" | cut -d"'" -f2,4,6)"
zipalign -c -P 16 4 "$apk"
java -jar work/tools/apktool.jar d -f -r "$apk" -o work/check
set +x
for method in resolveDns ensureCookie decompressIfGzip patchImFetchUrl enrichImHeaders; do
  grep -rqF "DouyinFixHelper;->$method(" work/check/smali* --exclude=DouyinFixHelper.smali
done
grep -rqF WebcastScreenChatMessage work/check/smali* --exclude=DouyinFixHelper.smali
(cd work/out && sha256sum *.apk > SHA256SUMS)
