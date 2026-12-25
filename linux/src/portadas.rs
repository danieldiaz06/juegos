//! Las portadas se abren (y se bajan, si hace falta) en segundo plano.

use crate::biblioteca::{Juego, casa};
use eframe::egui::{self, ColorImage, TextureHandle, TextureOptions};
use std::collections::HashMap;
use std::path::{Path, PathBuf};
use std::process::Command;
use std::sync::mpsc::{Receiver, Sender, channel};

pub struct Portadas {
    hechas: HashMap<String, Option<TextureHandle>>,
    pedir: Sender<(String, Option<PathBuf>, Option<String>)>,
    llegan: Receiver<(String, Option<ColorImage>)>,
}

fn abrir(p: &Path) -> Option<ColorImage> {
    let i = image::ImageReader::open(p).ok()?.with_guessed_format().ok()?.decode().ok()?;
    // Llena 2:3 recortando lo que sobre.
    let i = i.resize_to_fill(400, 600, image::imageops::FilterType::Triangle).into_rgba8();
    Some(ColorImage::from_rgba_unmultiplied([400, 600], i.as_raw()))
}

fn bajar(url: &str, id: &str) -> Option<PathBuf> {
    let dir = casa(".cache/juegos/portadas");
    let nombre: String = id.chars().map(|c| if c.is_ascii_alphanumeric() || c == '-' { c } else { '_' }).collect();
    let destino = dir.join(nombre);
    if destino.is_file() {
        return Some(destino);
    }
    std::fs::create_dir_all(&dir).ok()?;
    let nuevo = destino.with_extension("nuevo");
    let r = Command::new("curl").args(["-fsSL", "--proto", "=https", "--max-time", "30", "--max-filesize", "20000000", "-o"]).arg(&nuevo).arg(url).status().ok()?;
    (r.success() && std::fs::rename(&nuevo, &destino).is_ok()).then_some(destino)
}

impl Portadas {
    pub fn nuevas(ctx: egui::Context) -> Self {
        let (pedir, pedidos) = channel::<(String, Option<PathBuf>, Option<String>)>();
        let (enviar, llegan) = channel();
        std::thread::spawn(move || {
            for (id, archivo, url) in pedidos {
                let i = archivo.as_deref().and_then(abrir).or_else(|| abrir(&bajar(&url?, &id)?));
                if enviar.send((id, i)).is_err() {
                    return;
                }
                ctx.request_repaint();
            }
        });
        Self { hechas: HashMap::new(), pedir, llegan }
    }

    pub fn recoger(&mut self, ctx: &egui::Context) {
        while let Ok((id, i)) = self.llegan.try_recv() {
            let t = i.map(|i| ctx.load_texture(&id, i, TextureOptions::LINEAR));
            self.hechas.insert(id, t);
        }
    }

    pub fn de(&mut self, j: &Juego, internet: bool) -> Option<&TextureHandle> {
        if !self.hechas.contains_key(&j.id) {
            self.hechas.insert(j.id.clone(), None);
            let _ = self.pedir.send((j.id.clone(), j.portada.clone(), j.url.clone().filter(|_| internet)));
        }
        self.hechas[&j.id].as_ref()
    }
}
