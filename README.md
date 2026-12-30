<p align="center"><img src="assets/icono.png" width="112" alt="Icono de Juegos"></p>

<h1 align="center">Juegos</h1>

<p align="center">Todos los juegos del PC en una biblioteca: Epic, Steam, GOG, sueltos y PS4. Para Windows, Linux y Android.</p>

<p align="center"><a href="README.en.md">Read in English</a></p>

![Juegos](docs/screenshots/games.png)

Tu biblioteca de juegos en una ventana, con el mismo estilo oscuro que el resto de mis apps: todos los juegos del PC juntos, con sus portadas, para abrirlos desde un solo sitio.

## Instalar en Windows

**[Descarga JuegosSetup.exe](https://github.com/danieldiaz06/juegos/releases/latest/download/JuegosSetup.exe)** y ábrelo (no pide permisos de administrador). Como no está firmado, Windows puede avisar: *Más información → Ejecutar de todas formas*. Instala la app en `%LOCALAPPDATA%\Programs\Juegos` y la añade al menú Inicio (y, si quieres, al escritorio). `Juegos.exe` también funciona suelto.

Se actualiza sola: al salir de la app se instala la versión nueva, si la hay, sin cambiar tus ajustes.

Lo que sigue describe la versión de **Windows**. Las de [Linux](#linux) y [Android](#android) son más sencillas.

## Qué juegos encuentra

| De dónde | Cómo | Cómo se abren |
|---|---|---|
| **Epic Games** | La lista de instalados del lanzador nuevo (`%LOCALAPPDATA%\com.epicgames.eglv2`) y del antiguo | Con Epic, como desde su biblioteca (hace falta para iniciar sesión) |
| **Steam** | Las bibliotecas de `libraryfolders.vdf` | Con Steam |
| **GOG** | El registro de GOG | Su ejecutable |
| **Juegos instalados por su cuenta** (sin tienda) | Los programas instalados que son juegos (instaladores sin editor, o con archivos de motor de juego: Unity, Unreal, Bink, steam_api…) y cada carpeta dentro de `Games` o `Juegos` en cualquier disco | Su ejecutable principal (el más grande y con nombre parecido al del juego) |
| **Juegos con su propio lanzador** | Su acceso directo del menú Inicio o del escritorio: Roblox, Minecraft (Minecraft Launcher, Prism y otros lanzadores), Lunar Client, Badlion, League of Legends, VALORANT, Genshin Impact | Con ese acceso directo, así sigue funcionando cuando el lanzador se actualiza |
| **PS4** | Cada carpeta con `sce_sys\param.sfo` y `eboot.bin` dentro de `PS4` en cualquier disco | Con el emulador shadPS4 (la primera vez pregunta dónde está) |
| **A mano** | *Añadir juego* o arrastrando un `.exe` o acceso directo a la ventana | Lo que añadiste |

Más carpetas de juegos o de PS4: *Ajustes → Carpetas de juegos / Carpetas de PS4*.

## Portadas

- Epic y Steam: las que ya tiene guardadas su lanzador (si la copia que guarda es pequeña y se vería borrosa, se descarga la grande de su tienda).
- Juegos instalados por su cuenta y juegos añadidos: se busca el nombre en la tienda de Steam; si no está (Forza Motorsport 7, por ejemplo), en la Microsoft Store, que tiene la portada de los juegos de Xbox y PC. Una secuela no vale por el original: «Forza Motorsport 7» no coge «Forza Motorsport».
- PS4: la portada de la Microsoft Store si el juego también salió en Xbox (UFC 4); si no, el icono cuadrado y la imagen de fondo del propio juego.
- Roblox, Minecraft, League of Legends, VALORANT y Genshin Impact: su portada de la Microsoft Store.
- Si no se encuentra nada, sale el icono del juego sobre un color.
- Clic derecho → *Portada* para elegir una imagen tuya o volver a buscarla (útil tras cambiar el nombre).

Se guardan en `%LOCALAPPDATA%\Juegos\portadas`. Solo se envía a internet el nombre del juego, a la tienda de Steam y a la Microsoft Store. *Ajustes → Buscar portadas en internet* lo desactiva.

## Modo consola

![Modo consola](docs/screenshots/console.png)

La biblioteca a pantalla completa, para usarla desde el sofá con mando, teclado o ratón. La app se abre como la
dejaste: **F11** cambia entre consola y escritorio.

| | Mando Xbox | PlayStation | Teclado |
|---|---|---|---|
| Moverse | cruceta o stick izquierdo | igual | flechas |
| Jugar / elegir | A | ✕ | Intro |
| Volver | B | ○ | Esc |
| Rendimiento | X | □ | F3 |
| Favorito | Y | △ | F4 |
| Cambiar de sección | LB / RB | L1 / R1 | Tab, Re Pág / Av Pág |
| Opciones del juego | Menú | Options | F2 |
| Menú (ordenar, suspender, apagar…) | Vista | Share | F1 |

- Los botones que salen abajo son los de lo último que hayas tocado: mando de Xbox, de PlayStation o teclado.
  Con DS4Windows salen los de PlayStation, aunque los juegos vean un mando de Xbox.
- Con el teclado, escribe en cualquier sitio para buscar.
- Al cerrar un juego, Juegos vuelve a ponerse delante, aunque no lo hayas abierto desde aquí. Tiene que estar abierta (minimizada vale).
- *Menú → Abrir al encender el equipo* la arranca con Windows.
- Añadir juegos, carpetas y portadas se hace en el modo escritorio.

**Rendimiento.** Si está instalado [Monitor](https://github.com/danieldiaz06/monitor), la consola lo abre en segundo
plano, enseña las temperaturas y el uso, y deja elegir qué datos salen sobre el juego, dónde y con qué tamaño. El panel
solo sale sobre el juego que esté delante, y al cerrar Juegos se cierra también el Monitor que haya abierto.

## Uso en el escritorio

- **Clic** en una portada: se ve arriba en grande, con *Jugar*, favorito, carpeta y más opciones.
- **Doble clic**, **Intro** o el botón ▶ que sale al pasar el ratón: jugar. Al jugar la ventana se minimiza (*Ajustes → Minimizar al jugar*).
- **Flechas** para moverte por las portadas; **escribe** en cualquier sitio para buscar; **F5** vuelve a buscar juegos.
- **Barra lateral**: Todos, Recientes, Favoritos y cada plataforma. *Ocultos* aparece si ocultas alguno.
- **Ordenar** (botón junto al buscador): últimos jugados, nombre o tiempo jugado.
- **Clic derecho** en un juego: jugar, favorito, cambiar el nombre, la portada o el ejecutable, abrir su carpeta, ocultarlo, poner a cero el tiempo.

**Tiempo jugado**: cada 5 segundos mira qué programas abiertos están en la carpeta de cada juego. Solo cuenta mientras la app Juegos está abierta (minimizada vale).

Ajustes y datos (favoritos, tiempo, nombres…) en `%APPDATA%\Juegos\config.json`.

## Linux

![Juegos en Linux](docs/screenshots/linux.png)

**[Descarga Juegos-x86_64](https://github.com/danieldiaz06/juegos/releases/latest/download/Juegos-x86_64)** e instálalo; después sale en el menú de apps:

```bash
chmod +x Juegos-x86_64 && ./Juegos-x86_64 instalar
```

La biblioteca en modo consola, a pantalla completa o en una ventana (F11), con los mismos botones de mando y teclas que en
Windows. También con el ratón: un clic elige, otro juega y el derecho abre las opciones.

| De dónde | Cómo se abren |
|---|---|
| **Steam** (también Flatpak y Snap) | Con Steam |
| **Epic y GOG**, instalados con [Heroic](https://heroicgameslauncher.com) | Con Heroic |
| **Lutris** | Con Lutris |
| Los del menú de apps en la categoría Juegos | Directamente |

- Portadas: las que guarda Steam o Lutris y, si faltan, las de la tienda de Steam o de Epic y GOG. Se pueden desactivar en *Menú*.
- Favoritos, ocultos, tiempo jugado (mientras Juegos está abierta), buscar escribiendo, suspender y apagar.
- `juegos lista` escribe en el terminal lo que encuentra y `juegos desinstalar` la quita. Los datos están en `~/.config/juegos`.

No tiene PS4, añadir juegos a mano, elegir portadas ni el panel de rendimiento. Necesita glibc 2.35 o posterior (Ubuntu
22.04, Debian 12, Fedora 36, Arch…) y `curl` para las portadas y las actualizaciones. Está probada con bibliotecas inventadas en una
pantalla virtual; con un mando y con juegos de verdad, todavía no.

## Android

![Juegos en Android](docs/screenshots/android.jpg)

**[Descarga Juegos.apk](https://github.com/danieldiaz06/juegos/releases/latest/download/Juegos.apk)** (Android 8 o posterior) y ábrelo.

- Salen los juegos instalados, los últimos que has abierto desde aquí primero. Con **+** añades emuladores u otras apps.
- **Mantener pulsado**: favorito, quitar de la biblioteca o ver su información.
- Con mando: cruceta para moverse, A jugar, Y favorito, Menú opciones y LB / RB para cambiar de sección.

La primera actualización pide permiso; desde Android 12 las siguientes se instalan solas. No cuenta el tiempo jugado, porque
Android lo guarda aparte y habría que darle acceso al uso de todas las apps.

## Código

La versión de Linux (Rust) está en [`linux/`](linux) y la de Android (Kotlin, sin librerías) en [`android/`](android). La de
Windows:

- `src\App.cs`: arranque y una sola instancia.
- `src\Library.cs`: buscar juegos (Epic, Steam, GOG, PS4, programas instalados, carpetas), portadas, abrir juegos y tiempo jugado.
- `src\JuegosWindow.cs`: la ventana.
- `src\Consola.cs`: el modo consola. `src\Windows.cs`: el arranque con Windows. `src\Vuelta.cs`: volver al cerrar un juego. `src\Mando.cs`: los mandos (XInput y PlayStation). `src\MonitorLink.cs`: la conexión con Monitor.
- `src\FolderPicker.cs`: el selector de carpetas de Windows.
- `setup\JuegosSetup.cs`: el instalador.

Para revisar el diseño: `Juegos.exe --shot captura.png [nombre de un juego]` guarda una imagen de la ventana y se cierra.
Con `--shot captura.png --consola "Next,Right,Perf"`, la del modo consola tras esos pasos. `--demo` al final usa juegos inventados.

## Compilar

```powershell
.\build.ps1
```

Solo hace falta Windows 10/11 (.NET Framework 4.8 viene de serie). La primera vez descarga el
compilador oficial de C# (Roslyn) de NuGet en `.tools\`. Genera `dist\Juegos.exe` y su instalador
`dist\JuegosSetup.exe`. `Shared\` es el código común de mis apps de Windows (interop con Win32, tema
oscuro, diálogos e instalador); cada app lleva su propia copia para compilarse sola.

Forma parte de mis apps (Calendario, Recordatorios, Notas, Dock, Reloj y Juegos):
cada una es independiente, pero todas comparten estilo e iconos.

## Licencia

[MIT](LICENSE)
