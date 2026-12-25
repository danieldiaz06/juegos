#!/bin/bash
# Prueba en una pantalla virtual con juegos inventados. prueba.sh <programa> <carpeta de capturas>
set -e
J=$1; C=$2
mkdir -p "$C"
export HOME; HOME=$(mktemp -d)
unset XDG_CONFIG_HOME XDG_DATA_HOME XDG_CURRENT_DESKTOP WAYLAND_DISPLAY
S=$HOME/.local/share/Steam/steamapps; mkdir -p "$S" "$HOME/bin" "$HOME/.local/share/applications" "$HOME/.config/juegos"
n=0
for t in "Costa Brava Rally" "Faro del Norte" "Reino de Musgo" "Órbita 9" "Ciudad de Papel" "Última Parada" Mareas Eco "Pista Libre" "Bosque Rojo" "Tinta" "Cumbre"; do
  n=$((n + 1)); printf '"AppState"\n{\n"appid" "99900%s"\n"name" "%s"\n"StateFlags" "4"\n}\n' $n "$t" > "$S/appmanifest_$n.acf"
done
printf '[Desktop Entry]\nName=Ajedrez\nExec=true\nCategories=Game;\n' > "$HOME/.local/share/applications/ajedrez.desktop"
H=$HOME/.config/heroic; mkdir -p "$H/store_cache" "$H/legendaryConfig/legendary"
echo '{"library":[{"app_name":"uno","title":"Valle Dorado"}]}' > "$H/store_cache/legendary_library.json"
echo '{"uno":{}}' > "$H/legendaryConfig/legendary/installed.json"
D=$(date +%s)
printf '{"favoritos":["steam-999002"],"tiempo":{"steam-999001":75600,"steam-999002":5400},"ultima":{"steam-999001":%s,"steam-999002":%s},"sin_internet":true}' "$D" $((D - 90000)) > "$HOME/.config/juegos/juegos.json"
# Un Steam de mentira que apunta qué le piden y abre un «juego» con su marca.
cat > "$HOME/bin/steam" <<'X'
#!/bin/bash
echo "$1" > "$HOME/pedido"
SteamAppId=${1##*/} exec sleep 12
X
chmod +x "$HOME/bin/steam"; export PATH=$HOME/bin:$PATH

$J lista | tee "$HOME/lista"
test "$(wc -l < "$HOME/lista")" = 14

Xvfb :9 -noreset -screen 0 1920x1080x24 +extension GLX &
trap 'kill $(jobs -p) 2> /dev/null' EXIT
sleep 2
export DISPLAY=:9 LIBGL_ALWAYS_SOFTWARE=1
openbox & sleep 1
$J & N=$!
sleep 5
foto() { import -window root "$C/juegos-$1.png"; }
foto 1-inicio
xdotool key Tab; sleep 1.5
xdotool key Right; xdotool key Down; sleep 1.5
foto 2-biblioteca
xdotool type --delay 60 "orbi"; sleep 1
foto 3-buscar
xdotool key F2; sleep 1
foto 4-opciones
xdotool key Return
sleep 7
foto 5-jugando
grep -q steam://rungameid/999004 "$HOME/pedido"
xdotool key F1; sleep 1; xdotool key Up; sleep 0.3; xdotool key Return # Salir
wait $N
# Ha contado el tiempo del juego abierto.
grep -A6 '"tiempo"' "$HOME/.config/juegos/juegos.json" | grep -q steam-999004
