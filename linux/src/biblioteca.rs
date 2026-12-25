//! Qué juegos hay instalados, cómo se abren y dónde está su portada.

use serde::{Deserialize, Serialize};
use serde_json::Value;
use std::collections::{HashMap, HashSet};
use std::path::{Path, PathBuf};
use std::process::{Command, Stdio};

#[derive(Clone, Copy, PartialEq, Eq, Debug, Hash)]
pub enum Origen {
    Steam,
    Epic,
    Gog,
    Lutris,
    Sistema,
}

impl Origen {
    pub const TODOS: [Self; 5] = [Self::Steam, Self::Epic, Self::Gog, Self::Lutris, Self::Sistema];

    pub fn nombre(self) -> &'static str {
        match self {
            Self::Steam => "Steam",
            Self::Epic => "Epic Games",
            Self::Gog => "GOG",
            Self::Lutris => "Lutris",
            Self::Sistema => "Sistema",
        }
    }
}

#[derive(Clone, Debug, PartialEq)]
pub struct Juego {
    pub id: String,
    pub nombre: String,
    pub origen: Origen,
    pub orden: Vec<String>,
    pub portada: Option<PathBuf>,
    /// De dónde bajar la portada si no está en el disco.
    pub url: Option<String>,
    /// Variable que su lanzador le pone al proceso del juego: así se sabe que está abierto.
    pub marca: Option<String>,
}

pub fn casa(r: &str) -> PathBuf {
    PathBuf::from(std::env::var_os("HOME").unwrap_or_default()).join(r)
}

fn existe(programa: &str) -> bool {
    std::env::var_os("PATH").is_some_and(|p| std::env::split_paths(&p).any(|d| d.join(programa).is_file()))
}

fn json(p: &Path) -> Value {
    std::fs::read(p).ok().and_then(|b| serde_json::from_slice(&b).ok()).unwrap_or_default()
}

fn texto(v: &Value, clave: &str) -> Option<String> {
    v.get(clave)?.as_str().filter(|t| !t.is_empty()).map(str::to_owned)
}

pub fn todos() -> Vec<Juego> {
    let mut v = steam();
    v.extend(heroic());
    v.extend(lutris());
    let mut vistos: HashSet<String> = v.iter().map(|j| j.nombre.to_lowercase()).collect();
    // Steam y Lutris también dejan accesos directos: solo cuenta el primero.
    v.extend(del_sistema().into_iter().filter(|j| vistos.insert(j.nombre.to_lowercase())));
    v
}

// ---------- Steam ----------

/// Los pares "clave" "valor" de un archivo de Steam, sin mirar en qué grupo están.
fn vdf(t: &str) -> Vec<(String, String)> {
    t.lines()
        .filter_map(|l| {
            let mut p = Vec::new();
            let mut c = l.trim().chars();
            while let Some(x) = c.next() {
                if x != '"' {
                    continue;
                }
                let mut s = String::new();
                while let Some(x) = c.next() {
                    match x {
                        '"' => break,
                        '\\' => s.extend(c.next()),
                        x => s.push(x),
                    }
                }
                p.push(s);
            }
            let mut p = p.into_iter();
            Some((p.next()?, p.next()?))
        })
        .collect()
}

fn steam() -> Vec<Juego> {
    let raices = [".steam/steam", ".local/share/Steam", ".var/app/com.valvesoftware.Steam/.local/share/Steam", "snap/steam/common/.local/share/Steam"];
    let mut v = Vec::new();
    let mut vistas = HashSet::new();
    for r in raices.map(casa) {
        let Ok(raiz) = r.canonicalize() else { continue };
        if !vistas.insert(raiz.clone()) {
            continue;
        }
        let flatpak = raiz.to_string_lossy().contains("com.valvesoftware.Steam");
        let mut carpetas = vec![raiz.clone()];
        let t = std::fs::read_to_string(raiz.join("steamapps/libraryfolders.vdf")).unwrap_or_default();
        carpetas.extend(vdf(&t).into_iter().filter(|(k, _)| k == "path").map(|(_, p)| PathBuf::from(p)));
        let mut hechas = HashSet::new();
        for c in carpetas {
            let c = c.canonicalize().unwrap_or(c);
            if !hechas.insert(c.clone()) {
                continue;
            }
            for a in std::fs::read_dir(c.join("steamapps")).into_iter().flatten().flatten() {
                let n = a.file_name().to_string_lossy().into_owned();
                if n.starts_with("appmanifest_") && n.ends_with(".acf") {
                    let t = std::fs::read_to_string(a.path()).unwrap_or_default();
                    v.extend(de_steam(&t, &raiz, flatpak));
                }
            }
        }
    }
    let mut ids = HashSet::new();
    v.retain(|j: &Juego| ids.insert(j.id.clone()));
    v
}

