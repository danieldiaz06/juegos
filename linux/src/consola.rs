//! La biblioteca en pantalla, como una consola: para mando, teclado o ratón.

use crate::actualizar;
use crate::biblioteca::{self, Guardado, Juego, Origen};
use crate::mando::{self, Control, Orden};
use crate::portadas::Portadas;
use eframe::egui::epaint::Mesh;
use eframe::egui::{self, Align2, Color32, FontFamily, FontId, Key, Pos2, Rect, Sense, Stroke, StrokeKind, Vec2, ViewportCommand, pos2, vec2};
use std::collections::{HashMap, HashSet};
use std::sync::mpsc::{Receiver, channel};
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant, SystemTime, UNIX_EPOCH};

const CLARO: Color32 = Color32::from_rgb(0xEC, 0xEC, 0xEE);
const TENUE: Color32 = Color32::from_rgb(0xB4, 0xB4, 0xBA);
const FONDO: Color32 = Color32::from_rgb(0x0E, 0x0E, 0x10);
const COLORES: [(u8, u8, u8); 8] = [(0xD8, 0x5C, 0x27), (0x28, 0x7C, 0xB8), (0x3F, 0x8E, 0x4C), (0x68, 0x4D, 0xC8), (0xC6, 0x97, 0x2C), (0xB8, 0x36, 0x4A), (0x1E, 0x9A, 0x92), (0xBE, 0x4F, 0x93)];

#[derive(Clone, Copy, PartialEq, Debug)]
enum Seccion {
    Inicio,
    Biblioteca,
    Favoritos,
    De(Origen),
    Ocultos,
}

impl Seccion {
    fn nombre(self) -> &'static str {
        match self {
            Self::Inicio => "Inicio",
            Self::Biblioteca => "Biblioteca",
            Self::Favoritos => "Favoritos",
            Self::De(o) => o.nombre(),
            Self::Ocultos => "Ocultos",
        }
    }
}

#[derive(Clone, PartialEq, Debug)]
enum Accion {
    Jugar(String),
    Favorito(String),
    Ocultar(String),
    ACero(String),
    PorNombre,
    Ventana,
    Portadas,
    Buscar,
    Preguntar(&'static str, &'static [&'static str]),
    Orden(&'static [&'static str]),
    Salir,
}

struct Cuadro {
    titulo: String,
    lineas: Vec<(String, Accion)>,
    elegida: usize,
}

type Lanzados = Arc<Mutex<(Vec<Juego>, HashMap<String, u32>)>>;

pub struct Consola {
    juegos: Vec<Juego>,
    guardado: Guardado,
    portadas: Portadas,
    seccion: Seccion,
    elegido: usize,
    busqueda: String,
    /// Desplazamiento de la fila o la rejilla, y adónde va.
    corrido: f32,
    cuadro: Option<Cuadro>,
    mando: Receiver<(Orden, Control)>,
    control: Control,
    llegan: Receiver<Vec<Juego>>,
    buscando: bool,
    abiertos: Receiver<HashSet<String>>,
    jugando: HashSet<String>,
    lanzados: Lanzados,
    contado: Instant,
    aviso: Option<(String, Instant)>,
    columnas: usize,
    empezado: bool,
    /// Ya se ha dicho que hay una versión nueva.
    avisado: bool,
    bateria: (Option<String>, Instant),
}

fn ahora() -> u64 {
    SystemTime::now().duration_since(UNIX_EPOCH).map_or(0, |d| d.as_secs())
}

/// Minúsculas y sin acentos.
fn simple(t: &str) -> String {
    let cambia = |c| match c {
        'á' | 'à' | 'ä' => 'a',
        'é' | 'è' | 'ë' => 'e',
        'í' | 'ì' | 'ï' => 'i',
        'ó' | 'ò' | 'ö' => 'o',
        'ú' | 'ù' | 'ü' => 'u',
        'ñ' => 'n',
        c => c,
    };
    t.to_lowercase().chars().map(cambia).collect()
}

fn letra(tam: f32) -> FontId {
    FontId::new(tam, FontFamily::Proportional)
}

fn negrita(tam: f32) -> FontId {
    FontId::new(tam, FontFamily::Name("negrita".into()))
}

fn color_de(id: &str) -> Color32 {
    let n = id.bytes().fold(5381u32, |h, b| h.wrapping_mul(33) ^ u32::from(b));
    let (r, g, b) = COLORES[n as usize % COLORES.len()];
    Color32::from_rgb(r, g, b)
}

fn mezcla(a: Color32, b: Color32, k: f32) -> Color32 {
    let m = |x: u8, y: u8| (f32::from(x) + (f32::from(y) - f32::from(x)) * k) as u8;
    Color32::from_rgb(m(a.r(), b.r()), m(a.g(), b.g()), m(a.b(), b.b()))
}

fn tiempo(s: u64) -> String {
    match s {
        0..60 => "Sin jugar".into(),
        60..3600 => format!("{} min jugados", s / 60),
        _ => format!("{} h jugadas", s / 3600),
    }
}

fn hace(t: u64) -> String {
    match ahora().saturating_sub(t) / 86400 {
        0 => "Última vez hoy".into(),
        1 => "Última vez ayer".into(),
        d @ 2..60 => format!("Última vez hace {d} días"),
        d => format!("Última vez hace {} meses", d / 30),
    }
}

fn hora() -> String {
    unsafe {
        let mut t: libc::tm = std::mem::zeroed();
        let s = libc::time(std::ptr::null_mut());
        libc::localtime_r(&s, &mut t);
        format!("{}:{:02}", t.tm_hour, t.tm_min)
    }
}

fn bateria() -> Option<String> {
    std::fs::read_dir("/sys/class/power_supply").ok()?.flatten().find_map(|d| {
        let leer = |n: &str| std::fs::read_to_string(d.path().join(n)).unwrap_or_default().trim().to_owned();
        // Los mandos inalámbricos también salen ahí, con «scope» de dispositivo.
        (leer("type") == "Battery" && leer("scope") != "Device").then(|| format!("{} %{}", leer("capacity"), if leer("status") == "Charging" { " cargando" } else { "" }))
    })
}

impl Consola {
    pub fn nueva(cc: &eframe::CreationContext) -> Self {
        let ctx = &cc.egui_ctx;
        ctx.set_theme(egui::Theme::Dark);
        let mut f = egui::FontDefinitions::empty();
        for (n, b) in [("texto", &include_bytes!("../fuentes/texto.ttf")[..]), ("negrita", &include_bytes!("../fuentes/negrita.ttf")[..])] {
            f.font_data.insert(n.into(), Arc::new(egui::FontData::from_static(b)));
        }
        for (familia, n) in [(FontFamily::Proportional, "texto"), (FontFamily::Monospace, "texto"), (FontFamily::Name("negrita".into()), "negrita")] {
            f.families.insert(familia, vec![n.into()]);
        }
        ctx.set_fonts(f);

        let lanzados: Lanzados = Default::default();
        let (tx, abiertos) = channel();
        let (l, c) = (lanzados.clone(), ctx.clone());
        std::thread::spawn(move || {
            loop {
                std::thread::sleep(Duration::from_secs(5));
                let (juegos, pids) = l.lock().map(|g| g.clone()).unwrap_or_default();
                if tx.send(biblioteca::abiertos(&juegos, &pids)).is_err() {
                    return;
                }
                c.request_repaint();
            }
        });
        let mut s = Self {
            juegos: Vec::new(),
            guardado: Guardado::cargar(),
            portadas: Portadas::nuevas(ctx.clone()),
            seccion: Seccion::Inicio,
            elegido: 0,
            busqueda: String::new(),
            corrido: 0.0,
            cuadro: None,
            mando: mando::escuchar(ctx.clone()),
            control: Control::Teclado,
            llegan: channel().1,
            buscando: false,
            abiertos,
            jugando: HashSet::new(),
            lanzados,
            contado: Instant::now(),
            aviso: None,
            columnas: 1,
            empezado: false,
            avisado: false,
            bateria: (bateria(), Instant::now()),
        };
        s.buscar(ctx);
        s
    }

