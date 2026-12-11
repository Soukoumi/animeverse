#!/usr/bin/env bash
# Fabrique Animeverse.apk sans Gradle : aapt2 + javac + d8 + apksigner (SDK Android dans C:/Users/Poli/dev/android-sdk).
# La clé de signature reste hors du dépôt (C:/Users/Poli/dev/animeverse.keystore) : la même clé est nécessaire pour les mises à jour.
set -euo pipefail
cd "$(dirname "$0")"
SDK="${ANDROID_SDK:-/c/Users/Poli/dev/android-sdk}"
BT="$SDK/build-tools/34.0.0"
JAR="$SDK/platforms/android-34/android.jar"
JDK="${JDK:-/c/Program Files/Java/jdk-17}"
KS="${KEYSTORE:-/c/Users/Poli/dev/animeverse.keystore}"
VC="${VERSION_CODE:-1}"; VN="${VERSION_NAME:-1.0}"
rm -rf build && mkdir -p build/gen build/classes build/dex build/assets/www
# l'interface est embarquée dans l'appli
cp ../../index.html ../../icon-192.png ../../icon-512.png build/assets/www/
"$BT/aapt2" compile --dir res -o build/res.zip
"$BT/aapt2" link -o build/base.apk -I "$JAR" --manifest AndroidManifest.xml --java build/gen \
  -A build/assets --min-sdk-version 26 --target-sdk-version 34 --version-code "$VC" --version-name "$VN" build/res.zip
"$JDK/bin/javac" -nowarn -source 8 -target 8 -bootclasspath "$JAR" -encoding UTF-8 -d build/classes \
  $(find src build/gen -name '*.java')
"$BT/d8.bat" --release --min-api 26 --lib "$JAR" --output build/dex $(find build/classes -name '*.class')
python - <<'PY'
import zipfile,shutil
# zip réécrit proprement : resources.arsc reste non compressé (exigé par Android 11+)
src=zipfile.ZipFile("build/base.apk")
with zipfile.ZipFile("build/unsigned.apk","w") as z:
    for i in src.infolist():
        n=zipfile.ZipInfo(i.filename,i.date_time); n.compress_type=zipfile.ZIP_STORED if i.filename=="resources.arsc" or i.filename.endswith(".png") else zipfile.ZIP_DEFLATED
        z.writestr(n,src.read(i.filename))
    z.write("build/dex/classes.dex","classes.dex",zipfile.ZIP_DEFLATED)
PY
"$BT/zipalign.exe" -f 4 build/unsigned.apk build/aligned.apk
if [ ! -f "$KS" ]; then
  "$JDK/bin/keytool" -genkeypair -keystore "$KS" -alias animeverse -keyalg RSA -keysize 2048 -validity 10000 \
    -storepass android -keypass android -dname "CN=Animeverse" >/dev/null
fi
"$BT/apksigner.bat" sign --ks "$KS" --ks-pass pass:android --key-pass pass:android --out build/Animeverse.apk build/aligned.apk
"$BT/apksigner.bat" verify build/Animeverse.apk && ls -la build/Animeverse.apk