fn de_steam(ficha: &str, raiz: &Path, flatpak: bool) -> Option<Juego> {
    let m: HashMap<String, String> = vdf(ficha).into_iter().rev().collect();
    let (id, nombre) = (m.get("appid")?.clone(), m.get("name")?.clone());
    // Proton, los entornos de ejecución y demás no son juegos. El bit 4 quiere decir «instalado del todo».
    let herramienta = ["Proton", "Steam Linux Runtime", "Steamworks", "SteamVR"].iter().any(|h| nombre.starts_with(h));
    let entero = m.get("StateFlags").and_then(|f| f.parse::<u32>().ok()).unwrap_or(4) & 4 != 0;
    if herramienta || !entero || !id.chars().all(|c| c.is_ascii_digit()) {
        return None;
    }
    let cache = raiz.join("appcache/librarycache");
    let mut portada = [cache.join(&id).join("library_600x900.jpg"), cache.join(format!("{id}_library_600x900.jpg"))].into_iter().find(|p| p.is_file());
    if portada.is_none() {
        // En las versiones nuevas va dentro de otra carpeta con nombre al azar.
        portada = std::fs::read_dir(cache.join(&id)).into_iter().flatten().flatten().map(|d| d.path().join("library_600x900.jpg")).find(|p| p.is_file());
    }
    let mut orden: Vec<String> = if flatpak { ["flatpak", "run", "com.valvesoftware.Steam"].map(String::from).into() } else { vec!["steam".into()] };
    orden.push(format!("steam://rungameid/{id}"));
    Some(Juego {
        url: Some(format!("https://cdn.cloudflare.steamstatic.com/steam/apps/{id}/library_600x900.jpg")),
        marca: Some(format!("SteamAppId={id}")),
        id: format!("steam-{id}"),
        nombre,
        origen: Origen::Steam,
        orden,
        portada,
    })
}

// ---------- Heroic (Epic y GOG) ----------

fn heroic() -> Vec<Juego> {
    let mut v = Vec::new();
    for (dir, flatpak) in [(".config/heroic", false), (".var/app/com.heroicgameslauncher.hgl/config/heroic", true)] {
        let dir = casa(dir);
        if !dir.is_dir() {
            continue;
        }
        let epic = json(&dir.join("store_cache/legendary_library.json"));
        let instalados = json(&dir.join("legendaryConfig/legendary/installed.json"));
        let ids: HashSet<String> = instalados.as_object().map(|o| o.keys().cloned().collect()).unwrap_or_default();
        v.extend(de_heroic(&epic, "library", &ids, Origen::Epic, "legendary", flatpak));

        let gog = json(&dir.join("store_cache/gog_library.json"));
        let instalados = json(&dir.join("gog_store/installed.json"));
        let ids = instalados["installed"].as_array().map(|l| l.iter().filter_map(|j| texto(j, "appName")).collect()).unwrap_or_default();
        v.extend(de_heroic(&gog, "games", &ids, Origen::Gog, "gog", flatpak));
    }
    v
}

