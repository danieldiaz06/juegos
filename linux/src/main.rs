//! Todos los juegos del equipo en una biblioteca, para usarla con mando, teclado o ratón.

#[path = "../../Shared/linux/actualizar.rs"]
mod actualizar;
mod biblioteca;
mod consola;
mod mando;
mod portadas;

use biblioteca::casa;
use std::process::ExitCode;

const AYUDA: &str = "\
juegos               abre la biblioteca
juegos lista         escribe los juegos encontrados
juegos instalar      la copia en ~/.local/bin y la añade al menú de apps
juegos desinstalar";

const ICONO: &[u8] = include_bytes!("../../assets/icono.png");
const SITIOS: [&str; 3] = [".local/bin/juegos", ".local/share/applications/juegos-misapps.desktop", ".local/share/icons/hicolor/256x256/apps/juegos-misapps.png"];

fn instalar() -> std::io::Result<()> {
    let [exe, acceso, icono] = SITIOS.map(casa);
    for p in [&exe, &acceso, &icono] {
        std::fs::create_dir_all(p.parent().unwrap())?;
    }
    let yo = std::env::current_exe()?;
    if yo != exe {
        let nuevo = exe.with_extension("nuevo");
        std::fs::copy(&yo, &nuevo)?;
        std::fs::rename(&nuevo, &exe)?;
    }
    std::fs::write(&icono, ICONO)?;
    std::fs::write(
        &acceso,
        format!(
            "[Desktop Entry]\nType=Application\nName=Juegos\nComment=Todos los juegos del equipo en una biblioteca\nExec=\"{}\"\nIcon=juegos-misapps\nCategories=Game;\nTerminal=false\nStartupWMClass=juegos-misapps\n",
            exe.display()
        ),
    )?;
    println!("Instalado: ya sale en el menú de apps.");
    Ok(())
}

fn abrir() -> eframe::Result {
    actualizar::iniciar("danieldiaz06/juegos", "juegos-linux");
    let mut vista = eframe::egui::ViewportBuilder::default().with_app_id("juegos-misapps").with_inner_size([1280.0, 720.0]).with_min_inner_size([720.0, 440.0]);
    if let Ok(i) = image::load_from_memory(ICONO) {
        let i = i.into_rgba8();
        vista = vista.with_icon(eframe::egui::IconData { width: i.width(), height: i.height(), rgba: i.into_raw() });
    }
    let opciones = eframe::NativeOptions { viewport: vista, ..Default::default() };
    eframe::run_native("Juegos", opciones, Box::new(|cc| Ok(Box::new(consola::Consola::nueva(cc)))))
}

fn main() -> ExitCode {
    let r = match std::env::args().nth(1).as_deref() {
        None => abrir().map_err(|e| e.to_string()),
        Some("lista") => {
            for j in biblioteca::todos() {
                println!("{}\t{}\t{}", j.origen.nombre(), j.nombre, j.orden.join(" "));
            }
            Ok(())
        }
        Some("instalar") => instalar().map_err(|e| e.to_string()),
        Some("desinstalar") => {
            SITIOS.map(casa).iter().for_each(|p| drop(std::fs::remove_file(p)));
            println!("Juegos desinstalado. Tus favoritos y tiempos siguen en {}", casa(".config/juegos").display());
            Ok(())
        }
        _ => {
            println!("{AYUDA}");
            Ok(())
        }
    };
    r.map_or_else(
        |e| {
            eprintln!("{e}");
            ExitCode::FAILURE
        },
        |_| ExitCode::SUCCESS,
    )
}
