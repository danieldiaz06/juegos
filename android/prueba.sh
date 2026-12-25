#!/bin/bash
# Prueba en el emulador de GitHub Actions. No trae juegos: se añaden unas apps, y se maneja con los botones de un mando.
set -e
P=com.misapps.juegos
mkdir -p capturas
adb root; sleep 2; adb wait-for-device
adb install -r "$1"
adb logcat -c
adb shell am start -W -n $P/.MainActivity
sleep 3
adb exec-out screencap -p > capturas/juegos-vacio.png
adb shell am force-stop $P
D=/data/data/$P/shared_prefs
printf '<?xml version="1.0" encoding="utf-8" standalone="yes" ?>\n<map><set name="anadidos"><string>com.google.android.youtube</string><string>com.android.chrome</string><string>com.google.android.apps.maps</string><string>com.google.android.gm</string><string>com.google.android.deskclock</string><string>com.google.android.calendar</string></set></map>\n' > juegos.xml
adb push juegos.xml /data/local/tmp/juegos.xml
adb shell "mkdir -p $D; cp /data/local/tmp/juegos.xml $D/juegos.xml; chown -R \$(stat -c %u:%g /data/data/$P) $D; restorecon -R $D"
adb shell am start -W -n $P/.MainActivity
sleep 3
adb shell input keyevent DPAD_RIGHT; sleep 1
adb shell input keyevent DPAD_DOWN; sleep 1
adb shell input keyevent BUTTON_Y; sleep 1
adb exec-out screencap -p > capturas/juegos-todos.png
adb shell input keyevent BUTTON_START; sleep 2
adb exec-out screencap -p > capturas/juegos-opciones.png
adb shell input keyevent BACK; sleep 1
adb shell input keyevent BUTTON_R1; sleep 1
adb exec-out screencap -p > capturas/juegos-favoritos.png
adb shell cat $D/juegos.xml | grep -A1 favoritos
adb shell input keyevent BUTTON_A; sleep 4
# Se ha abierto el elegido.
! adb shell dumpsys activity activities | grep ResumedActivity | grep -q $P
if adb logcat -d -s AndroidRuntime:E | grep "$P"; then exit 1; fi