fn de_heroic(cache: &Value, clave: &str, instalados: &HashSet<String>, origen: Origen, motor: &str, flatpak: bool) -> Vec<Juego> {
    let lista = cache[clave].as_array().cloned().unwrap_or_default();
    lista
        .iter()
        .filter_map(|j| {
            let app = texto(j, "app_name").filter(|a| instalados.contains(a))?;
            let mut orden: Vec<String> = if flatpak {
                ["flatpak", "run", "com.heroicgameslauncher.hgl"].map(String::from).into()
            } else if existe("heroic") {
                vec!["heroic".into()]
            } else {
                // El AppImage no está en el PATH, pero registra sus enlaces.
                vec!["xdg-open".into()]
            };
            orden.push(format!("heroic://launch/{motor}/{app}"));
            Some(Juego {
                id: format!("{motor}-{app}"),
                nombre: texto(j, "title")?,
                origen,
                orden,
                portada: None,
                url: texto(j, "art_square").or_else(|| texto(j, "art_cover")).filter(|u| u.starts_with("https://")),
                marca: Some(format!("HEROIC_APP_NAME={app}")),
            })
        })
        .collect()
}

// ---------- Lutris ----------

fn lutris() -> Vec<Juego> {
    if !existe("lutris") {
        return Vec::new();
    }
    let r = Command::new("lutris").args(["--list-games", "--installed", "--json"]).stdin(Stdio::null()).stderr(Stdio::null()).output();
    r.map(|r| de_lutris(&String::from_utf8_lossy(&r.stdout))).unwrap_or_default()
}

fn de_lutris(salida: &str) -> Vec<Juego> {
    // Antes de la lista puede escribir avisos.
    let lista: Vec<Value> = salida.find('[').and_then(|i| serde_json::from_str(&salida[i..]).ok()).unwrap_or_default();
    lista
        .iter()
        .filter_map(|j| {
            let (id, nombre, slug) = (j.get("id")?.as_i64()?, texto(j, "name")?, texto(j, "slug")?);
            let sitios = [".local/share/lutris/coverart", ".cache/lutris/coverart"];
            Some(Juego {
                id: format!("lutris-{slug}"),
                orden: vec!["lutris".into(), format!("lutris:rungameid/{id}")],
                portada: sitios.iter().map(|d| casa(d).join(format!("{slug}.jpg"))).find(|p| p.is_file()),
                marca: Some(format!("GAME_NAME={nombre}")),
                nombre,
                origen: Origen::Lutris,
                url: None,
            })
        })
        .collect()
}

// ---------- Los del menú de apps ----------

fn del_sistema() -> Vec<Juego> {
    let datos = std::env::var("XDG_DATA_DIRS").ok().filter(|v| !v.is_empty()).unwrap_or_else(|| "/usr/local/share:/usr/share".into());
    let mut dirs = vec![casa(".local/share"), casa(".local/share/flatpak/exports/share"), "/var/lib/flatpak/exports/share".into()];
    dirs.extend(datos.split(':').map(PathBuf::from));
    let mut vistos = HashSet::new();
    let mut v = Vec::new();
    for d in &dirs {
        for a in std::fs::read_dir(d.join("applications")).into_iter().flatten().flatten() {
            let n = a.file_name().to_string_lossy().into_owned();
            if let Some(id) = n.strip_suffix(".desktop").filter(|_| vistos.insert(n.clone())) {
                v.extend(std::fs::read_to_string(a.path()).ok().and_then(|t| de_desktop(id, &t)));
            }
        }
    }
    v
}

fn de_desktop(id: &str, t: &str) -> Option<Juego> {
    let mut m: HashMap<&str, &str> = HashMap::new();
    let mut dentro = false;
    for l in t.lines().map(str::trim) {
        if l.starts_with('[') {
            dentro = l == "[Desktop Entry]";
        } else if let Some((k, v)) = l.split_once('=').filter(|_| dentro) {
            m.entry(k.trim()).or_insert(v.trim());
        }
    }
    let categorias: Vec<&str> = m.get("Categories")?.split(';').collect();
    let orden = argumentos(m.get("Exec")?);
    // Un lanzador, un emulador o una tienda no son un juego.
    const LANZADORES: [&str; 13] = ["steam", "lutris", "heroic", "bottles", "protonup", "gamehub", "retroarch", "emulator", "dolphin-emu", "pcsx", "rpcs3", "minigalaxy", "juegos"];
    let bajo = id.to_lowercase();
    if !categorias.contains(&"Game")
        || categorias.iter().any(|c| ["Emulator", "PackageManager", "Utility", "Settings", "System"].contains(c))
        || m.get("NoDisplay") == Some(&"true")
        || m.get("Hidden") == Some(&"true")
        || (LANZADORES.iter().any(|l| bajo.contains(l)) && !orden.iter().any(|o| o.contains("rungameid")))
    {
        return None;
    }
    let steam = orden.iter().find_map(|o| o.strip_prefix("steam://rungameid/")).map(|i| format!("SteamAppId={i}"));
    Some(Juego { id: format!("app-{id}"), nombre: (*m.get("Name[es]").or(m.get("Name"))?).into(), origen: Origen::Sistema, orden, portada: None, url: None, marca: steam })
}