    fn buscar(&mut self, ctx: &egui::Context) {
        let (tx, rx) = channel();
        let c = ctx.clone();
        (self.llegan, self.buscando) = (rx, true);
        std::thread::spawn(move || {
            let _ = tx.send(biblioteca::todos());
            c.request_repaint();
        });
    }

    fn secciones(&self) -> Vec<Seccion> {
        let mut v = vec![Seccion::Inicio, Seccion::Biblioteca];
        let visible = |j: &&Juego| !self.guardado.ocultos.contains(&j.id);
        if self.juegos.iter().filter(visible).any(|j| self.guardado.favoritos.contains(&j.id)) {
            v.push(Seccion::Favoritos);
        }
        v.extend(Origen::TODOS.into_iter().filter(|o| self.juegos.iter().filter(visible).any(|j| j.origen == *o)).map(Seccion::De));
        if self.juegos.iter().any(|j| self.guardado.ocultos.contains(&j.id)) {
            v.push(Seccion::Ocultos);
        }
        v
    }

    fn lista(&self) -> Vec<usize> {
        let g = &self.guardado;
        let b = simple(self.busqueda.trim());
        let mut v: Vec<usize> = (0..self.juegos.len())
            .filter(|&i| {
                let j = &self.juegos[i];
                let suya = match self.seccion {
                    Seccion::Favoritos => g.favoritos.contains(&j.id),
                    Seccion::De(o) => j.origen == o,
                    _ => true,
                };
                suya && g.ocultos.contains(&j.id) == (self.seccion == Seccion::Ocultos) && (b.is_empty() || simple(&j.nombre).contains(&b))
            })
            .collect();
        let nombre = |i: &usize| simple(&self.juegos[*i].nombre);
        v.sort_by_cached_key(nombre);
        if self.seccion == Seccion::Inicio || !g.por_nombre {
            v.sort_by_key(|&i| std::cmp::Reverse(g.ultima.get(&self.juegos[i].id).copied().unwrap_or(0)));
        }
        v
    }

    fn avisar(&mut self, t: impl Into<String>) {
        self.aviso = Some((t.into(), Instant::now()));
    }

