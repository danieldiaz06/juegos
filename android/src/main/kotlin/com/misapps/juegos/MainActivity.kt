package com.misapps.juegos

import android.animation.ArgbEvaluator
import android.animation.ValueAnimator
import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.net.Uri
import android.os.Bundle
import android.provider.Settings
import android.text.TextUtils
import android.util.TypedValue
import android.view.Gravity
import android.view.KeyEvent
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import android.widget.Toast

/** La biblioteca, como la consola de Windows: con el dedo o con un mando. */
class MainActivity : Activity() {
    private lateinit var bib: Biblioteca
    private lateinit var raiz: LinearLayout
    private lateinit var pestanas: LinearLayout
    private lateinit var titulo: TextView
    private lateinit var detalle: TextView
    private lateinit var rejilla: LinearLayout
    private var favoritos = false
    private var elegido: Juego? = null
    private var color = GRIS

    private fun dp(n: Int) = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, n.toFloat(), resources.displayMetrics).toInt()

    private fun texto(t: String, tam: Float, fuerte: Boolean = false, tono: Int = Color.WHITE) = TextView(this).apply {
        text = t
        textSize = tam
        setTextColor(tono)
        if (fuerte) typeface = Typeface.create("sans-serif-medium", Typeface.BOLD)
    }

    override fun onCreate(estado: Bundle?) {
        super.onCreate(estado)
        bib = Biblioteca(this)
        pestanas = LinearLayout(this).apply { gravity = Gravity.CENTER_VERTICAL }
        titulo = texto("", 30f, true).apply { maxLines = 1; ellipsize = TextUtils.TruncateAt.END }
        detalle = texto("", 15f, tono = TENUE)
        rejilla = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            clipChildren = false
            clipToPadding = false
            setPadding(dp(18), dp(12), dp(18), dp(24))
        }
        raiz = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            fitsSystemWindows = true
            addView(pestanas, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { setMargins(dp(16), dp(12), dp(16), 0) })
            addView(titulo, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { setMargins(dp(24), dp(18), dp(24), 0) })
            addView(detalle, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { setMargins(dp(24), dp(2), dp(24), dp(6)) })
            addView(ScrollView(context).apply {
                clipToPadding = false
                isFocusable = false
                isVerticalScrollBarEnabled = false
                addView(rejilla)
            }, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
            // Con otra anchura cambian las columnas.
            addOnLayoutChangeListener { _, a, _, c, _, a2, _, c2, _ -> if (c - a != c2 - a2) post { componer() } }
        }
        setContentView(raiz)
        pintarFondo(color)
    }

    private fun pintarFondo(c: Int) {
        val oscuro = ArgbEvaluator().evaluate(0.62f, c, FONDO) as Int
        raiz.background = GradientDrawable(GradientDrawable.Orientation.TOP_BOTTOM, intArrayOf(oscuro, ArgbEvaluator().evaluate(0.85f, c, FONDO) as Int, FONDO))
    }

    private fun elegir(j: Juego?) {
        elegido = j
        titulo.text = j?.nombre ?: if (favoritos) "Sin favoritos" else "No hay juegos"
        detalle.text = when {
            j != null -> cuando(bib.ultima(j))
            favoritos -> "Mantén pulsado un juego para añadirlo."
            else -> "Salen los que se instalan como juego. Con + añades los demás."
        }
        val desde = color
        color = j?.color ?: GRIS
        if (desde != color) ValueAnimator.ofArgb(desde, color).setDuration(300).apply { addUpdateListener { pintarFondo(it.animatedValue as Int) } }.start()
    }

    private fun cuando(t: Long): String {
        if (t == 0L) return "Sin jugar desde aquí"
        return when (val d = (System.currentTimeMillis() - t) / 86_400_000) {
            0L -> "Última vez hoy"
            1L -> "Última vez ayer"
            else -> "Última vez hace $d días"
        }
    }

    private fun pestana(nombre: String, marcada: Boolean, alPulsar: () -> Unit) = texto(nombre, 16f, marcada, if (marcada) FONDO else TENUE).apply {
        gravity = Gravity.CENTER
        minHeight = dp(48)
        minWidth = dp(48)
        setPadding(dp(18), 0, dp(18), 0)
        val fondo = GradientDrawable().apply { cornerRadius = dp(24).toFloat(); setColor(if (marcada) CLARO else Color.TRANSPARENT) }
        background = fondo
        isFocusable = true
        setOnFocusChangeListener { _, foco -> fondo.setStroke(if (foco) dp(2) else 0, Color.WHITE) }
        setOnClickListener { alPulsar() }
    }

    private fun seccion(fav: Boolean) {
        favoritos = fav
        componer()
    }

    private fun componer() {
        if (raiz.width == 0) return
        pestanas.removeAllViews()
        pestanas.addView(pestana("Todos", !favoritos) { seccion(false) })
        pestanas.addView(pestana("Favoritos", favoritos) { seccion(true) })
        pestanas.addView(View(this), LinearLayout.LayoutParams(0, 1, 1f))
        pestanas.addView(pestana("+", false, ::anadir).apply { contentDescription = "Añadir una app"; textSize = 24f })

        val lista = bib.todos.filter { !favoritos || bib.esFavorito(it) }
        val antes = elegido?.paquete
        rejilla.removeAllViews()
        val ancho = raiz.width - raiz.paddingLeft - raiz.paddingRight - dp(36)
        val columnas = maxOf(2, ancho / dp(150))
        val lado = ancho / columnas
        for (fila in lista.chunked(columnas)) {
            rejilla.addView(LinearLayout(this).apply {
                clipChildren = false
                for (j in fila) addView(tarjeta(j), LinearLayout.LayoutParams(lado - dp(12), (lado - dp(12)) * 13 / 10).apply { setMargins(dp(6), dp(6), dp(6), dp(6)) })
            })
        }
        elegir(lista.find { it.paquete == antes } ?: lista.firstOrNull())
        // Con un mando se empieza por él, aunque antes se haya tocado la pantalla.
        elegido?.let { rejilla.findViewWithTag<View>(it.paquete) }?.run {
            isFocusedByDefault = true
            requestFocus()
        }
    }

    private fun tarjeta(j: Juego) = LinearLayout(this).apply {
        tag = j.paquete
        orientation = LinearLayout.VERTICAL
        gravity = Gravity.CENTER
        val fondo = GradientDrawable(GradientDrawable.Orientation.TOP_BOTTOM, intArrayOf(j.color, ArgbEvaluator().evaluate(0.55f, j.color, Color.BLACK) as Int)).apply { cornerRadius = dp(16).toFloat() }
        background = fondo
        setPadding(dp(10), dp(10), dp(10), dp(10))
        addView(ImageView(context).apply { setImageDrawable(j.icono) }, LinearLayout.LayoutParams(dp(72), dp(72)))
        addView(texto(if (bib.esFavorito(j)) "★ ${j.nombre}" else j.nombre, 15f, true).apply {
            gravity = Gravity.CENTER
            maxLines = 2
            ellipsize = TextUtils.TruncateAt.END
            setPadding(0, dp(12), 0, 0)
        })
        contentDescription = j.nombre
        isFocusable = true
        // El borde blanco ya dice cuál es.
        defaultFocusHighlightEnabled = false
        setOnFocusChangeListener { v, foco ->
            fondo.setStroke(if (foco) dp(3) else 0, Color.WHITE)
            v.animate().scaleX(if (foco) 1.05f else 1f).scaleY(if (foco) 1.05f else 1f).setDuration(110)
            if (foco) elegir(j)
        }
        setOnClickListener { jugar(j) }
        setOnLongClickListener { opciones(j); true }
    }

    private fun jugar(j: Juego) = try {
        startActivity(Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER).setComponent(j.sitio).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_RESET_TASK_IF_NEEDED))
        bib.jugado(j)
    } catch (_: Exception) {
        Toast.makeText(this, "No se ha podido abrir ${j.nombre}.", Toast.LENGTH_LONG).show()
    }

    private fun renovar() {
        bib.leer()
        componer()
    }

    private fun opciones(j: Juego) {
        val lineas = listOf<Pair<String, () -> Unit>>(
            "Jugar" to { jugar(j) },
            (if (bib.esFavorito(j)) "Quitar de favoritos" else "Añadir a favoritos") to { bib.favorito(j); renovar() },
            "Quitar de la biblioteca" to { bib.quitar(j); renovar() },
            "Información de la app" to { startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:${j.paquete}"))) },
        )
        AlertDialog.Builder(this).setTitle(j.nombre).setItems(lineas.map { it.first }.toTypedArray()) { _, i -> lineas[i].second() }.show()
    }

    private fun anadir() {
        AlertDialog.Builder(this).setTitle("Añadir a la biblioteca")
            .setItems(bib.otras.map { it.second }.toTypedArray()) { _, i -> bib.anadir(bib.otras[i].first); renovar() }
            .show()
    }

    /** Lo que no hace ya Android con un mando (A es pulsar, B volver y la cruceta mueve el foco). */
    override fun onKeyDown(tecla: Int, e: KeyEvent): Boolean {
        when (tecla) {
            KeyEvent.KEYCODE_BUTTON_L1, KeyEvent.KEYCODE_BUTTON_R1 -> seccion(!favoritos)
            KeyEvent.KEYCODE_BUTTON_Y -> elegido?.let { bib.favorito(it); renovar() }
            KeyEvent.KEYCODE_BUTTON_START, KeyEvent.KEYCODE_MENU -> elegido?.let(::opciones)
            KeyEvent.KEYCODE_BUTTON_SELECT -> anadir()
            else -> return super.onKeyDown(tecla, e)
        }
        return true
    }

    override fun onResume() {
        super.onResume()
        renovar()
        Actualizador.alAbrir(this, "danieldiaz06/juegos", "juegos-android")
    }

    override fun onStop() {
        super.onStop()
        Actualizador.alSalir(this)
    }

    private companion object {
        val FONDO = Color.rgb(0x0E, 0x0E, 0x10)
        val CLARO = Color.rgb(0xEC, 0xEC, 0xEE)
        val TENUE = Color.rgb(0xC2, 0xC4, 0xCA)
        val GRIS = Color.rgb(0x40, 0x42, 0x4C)
    }
}
