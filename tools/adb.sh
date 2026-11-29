# Source this: shortcuts for driving an emulator or device. A=serial selects one.
export MSYS_NO_PATHCONV=1
export ADB="$LOCALAPPDATA/Android/Sdk/platform-tools/adb.exe"
adbx() { "$ADB" ${A:+-s $A} "$@"; }
key() { for k in "$@"; do adbx shell input keyevent "KEYCODE_$k"; done; }
shot() { mkdir -p shots; adbx exec-out screencap -p > "shots/$1.png"; }
# Visible texts, for checks without looking at a picture.
texts() { adbx shell uiautomator dump /sdcard/ui.xml >/dev/null 2>&1; adbx exec-out cat /sdcard/ui.xml | grep -oE 'text="[^"]+"' | cut -d'"' -f2 | tr '\n' '|'; echo; }
errors() { adbx logcat -d | grep -E -A12 "FATAL EXCEPTION" | head -40; }
build() { JAVA_HOME="/c/Program Files/Android/Android Studio/jbr" ANDROID_HOME="$LOCALAPPDATA/Android/Sdk" ./gradlew "$@" -q 2>&1 | grep -E '^(e:|FAIL|\*|>|  )' | head -40; }
# Install the debug app and its test app, then load the test playlist (needs test-streams.ps1).
seed() { adbx reverse tcp:8780 tcp:8780 >/dev/null; adbx install -r -g app/build/outputs/apk/debug/app-x86_64-debug.apk >/dev/null; adbx install -r app/build/outputs/apk/androidTest/debug/*.apk >/dev/null; adbx shell am instrument -w -e class app.quacktv.SeedTest -e seed true ${1:+-e url $1} app.quacktv.debug.test/androidx.test.runner.AndroidJUnitRunner | tail -2; }
launch() { adbx shell am force-stop app.quacktv.debug; adbx shell am start -W -n app.quacktv.debug/app.quacktv.MainActivity | grep TotalTime; }
# Tap the middle of the first element with this exact text.
tap() { local t=$(printf '%s' "$1" | sed 's/[][\.*^$()+?{}|]/\&/g'); adbx shell uiautomator dump /sdcard/ui.xml >/dev/null 2>&1; set -- $(adbx exec-out cat /sdcard/ui.xml | grep -oE "text=\"$t\"[^>]*bounds=\"\[[0-9]+,[0-9]+\]\[[0-9]+,[0-9]+\]\"" | head -1 | grep -oE 'bounds=.*' | grep -oE '[0-9]+' | tr '\n' ' '); [ -n "$1" ] && adbx shell input tap $(( ($1 + $3) / 2 )) $(( ($2 + $4) / 2 )) || echo "not found"; }