    fn hacer(&mut self, a: Accion, ctx: &egui::Context) {
        self.cuadro = None;
        match a {
            Accion::Jugar(id) => {
                let Some(j) = self.juegos.iter().find(|j| j.id == id).cloned() else { return };
                match biblioteca::lanzar(&j.orden) {
                    Ok(pid) => {
                        // Con lanzador, el proceso que se abre no es el juego: para eso está la marca.
                        if j.marca.is_none()
                            && let Ok(mut l) = self.lanzados.lock()
                        {
                            l.1.insert(id.clone(), pid);
                        }
                        self.guardado.ultima.insert(id, ahora());
                        self.avisar(format!("Abriendo {}…", j.nombre));
                    }
                    Err(_) => self.avisar(format!("No se ha podido abrir {}. ¿Está instalado «{}»?", j.nombre, j.orden[0])),
                }
            }
            Accion::Favorito(id) => {
                if !self.guardado.favoritos.remove(&id) {
                    self.guardado.favoritos.insert(id);
                }
            }
            Accion::Ocultar(id) => {
                if !self.guardado.ocultos.remove(&id) {
                    self.guardado.ocultos.insert(id);
                }
            }
            Accion::ACero(id) => {
                self.guardado.tiempo.remove(&id);
            }
            Accion::PorNombre => self.guardado.por_nombre = !self.guardado.por_nombre,
            Accion::Portadas => self.guardado.sin_internet = !self.guardado.sin_internet,
            Accion::Ventana => {
                self.guardado.en_ventana = !self.guardado.en_ventana;
                ctx.send_viewport_cmd(ViewportCommand::Fullscreen(!self.guardado.en_ventana));
            }
            Accion::Buscar => self.buscar(ctx),
            Accion::Preguntar(que, orden) => {
                self.cuadro = Some(Cuadro { titulo: format!("¿{que} el equipo?"), lineas: vec![("Cancelar".into(), Accion::Orden(&[])), (que.into(), Accion::Orden(orden))], elegida: 0 });
                return;
            }
            Accion::Orden(o) => {
                if !o.is_empty() && biblioteca::lanzar(&o.iter().map(|s| s.to_string()).collect::<Vec<_>>()).is_err() {
                    self.avisar("Este sistema no lo permite.");
                }
                return;
            }
            Accion::Salir => ctx.send_viewport_cmd(ViewportCommand::Close),
        }
        self.guardado.guardar();
        // Al quitar el último de una sección, la sección desaparece.
        if !self.secciones().contains(&self.seccion) {
            self.seccion = Seccion::Inicio;
        }
        self.elegido = self.elegido.min(self.lista().len().saturating_sub(1));
    }

    fn opciones(&self, j: &Juego) -> Cuadro {
        let g = &self.guardado;
        let id = || j.id.clone();
        let mut lineas = vec![
            ("Jugar".into(), Accion::Jugar(id())),
            (if g.favoritos.contains(&j.id) { "Quitar de favoritos" } else { "Añadir a favoritos" }.into(), Accion::Favorito(id())),
            (if g.ocultos.contains(&j.id) { "Dejar de ocultar" } else { "Ocultar" }.into(), Accion::Ocultar(id())),
        ];
        if g.tiempo.contains_key(&j.id) {
            lineas.push(("Poner a cero el tiempo jugado".into(), Accion::ACero(id())));
        }
        Cuadro { titulo: j.nombre.clone(), lineas, elegida: 0 }
    }

    fn menu(&self) -> Cuadro {
        let g = &self.guardado;
        let lineas = [
            (if g.por_nombre { "Ordenar por última vez" } else { "Ordenar por nombre" }, Accion::PorNombre),
            (if g.en_ventana { "Pantalla completa" } else { "Ver en una ventana" }, Accion::Ventana),
            (if g.sin_internet { "Bajar las portadas que falten" } else { "No bajar portadas de internet" }, Accion::Portadas),
            ("Volver a buscar juegos", Accion::Buscar),
            ("Suspender", Accion::Orden(&["systemctl", "suspend"])),
            ("Reiniciar", Accion::Preguntar("Reiniciar", &["systemctl", "reboot"])),
            ("Apagar", Accion::Preguntar("Apagar", &["systemctl", "poweroff"])),
            ("Salir de Juegos", Accion::Salir),
        ];
        Cuadro { titulo: "Menú".into(), lineas: lineas.map(|(t, a)| (t.to_owned(), a)).into(), elegida: 0 }
    }

