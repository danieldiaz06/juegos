package com.misapps.juegos

import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.ApplicationInfo
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.drawable.Drawable

class Juego(val paquete: String, val sitio: ComponentName, val nombre: String, val icono: Drawable, val color: Int)

/** Los juegos instalados: los que se declaran como juego, más las apps que se añaden a mano. */
class Biblioteca(private val c: Context) {
    private val p = c.getSharedPreferences("juegos", Context.MODE_PRIVATE)
    var todos: List<Juego> = emptyList()
        private set

    /** Las demás apps, para añadirlas. */
    var otras: List<Pair<String, String>> = emptyList()
        private set

    private fun conjunto(clave: String): Set<String> = p.getStringSet(clave, emptySet())!!
    private fun cambiar(clave: String, v: String) =
        p.edit().putStringSet(clave, conjunto(clave).let { if (v in it) it - v else it + v }).apply()

    fun esFavorito(j: Juego) = j.paquete in conjunto("favoritos")
    fun favorito(j: Juego) = cambiar("favoritos", j.paquete)
    fun anadir(paquete: String) {
        if (paquete in conjunto("quitados")) cambiar("quitados", paquete)
        if (paquete !in conjunto("anadidos")) cambiar("anadidos", paquete)
    }

    fun quitar(j: Juego) {
        if (j.paquete in conjunto("anadidos")) cambiar("anadidos", j.paquete)
        if (j.paquete !in conjunto("quitados")) cambiar("quitados", j.paquete)
    }

    fun ultima(j: Juego): Long = p.getLong("ultima:${j.paquete}", 0)
    fun jugado(j: Juego) = p.edit().putLong("ultima:${j.paquete}", System.currentTimeMillis()).apply()

    @Suppress("DEPRECATION")
    fun leer() {
        val pm = c.packageManager
        val anadidos = conjunto("anadidos")
        val quitados = conjunto("quitados")
        val antes = todos.associateBy { it.sitio }
        val (juegos, apps) = pm.queryIntentActivities(Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER), 0)
            .map { it.activityInfo }
            .filter { it.packageName != c.packageName }
            .distinctBy { it.packageName }
            .partition {
                val a = it.applicationInfo
                val juego = a.category == ApplicationInfo.CATEGORY_GAME || a.flags and ApplicationInfo.FLAG_IS_GAME != 0
                it.packageName !in quitados && (juego || it.packageName in anadidos)
            }
        todos = juegos.map { i ->
            val sitio = ComponentName(i.packageName, i.name)
            antes[sitio] ?: i.loadIcon(pm).let { Juego(i.packageName, sitio, i.loadLabel(pm).toString(), it, colorDe(it)) }
        }.sortedWith(compareByDescending<Juego> { ultima(it) }.thenBy { it.nombre.lowercase() })
        otras = apps.map { it.packageName to it.loadLabel(pm).toString() }.sortedBy { it.second.lowercase() }
    }

    /** El color que más se repite en el icono, sin contar grises, a una claridad en la que se lee el blanco. */
    private fun colorDe(d: Drawable): Int {
        val b = Bitmap.createBitmap(24, 24, Bitmap.Config.ARGB_8888)
        d.setBounds(0, 0, 24, 24)
        d.draw(Canvas(b))
        val peso = FloatArray(12)
        val hsv = FloatArray(3)
        for (x in 0 until 24) for (y in 0 until 24) {
            val c = b.getPixel(x, y)
            Color.colorToHSV(c, hsv)
            if (Color.alpha(c) > 128) peso[(hsv[0] / 30).toInt() % 12] += hsv[1] * hsv[2]
        }
        val mejor = peso.indices.maxBy { peso[it] }
        return if (peso[mejor] < 8f) Color.rgb(0x55, 0x58, 0x64) else Color.HSVToColor(floatArrayOf(mejor * 30f + 15f, 0.68f, 0.62f))
    }
}