/// Las palabras de Exec, sin los huecos para archivos (%f, %U...).
fn argumentos(orden: &str) -> Vec<String> {
    let mut v = Vec::new();
    let (mut p, mut comillas) = (String::new(), false);
    let mut c = orden.chars();
    while let Some(x) = c.next() {
        match x {
            '"' => comillas = !comillas,
            '\\' if comillas => p.extend(c.next()),
            '%' if !comillas => p.extend(c.next().filter(|x| *x == '%')),
            ' ' if !comillas => v.push(std::mem::take(&mut p)),
            x => p.push(x),
        }
    }
    v.push(p);
    v.retain(|p| !p.is_empty());
    v
}

// ---------- Abrir y contar el tiempo ----------

/// Lo abre en su propia sesión: al cerrar Juegos, el juego sigue. Devuelve su proceso.
pub fn lanzar(orden: &[String]) -> std::io::Result<u32> {
    use std::os::unix::process::CommandExt;
    let mut c = Command::new(&orden[0]);
    c.args(&orden[1..]).current_dir(casa("")).stdin(Stdio::null()).stdout(Stdio::null()).stderr(Stdio::null());
    // SAFETY: setsid no reserva memoria ni toca nada compartido con el proceso padre.
    unsafe {
        c.pre_exec(|| {
            libc::setsid();
            Ok(())
        });
    }
    let mut h = c.spawn()?;
    let pid = h.id();
    // Hay que recoger el proceso cuando termine, o se quedaría como zombi.
    std::thread::spawn(move || h.wait());
    Ok(pid)
}

/// Los identificadores de los juegos abiertos.
pub fn abiertos(juegos: &[Juego], lanzados: &HashMap<String, u32>) -> HashSet<String> {
    let mut r: HashSet<String> = lanzados.iter().filter(|(_, p)| Path::new(&format!("/proc/{p}")).exists()).map(|(i, _)| i.clone()).collect();
    let marcas: HashMap<&[u8], &str> = juegos.iter().filter_map(|j| Some((j.marca.as_ref()?.as_bytes(), j.id.as_str()))).collect();
    let numero = |n: &std::ffi::OsStr| n.to_string_lossy().chars().all(|c| c.is_ascii_digit());
    for p in std::fs::read_dir("/proc").into_iter().flatten().flatten().filter(|p| numero(&p.file_name())) {
        // Los procesos de otros usuarios no se pueden leer, ni hace falta.
        if let Ok(e) = std::fs::read(p.path().join("environ")) {
            r.extend(e.split(|b| *b == 0).filter_map(|v| marcas.get(v)).map(|i| i.to_string()));
        }
    }
    r
}

// ---------- Lo que se guarda ----------

#[derive(Serialize, Deserialize, Default, Clone)]
#[serde(default)]
pub struct Guardado {
    pub favoritos: HashSet<String>,
    pub ocultos: HashSet<String>,
    /// Segundos jugados y última vez (segundos desde 1970), por juego.
    pub tiempo: HashMap<String, u64>,
    pub ultima: HashMap<String, u64>,
    pub por_nombre: bool,
    pub en_ventana: bool,
    pub sin_internet: bool,
}

impl Guardado {
    fn ruta() -> PathBuf {
        std::env::var_os("XDG_CONFIG_HOME").map_or_else(|| casa(".config"), PathBuf::from).join("juegos/juegos.json")
    }