    fn ordenar(&mut self, o: Orden, ctx: &egui::Context) {
        if let Some(c) = &mut self.cuadro {
            let n = c.lineas.len();
            match o {
                Orden::Arriba => c.elegida = (c.elegida + n - 1) % n,
                Orden::Abajo => c.elegida = (c.elegida + 1) % n,
                Orden::Aceptar => {
                    let a = c.lineas[c.elegida].1.clone();
                    self.hacer(a, ctx);
                }
                Orden::Volver | Orden::Opciones | Orden::Menu => self.cuadro = None,
                _ => {}
            }
            return;
        }
        let lista = self.lista();
        let ultimo = lista.len().saturating_sub(1);
        let juego = lista.get(self.elegido).map(|&i| self.juegos[i].clone());
        let paso = if self.seccion == Seccion::Inicio { 0 } else { self.columnas };
        match o {
            Orden::Izquierda => self.elegido = self.elegido.saturating_sub(1),
            Orden::Derecha => self.elegido = (self.elegido + 1).min(ultimo),
            Orden::Arriba => self.elegido = self.elegido.checked_sub(paso).unwrap_or(self.elegido),
            Orden::Abajo => {
                // Desde la penúltima fila se baja aunque debajo no haya justo uno.
                if self.elegido / self.columnas.max(1) < ultimo / self.columnas.max(1) {
                    self.elegido = (self.elegido + paso).min(ultimo);
                }
            }
            Orden::Aceptar => {
                if let Some(j) = juego {
                    self.hacer(Accion::Jugar(j.id), ctx);
                }
            }
            Orden::Favorito => {
                if let Some(j) = juego {
                    self.hacer(Accion::Favorito(j.id), ctx);
                }
            }
            Orden::Opciones => self.cuadro = juego.map(|j| self.opciones(&j)),
            Orden::Menu => self.cuadro = Some(self.menu()),
            Orden::Volver => {
                if self.busqueda.is_empty() {
                    self.ir(Seccion::Inicio);
                } else {
                    self.busqueda.clear();
                    self.elegido = 0;
                }
            }
            Orden::Antes | Orden::Despues => {
                let s = self.secciones();
                let i = s.iter().position(|x| *x == self.seccion).unwrap_or(0);
                self.ir(s[(i + if o == Orden::Antes { s.len() - 1 } else { 1 }) % s.len()]);
            }
        }
    }

    fn ir(&mut self, s: Seccion) {
        if s != self.seccion {
            (self.seccion, self.elegido, self.corrido) = (s, 0, 0.0);
        }
    }

    fn entradas(&mut self, ctx: &egui::Context) {
        let (sucesos, foco) = ctx.input(|i| (i.events.clone(), i.focused));
        while let Ok((o, c)) = self.mando.try_recv() {
            // Con un juego delante, el mando es para el juego.
            if foco {
                self.control = c;
                self.ordenar(o, ctx);
            }
        }
        for s in sucesos {
            match s {
                egui::Event::Text(t) if self.cuadro.is_none() => {
                    // El espacio solo cuenta en medio de una búsqueda.
                    if !(self.busqueda.is_empty() && t.trim().is_empty()) {
                        self.busqueda += &t;
                        self.elegido = 0;
                        if self.seccion == Seccion::Inicio {
                            self.ir(Seccion::Biblioteca);
                        }
                    }
                    self.control = Control::Teclado;
                }
                egui::Event::Key { key, pressed: true, modifiers, .. } => {
                    self.control = Control::Teclado;
                    let o = match key {
                        Key::ArrowLeft => Orden::Izquierda,
                        Key::ArrowRight => Orden::Derecha,
                        Key::ArrowUp => Orden::Arriba,
                        Key::ArrowDown => Orden::Abajo,
                        Key::Enter => Orden::Aceptar,
                        Key::Escape => Orden::Volver,
                        Key::F1 => Orden::Menu,
                        Key::F2 => Orden::Opciones,
                        Key::F4 if !modifiers.alt => Orden::Favorito,
                        Key::Tab if modifiers.shift => Orden::Antes,
                        Key::Tab | Key::PageDown => Orden::Despues,
                        Key::PageUp => Orden::Antes,
                        Key::F5 => {
                            self.buscar(ctx);
                            continue;
                        }
                        Key::F11 => {
                            self.hacer(Accion::Ventana, ctx);
                            continue;
                        }
                        Key::Backspace => {
                            self.busqueda.pop();
                            self.elegido = 0;
                            continue;
                        }
                        _ => continue,
                    };
                    self.ordenar(o, ctx);
                }
                _ => {}
            }
        }
    }

    fn contar(&mut self) {
        while let Ok(a) = self.abiertos.try_recv() {
            // Si el equipo ha estado suspendido no se cuenta de golpe.
            let s = self.contado.elapsed().as_secs().min(10);
            self.contado = Instant::now();
            for id in &a {
                *self.guardado.tiempo.entry(id.clone()).or_default() += s;
                self.guardado.ultima.insert(id.clone(), ahora());
            }
            let cambia = a != self.jugando;
            self.jugando = a;
            if cambia || (!self.jugando.is_empty() && ahora() % 60 < 5) {
                self.guardado.guardar();
            }
        }
    }

    // ---------- Dibujo ----------

