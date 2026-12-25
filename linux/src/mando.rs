//! El mando, traducido a las mismas órdenes que el teclado.

use eframe::egui;
use gilrs::{Axis, Button, EventType, Gilrs};
use std::sync::mpsc::{Receiver, channel};
use std::time::{Duration, Instant};

#[derive(Clone, Copy, PartialEq, Debug)]
pub enum Orden {
    Izquierda,
    Derecha,
    Arriba,
    Abajo,
    Aceptar,
    Volver,
    Favorito,
    Opciones,
    Menu,
    Antes,
    Despues,
}

/// Con qué se está jugando: cambia los botones que se enseñan abajo.
#[derive(Clone, Copy, PartialEq, Debug)]
pub enum Control {
    Teclado,
    Xbox,
    PlayStation,
}

fn de_boton(b: Button) -> Option<Orden> {
    Some(match b {
        Button::South => Orden::Aceptar,
        Button::East => Orden::Volver,
        Button::North => Orden::Favorito,
        Button::Start => Orden::Opciones,
        Button::Select => Orden::Menu,
        Button::LeftTrigger => Orden::Antes,
        Button::RightTrigger => Orden::Despues,
        Button::DPadLeft => Orden::Izquierda,
        Button::DPadRight => Orden::Derecha,
        Button::DPadUp => Orden::Arriba,
        Button::DPadDown => Orden::Abajo,
        _ => return None,
    })
}

/// El stick, como una cruceta. Para soltar hace falta volver más al centro que para pulsar.
fn de_stick(x: f32, y: f32, antes: Option<Orden>) -> Option<Orden> {
    let limite = if antes.is_some() { 0.35 } else { 0.6 };
    if x.abs().max(y.abs()) < limite {
        None
    } else if x.abs() > y.abs() {
        Some(if x > 0.0 { Orden::Derecha } else { Orden::Izquierda })
    } else {
        Some(if y > 0.0 { Orden::Arriba } else { Orden::Abajo })
    }
}

/// Espera en su propio hilo, así la ventana no tiene que redibujarse para mirar el mando.
pub fn escuchar(ctx: egui::Context) -> Receiver<(Orden, Control)> {
    let (tx, rx) = channel();
    std::thread::spawn(move || {
        let Ok(mut g) = Gilrs::new() else { return };
        let (mut x, mut y) = (0.0, 0.0);
        // La dirección mantenida y cuándo se repite.
        let mut pulsada: Option<(Orden, Instant)> = None;
        let mut del_stick = None;
        let mut control = Control::Xbox;
        loop {
            let espera = pulsada.map(|(_, t)| t.saturating_duration_since(Instant::now()).max(Duration::from_millis(1)));
            let mut nueva = None;
            if let Some(e) = g.next_event_blocking(espera) {
                // 0x054C es Sony.
                control = if g.gamepad(e.id).vendor_id() == Some(0x054C) { Control::PlayStation } else { Control::Xbox };
                match e.event {
                    EventType::ButtonPressed(b, _) => nueva = de_boton(b),
                    EventType::ButtonReleased(b, _) if de_boton(b) == pulsada.map(|p| p.0) => pulsada = None,
                    EventType::AxisChanged(a @ (Axis::LeftStickX | Axis::LeftStickY), v, _) => {
                        *if a == Axis::LeftStickX { &mut x } else { &mut y } = v;
                        let d = de_stick(x, y, del_stick);
                        if d != del_stick {
                            del_stick = d;
                            nueva = d;
                            pulsada = None;
                        }
                    }
                    EventType::Disconnected => (x, y, pulsada, del_stick) = (0.0, 0.0, None, None),
                    _ => {}
                }
                if let Some(o) = nueva.filter(|o| matches!(o, Orden::Izquierda | Orden::Derecha | Orden::Arriba | Orden::Abajo)) {
                    pulsada = Some((o, Instant::now() + Duration::from_millis(380)));
                }
            }
            if let Some((o, t)) = pulsada
                && Instant::now() >= t
            {
                nueva = Some(o);
                pulsada = Some((o, Instant::now() + Duration::from_millis(110)));
            }
            if let Some(o) = nueva {
                if tx.send((o, control)).is_err() {
                    return;
                }
                ctx.request_repaint();
            }
        }
    });
    rx
}

#[cfg(test)]
mod pruebas {
    use super::*;

    #[test]
    fn el_stick_no_tiembla_en_el_limite() {
        assert_eq!(de_stick(0.5, 0.0, None), None);
        assert_eq!(de_stick(0.7, 0.2, None), Some(Orden::Derecha));
        assert_eq!(de_stick(0.5, 0.0, Some(Orden::Derecha)), Some(Orden::Derecha));
        assert_eq!(de_stick(0.1, -0.9, None), Some(Orden::Abajo));
        assert_eq!(de_stick(0.2, 0.1, Some(Orden::Abajo)), None);
    }
}