    pub fn cargar() -> Self {
        let r = Self::ruta();
        let Ok(b) = std::fs::read(&r) else { return Self::default() };
        serde_json::from_slice(&b).unwrap_or_else(|_| {
            // Dañado: se aparta en vez de pisarlo.
            let _ = std::fs::rename(&r, r.with_extension("dañado"));
            Self::default()
        })
    }

    pub fn guardar(&self) {
        let r = Self::ruta();
        let nuevo = r.with_extension("nuevo");
        let Ok(t) = serde_json::to_vec_pretty(self) else { return };
        let _ = std::fs::create_dir_all(r.parent().unwrap()).and_then(|_| std::fs::write(&nuevo, t)).and_then(|_| std::fs::rename(&nuevo, &r));
    }
}

#[cfg(test)]
mod pruebas {
    use super::*;

    const FICHA: &str = "\"AppState\"\n{\n\t\"appid\"\t\t\"620\"\n\t\"name\"\t\t\"Portal \\\"2\\\"\"\n\t\"StateFlags\"\t\t\"4\"\n\t\"UserConfig\"\n\t{\n\t\t\"name\"\t\t\"otro\"\n\t}\n}";

    #[test]
    fn lee_una_ficha_de_steam() {
        let j = de_steam(FICHA, Path::new("/x"), false).unwrap();
        assert_eq!((j.id.as_str(), j.nombre.as_str()), ("steam-620", "Portal \"2\""));
        assert_eq!(j.orden, ["steam", "steam://rungameid/620"]);
        assert!(de_steam(&FICHA.replace("Portal", "Proton 9.0"), Path::new("/x"), false).is_none());
        assert!(de_steam(&FICHA.replace("\"4\"", "\"1026\""), Path::new("/x"), false).is_none());
    }

    #[test]
    fn heroic_solo_los_instalados() {
        let c: Value = serde_json::from_str(r#"{"library":[{"app_name":"a","title":"Uno","art_square":"https://x/y.jpg"},{"app_name":"b","title":"Dos"}]}"#).unwrap();
        let v = de_heroic(&c, "library", &HashSet::from(["a".into()]), Origen::Epic, "legendary", false);
        assert_eq!(v.len(), 1);
        assert_eq!(v[0].orden.last().unwrap(), "heroic://launch/legendary/a");
        assert_eq!(v[0].url.as_deref(), Some("https://x/y.jpg"));
    }

    #[test]
    fn lutris_con_avisos_delante() {
        let v = de_lutris("INFO algo\n[{\"id\": 3, \"slug\": \"celeste\", \"name\": \"Celeste\", \"runner\": \"linux\"}]\n");
        assert_eq!(v[0].orden, ["lutris", "lutris:rungameid/3"]);
        assert!(de_lutris("sin lista").is_empty());
    }

    #[test]
    fn del_menu_solo_juegos() {
        let t = "[Desktop Entry]\nName=SuperTux\nExec=\"/opt/un sitio/supertux\" %f\nCategories=Game;ArcadeGame;\n";
        assert_eq!(de_desktop("supertux", t).unwrap().orden, ["/opt/un sitio/supertux"]);
        assert!(de_desktop("net.lutris.Lutris", t).is_none());
        assert!(de_desktop("gimp", &t.replace("Game;ArcadeGame", "Graphics")).is_none());
        let s = "[Desktop Entry]\nName=Portal\nExec=steam steam://rungameid/620\nCategories=Game;\n";
        assert_eq!(de_desktop("Portal", s).unwrap().marca.as_deref(), Some("SteamAppId=620"));
    }

    #[test]
    fn encuentra_un_juego_abierto() {
        let mut j = de_steam(FICHA, Path::new("/x"), false).unwrap();
        j.marca = Some("JUEGOS_PRUEBA=620".into());
        let mut h = Command::new("sleep").arg("5").env("JUEGOS_PRUEBA", "620").spawn().unwrap();
        std::thread::sleep(std::time::Duration::from_millis(100));
        assert!(abiertos(&[j], &HashMap::new()).contains("steam-620"));
        let _ = h.kill();
        let _ = h.wait();
    }
}