    fn portada(&mut self, ui: &egui::Ui, i: usize, r: Rect, marcada: bool, e: f32) {
        let j = self.juegos[i].clone();
        let radio = 14.0 * e;
        let p = ui.painter();
        if marcada {
            p.rect_stroke(r.expand(7.0 * e), radio + 7.0 * e, Stroke::new(4.0 * e, Color32::WHITE), StrokeKind::Inside);
        }
        if let Some(t) = self.portadas.de(&j, !self.guardado.sin_internet) {
            egui::Image::new((t.id(), r.size())).corner_radius(radio).paint_at(ui, r);
        } else {
            let c = color_de(&j.id);
            // Redondeado y con degradado: las esquinas van aparte, lisas.
            p.rect_filled(r, radio, mezcla(c, Color32::BLACK, 0.45));
            p.rect_filled(Rect::from_min_size(r.min, vec2(r.width(), radio * 2.0)), egui::CornerRadius { nw: radio as u8, ne: radio as u8, sw: 0, se: 0 }, mezcla(c, Color32::BLACK, 0.1));
            degradado(p, Rect::from_min_max(pos2(r.left(), r.top() + radio), pos2(r.right(), r.bottom() - radio)), mezcla(c, Color32::BLACK, 0.1), mezcla(c, Color32::BLACK, 0.45));
            let g = p.layout(j.nombre.clone(), negrita(18.0 * e), Color32::WHITE, r.width() - 20.0 * e);
            let mitad = g.size() / 2.0;
            p.galley(pos2(r.left() + 10.0 * e, r.center().y - mitad.y), g, Color32::WHITE);
        }
        if self.guardado.favoritos.contains(&j.id) {
            estrella(p, pos2(r.right() - 22.0 * e, r.top() + 22.0 * e), 10.0 * e, Color32::from_rgb(0xFF, 0xCC, 0x00));
        }
        if self.jugando.contains(&j.id) {
            let b = Rect::from_min_size(pos2(r.left() + 10.0 * e, r.top() + 10.0 * e), vec2(92.0 * e, 28.0 * e));
            p.rect_filled(b, 14.0 * e, Color32::from_rgb(0x23, 0x9A, 0x55));
            p.text(b.center(), Align2::CENTER_CENTER, "Jugando", letra(15.0 * e), Color32::WHITE);
        }
    }

    fn pintar(&mut self, ui: &mut egui::Ui) {
        let ctx = ui.ctx().clone();
        let r = ui.max_rect();
        let e = (r.height() / 1080.0).min(r.width() / 1500.0).max(0.45);
        let margen = 80.0 * e;
        let lista = self.lista();
        self.elegido = self.elegido.min(lista.len().saturating_sub(1));
        let actual = lista.get(self.elegido).copied();

        // Fondo: el color del juego elegido, que cambia poco a poco.
        let meta = actual.map_or(Color32::from_rgb(0x40, 0x40, 0x4A), |i| color_de(&self.juegos[i].id));
        let canal = |n: u8, v: u8| ctx.animate_value_with_time(egui::Id::unique(("fondo", n)), f32::from(v), 0.4) as u8;
        let c = Color32::from_rgb(canal(0, meta.r()), canal(1, meta.g()), canal(2, meta.b()));
        let p = ui.painter().clone();
        p.rect_filled(r, 0.0, FONDO);
        let mut m = Mesh::default();
        for (x, y, k) in [(r.left(), r.top(), 0.12), (r.right(), r.top(), 0.30), (r.right(), r.top() + r.height() * 0.85, 0.0), (r.left(), r.top() + r.height() * 0.85, 0.0), (r.center().x + r.width() * 0.1, r.top() + r.height() * 0.25, 0.42)] {
            m.colored_vertex(pos2(x, y), mezcla(FONDO, c, k));
        }
        for (a, b) in [(0, 1), (1, 2), (2, 3), (3, 0)] {
            m.add_triangle(a, b, 4);
        }
        p.add(m);

        // Secciones, batería y hora.
        let y = r.top() + 56.0 * e;
        let mut x = r.left() + margen;
        for s in self.secciones() {
            let g = p.layout_no_wrap(s.nombre().into(), letra(24.0 * e), if s == self.seccion { FONDO } else { TENUE });
            let b = Rect::from_min_size(pos2(x - 22.0 * e, y - 26.0 * e), vec2(g.size().x + 44.0 * e, 52.0 * e));
            if s == self.seccion {
                p.rect_filled(b, 26.0 * e, CLARO);
            }
            p.galley(pos2(x, y - g.size().y / 2.0), g.clone(), TENUE);
            if ui.interact(b, ui.scope_id().with(s.nombre()), Sense::click()).clicked() && self.cuadro.is_none() {
                self.ir(s);
            }
            x += g.size().x + 46.0 * e;
        }
        let h = p.text(pos2(r.right() - margen, y), Align2::RIGHT_CENTER, hora(), negrita(27.0 * e), Color32::WHITE);
        if self.bateria.1.elapsed() > Duration::from_secs(30) {
            self.bateria = (bateria(), Instant::now());
        }
        let mut dcha = h.left() - 24.0 * e;
        if let Some(b) = &self.bateria.0 {
            dcha = p.text(pos2(dcha, y), Align2::RIGHT_CENTER, b, letra(20.0 * e), TENUE).left() - 24.0 * e;
        }
        if !self.busqueda.is_empty() {
            p.text(pos2(dcha, y), Align2::RIGHT_CENTER, format!("Buscar: {}", self.busqueda), letra(22.0 * e), Color32::WHITE);
        }

        if lista.is_empty() {
            let (a, b) = match (self.buscando, self.juegos.is_empty()) {
                (true, _) => ("Buscando juegos…", ""),
                (_, true) => ("No se han encontrado juegos", "Salen los instalados con Steam, Heroic (Epic y GOG), Lutris y los del menú de apps."),
                _ => ("Ningún juego con ese nombre", "Esc borra la búsqueda."),
            };
            p.text(r.center(), Align2::CENTER_BOTTOM, a, negrita(38.0 * e), Color32::WHITE);
            p.text(r.center() + vec2(0.0, 14.0 * e), Align2::CENTER_TOP, b, letra(21.0 * e), TENUE);
        } else if self.seccion == Seccion::Inicio {
            self.inicio(ui, r, e, &lista);
        } else {
            self.rejilla(ui, r, e, &lista);
        }
        self.pie(ui, r, e, actual);
        if self.cuadro.is_some() {
            self.pintar_cuadro(ui, r, e);
        }
        if let Some((t, desde)) = &self.aviso {
            if desde.elapsed() < Duration::from_secs(4) {
                let g = p.layout_no_wrap(t.clone(), letra(21.0 * e), Color32::WHITE);
                let b = Rect::from_center_size(pos2(r.center().x, r.top() + 130.0 * e), g.size() + vec2(48.0, 28.0) * e);
                p.rect_filled(b, 16.0 * e, Color32::from_rgb(0x2A, 0x2B, 0x30));
                p.galley(b.center() - g.size() / 2.0, g, Color32::WHITE);
                ctx.request_repaint_after(Duration::from_millis(500));
            } else {
                self.aviso = None;
            }
        }
    }

