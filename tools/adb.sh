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