    fn ficha(&self, j: &Juego) -> String {
        let t = tiempo(self.guardado.tiempo.get(&j.id).copied().unwrap_or(0));
        self.guardado.ultima.get(&j.id).map_or(t.clone(), |u| format!("{t}  ·  {}", hace(*u)))
    }

    fn mover_a(&mut self, ui: &egui::Ui, meta: f32) {
        // Se acerca un poco en cada fotograma, igual de rápido a 60 que a 144 Hz.
        let dt = ui.input(|i| i.stable_dt).min(0.05);
        self.corrido += (meta - self.corrido) * (1.0 - (-dt * 16.0).exp());
        if (meta - self.corrido).abs() > 0.5 {
            ui.ctx().request_repaint();
        } else {
            self.corrido = meta;
        }
    }

    fn inicio(&mut self, ui: &mut egui::Ui, r: Rect, e: f32, lista: &[usize]) {
        let margen = 80.0 * e;
        let j = self.juegos[lista[self.elegido]].clone();
        let p = ui.painter().clone();
        let fila = r.bottom() - 400.0 * e;
        let x = r.left() + margen;
        p.text(pos2(x, fila - 312.0 * e), Align2::LEFT_CENTER, j.origen.nombre(), letra(19.0 * e), TENUE);
        let mut tam = 68.0 * e;
        while tam > 30.0 * e && p.layout_no_wrap(j.nombre.clone(), negrita(tam), CLARO).size().x > r.width() - margen * 2.0 {
            tam *= 0.9;
        }
        p.text(pos2(x, fila - 242.0 * e), Align2::LEFT_CENTER, &j.nombre, negrita(tam), Color32::WHITE);
        p.text(pos2(x, fila - 172.0 * e), Align2::LEFT_CENTER, self.ficha(&j), letra(23.0 * e), CLARO);
        let b = Rect::from_min_size(pos2(x, fila - 130.0 * e), vec2(220.0, 68.0) * e);
        p.rect_filled(b, 34.0 * e, CLARO);
        p.text(b.center(), Align2::CENTER_CENTER, "Jugar", negrita(26.0 * e), FONDO);
        let f = Rect::from_min_size(pos2(b.right() + 18.0 * e, b.top()), Vec2::splat(68.0 * e));
        p.rect_filled(f, 34.0 * e, Color32::from_white_alpha(38));
        estrella(&p, f.center(), 14.0 * e, if self.guardado.favoritos.contains(&j.id) { Color32::from_rgb(0xFF, 0xCC, 0x00) } else { Color32::WHITE });
        let o = f.translate(vec2(86.0 * e, 0.0));
        p.rect_filled(o, 34.0 * e, Color32::from_white_alpha(38));
        for k in -1..=1 {
            p.circle_filled(o.center() + vec2(k as f32 * 9.0 * e, 0.0), 2.6 * e, Color32::WHITE);
        }
        for (z, que) in [(b, Orden::Aceptar), (f, Orden::Favorito), (o, Orden::Opciones)] {
            if ui.interact(z, ui.scope_id().with(("boton", que as u8)), Sense::click()).clicked() && self.cuadro.is_none() {
                self.ordenar(que, &ui.ctx().clone());
                return;
            }
        }

        let (w, h, paso) = (194.0 * e, 291.0 * e, 223.0 * e);
        // La fila se mueve cuando el elegido se acerca al borde.
        let caben = ((r.width() - margen * 2.0) / paso).floor().max(1.0);
        self.mover_a(ui, (self.elegido as f32 - (caben - 2.0).max(0.0)).max(0.0) * paso);
        for (n, &i) in lista.iter().enumerate() {
            let x = r.left() + margen + n as f32 * paso - self.corrido;
            if x + w < r.left() || x > r.right() {
                continue;
            }
            let z = Rect::from_min_size(pos2(x, fila), vec2(w, h));
            let marcada = n == self.elegido;
            self.portada(ui, i, if marcada { z.expand2(vec2(8.0, 12.0) * e) } else { z }, marcada, e);
            self.raton(ui, n, z);
        }
    }

    fn rejilla(&mut self, ui: &mut egui::Ui, r: Rect, e: f32, lista: &[usize]) {
        let margen = 80.0 * e;
        let hueco = 28.0 * e;
        let ancho = r.width() - margen * 2.0;
        self.columnas = ((ancho + hueco) / (194.0 * e + hueco)).floor().max(1.0) as usize;
        let w = (ancho - hueco * (self.columnas - 1) as f32) / self.columnas as f32;
        let (h, paso) = (w * 1.5, w * 1.5 + hueco + 8.0 * e);
        let zona = Rect::from_min_max(pos2(r.left(), r.top() + 112.0 * e), pos2(r.right(), r.bottom() - 84.0 * e));
        let filas = lista.len().div_ceil(self.columnas);
        let max = (filas as f32 * paso + 40.0 * e - zona.height()).max(0.0);
        // La fila elegida, centrada.
        let fila = (self.elegido / self.columnas) as f32;
        self.mover_a(ui, (fila * paso + 20.0 * e + h / 2.0 - zona.height() / 2.0).clamp(0.0, max));
        let mut dentro = ui.new_child(egui::UiBuilder::new().max_rect(zona));
        dentro.set_clip_rect(zona);
        for (n, &i) in lista.iter().enumerate() {
            let (c, f) = (n % self.columnas, n / self.columnas);
            let y = zona.top() + 20.0 * e + f as f32 * paso - self.corrido;
            if y + h < zona.top() - 20.0 || y > zona.bottom() + 20.0 {
                continue;
            }
            let z = Rect::from_min_size(pos2(r.left() + margen + c as f32 * (w + hueco), y), vec2(w, h));
            self.portada(&dentro, i, z, n == self.elegido, e);
            self.raton(&dentro, n, z);
        }
    }

    /// Un clic elige; en el elegido, o con doble clic, juega. El derecho abre las opciones.
    fn raton(&mut self, ui: &egui::Ui, n: usize, z: Rect) {
        let s = ui.interact(z, ui.scope_id().with(("juego", n)), Sense::click());
        if self.cuadro.is_some() {
            return;
        }
        if s.double_clicked() || (s.clicked() && n == self.elegido) {
            self.elegido = n;
            self.ordenar(Orden::Aceptar, &ui.ctx().clone());
        } else if s.clicked() {
            self.elegido = n;
        } else if s.secondary_clicked() {
            self.elegido = n;
            self.ordenar(Orden::Opciones, &ui.ctx().clone());
        }
    }

    fn pie(&mut self, ui: &egui::Ui, r: Rect, e: f32, actual: Option<usize>) {
        let p = ui.painter();
        let y = r.bottom() - 42.0 * e;
        let botones: &[(&str, &str)] = match (self.control, self.cuadro.is_some()) {
            (Control::Teclado, true) => &[("Intro", "Elegir"), ("Esc", "Volver")],
            (Control::Xbox, true) => &[("A", "Elegir"), ("B", "Volver")],
            (Control::PlayStation, true) => &[("X", "Elegir"), ("O", "Volver")],
            (Control::Teclado, _) => &[("Intro", "Jugar"), ("Tab", "Sección"), ("F4", "Favorito"), ("F2", "Opciones"), ("F1", "Menú")],
            (Control::Xbox, _) => &[("A", "Jugar"), ("LB RB", "Sección"), ("Y", "Favorito"), ("Menú", "Opciones"), ("Vista", "Menú")],
            (Control::PlayStation, _) => &[("X", "Jugar"), ("L1 R1", "Sección"), ("Triángulo", "Favorito"), ("Options", "Opciones"), ("Share", "Menú")],
        };
        let mut x = r.right() - 80.0 * e;
        for (b, t) in botones {
            x = p.text(pos2(x, y), Align2::RIGHT_CENTER, t, letra(20.0 * e), CLARO).left() - 10.0 * e;
            let g = p.layout_no_wrap((*b).into(), negrita(16.0 * e), Color32::WHITE);
            let w = (g.size().x + 24.0 * e).max(38.0 * e);
            let c = Rect::from_min_max(pos2(x - w, y - 19.0 * e), pos2(x, y + 19.0 * e));
            p.rect(c, 19.0 * e, Color32::from_rgb(0x2A, 0x2A, 0x2E), Stroke::new(1.0, Color32::from_white_alpha(60)), StrokeKind::Inside);
            p.galley(c.center() - g.size() / 2.0, g, Color32::WHITE);
            x -= w + 28.0 * e;
        }
        // En la rejilla el nombre no se ve en la portada: va aquí.
        if let Some(i) = actual.filter(|_| self.seccion != Seccion::Inicio) {
            let j = &self.juegos[i];
            let hasta = x - (r.left() + 80.0 * e);
            let mut n = j.nombre.clone();
            while n.chars().count() > 4 && p.layout_no_wrap(n.clone(), negrita(23.0 * e), CLARO).size().x > hasta * 0.55 {
                n = n.trim_end_matches('…').chars().take(n.chars().count().saturating_sub(3)).collect::<String>() + "…";
            }
            let t = p.text(pos2(r.left() + 80.0 * e, y), Align2::LEFT_CENTER, n, negrita(23.0 * e), Color32::WHITE);
            let g = p.layout_no_wrap(self.ficha(j), letra(18.0 * e), TENUE);
            if t.right() + 20.0 * e + g.size().x < x {
                p.galley(pos2(t.right() + 20.0 * e, y - g.size().y / 2.0), g, TENUE);
            }
        }
    }

    fn pintar_cuadro(&mut self, ui: &egui::Ui, r: Rect, e: f32) {
        let p = ui.painter();
        p.rect_filled(r, 0.0, Color32::from_black_alpha(150));
        let c = self.cuadro.as_mut().unwrap();
        let alto = 62.0 * e;
        let b = Rect::from_center_size(r.center(), vec2(620.0 * e, 118.0 * e + c.lineas.len() as f32 * alto));
        p.rect(b, 28.0 * e, Color32::from_rgb(0x1E, 0x1F, 0x23), Stroke::new(1.0, Color32::from_white_alpha(40)), StrokeKind::Inside);
        let g = p.layout(c.titulo.clone(), negrita(28.0 * e), Color32::WHITE, b.width() - 72.0 * e);
        p.with_clip_rect(Rect::from_min_size(b.min, vec2(b.width(), 90.0 * e))).galley(b.min + vec2(36.0, 32.0) * e, g, Color32::WHITE);
        let mut hacer = None;
        for (n, (t, a)) in c.lineas.iter().enumerate() {
            let z = Rect::from_min_size(b.min + vec2(18.0 * e, 94.0 * e + n as f32 * alto), vec2(b.width() - 36.0 * e, alto - 6.0 * e));
            let s = ui.interact(z, ui.scope_id().with(("linea", n)), Sense::click());
            if s.hovered() && ui.input(|i| i.pointer.is_moving()) {
                c.elegida = n;
            }
            let marcada = n == c.elegida;
            if marcada {
                p.rect_filled(z, 16.0 * e, CLARO);
            }
            p.text(pos2(z.left() + 20.0 * e, z.center().y), Align2::LEFT_CENTER, t, letra(22.0 * e), if marcada { FONDO } else { CLARO });
            if s.clicked() {
                hacer = Some(a.clone());
            }
        }
        if let Some(a) = hacer {
            self.hacer(a, &ui.ctx().clone());
        } else if ui.input(|i| i.pointer.primary_clicked() && i.pointer.interact_pos().is_some_and(|q| !b.contains(q))) {
            self.cuadro = None;
        }
    }
}

fn degradado(p: &egui::Painter, r: Rect, a: Color32, b: Color32) {
    let mut m = Mesh::default();
    for (q, c) in [(r.left_top(), a), (r.right_top(), a), (r.right_bottom(), b), (r.left_bottom(), b)] {
        m.colored_vertex(q, c);
    }
    m.add_triangle(0, 1, 2);
    m.add_triangle(0, 2, 3);
    p.add(m);
}

fn estrella(p: &egui::Painter, c: Pos2, radio: f32, color: Color32) {
    let punto = |i: usize| {
        let a = std::f32::consts::PI * (i as f32 / 5.0 - 0.5);
        c + vec2(a.cos(), a.sin()) * if i.is_multiple_of(2) { radio } else { radio * 0.42 }
    };
    let mut m = Mesh::default();
    m.colored_vertex(c, color);
    (0..10).for_each(|i| m.colored_vertex(punto(i), color));
    (0..10).for_each(|i| m.add_triangle(0, i + 1, (i + 1) % 10 + 1));
    p.add(m);
}

impl eframe::App for Consola {
    fn ui(&mut self, ui: &mut egui::Ui, _: &mut eframe::Frame) {
        let ctx = ui.ctx().clone();
        if !std::mem::replace(&mut self.empezado, true) && !self.guardado.en_ventana {
            ctx.send_viewport_cmd(ViewportCommand::Fullscreen(true));
        }
        if let Ok(j) = self.llegan.try_recv() {
            if let Ok(mut l) = self.lanzados.lock() {
                l.0 = j.clone();
            }
            (self.juegos, self.buscando) = (j, false);
        }
        self.portadas.recoger(&ctx);
        self.contar();
        self.entradas(&ctx);
        self.pintar(ui);
        if actualizar::lista() && !std::mem::replace(&mut self.avisado, true) {
            self.avisar("Hay una versión nueva: se usará la próxima vez que abras Juegos.");
        }
        // Para el reloj de arriba.
        ctx.request_repaint_after(Duration::from_secs(5));
    }

    fn on_exit(&mut self, _: Option<&eframe::glow::Context>) {
        self.guardado.guardar();
    }
}

#[cfg(test)]
mod pruebas {
    use super::*;

    #[test]
    fn textos() {
        assert_eq!((tiempo(30), tiempo(600), tiempo(7300)), ("Sin jugar".into(), "10 min jugados".into(), "2 h jugadas".into()));
        assert_eq!(hace(ahora()), "Última vez hoy");
        assert_eq!(simple("Última Órbita"), "ultima orbita");
    }
}
