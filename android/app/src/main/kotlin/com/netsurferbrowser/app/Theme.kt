package com.netsurferbrowser.app

import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.roundToInt

/** Colours as 0xRRGGBB, with the arithmetic of Theme.cs. */
object Rgb {
    fun mix(a: Int, b: Int, t: Double): Int {
        fun m(s: Int) = ((a shr s and 255) + ((b shr s and 255) - (a shr s and 255)) * t).roundToInt() shl s
        return m(16) or m(8) or m(0)
    }
    fun luminance(c: Int): Double {
        fun l(s: Int): Double { val x = (c shr s and 255) / 255.0; return if (x <= 0.04045) x / 12.92 else ((x + 0.055) / 1.055).pow(2.4) }
        return 0.2126 * l(16) + 0.7152 * l(8) + 0.0722 * l(0)
    }
    fun contrast(a: Int, b: Int): Double { val x = luminance(a); val y = luminance(b); return (max(x, y) + 0.05) / (min(x, y) + 0.05) }
    fun readable(c: Int, back: Int, ratio: Double = 4.5): Int {
        val to = if (contrast(0xFFFFFF, back) > contrast(0, back)) 0xFFFFFF else 0
        for (i in 0..9) mix(c, to, i / 10.0).let { if (contrast(it, back) >= ratio) return it }
        return to
    }
    fun css(c: Int) = "#%06x".format(c and 0xFFFFFF)
}

/** The themes of the Windows version. [marble] is how much of the original marble is tinted, null for none. */
class Theme(
    val name: String, val back: Int, val surface: Int, val text: Int, val accent: Int, val radius: Int = 9,
    val retro: Boolean = false, val tint: Int? = null, val tintAmount: Float = 0f, val marble: Boolean = false,
) {
    val isDark get() = Rgb.luminance(surface) < 0.2
    val barText get() = Rgb.readable(text, back)
    val surfaceText get() = Rgb.readable(text, surface)
    val dim get() = Rgb.readable(Rgb.mix(surfaceText, surface, 0.3), surface)
    val accentOnSurface get() = Rgb.readable(accent, surface, 3.0)
    val accentText get() = Rgb.readable(0xFFFFFF, accent)
    val line get() = Rgb.mix(surface, surfaceText, 0.18)
    val field get() = if (retro) 0xFFFFFF else if (isDark) Rgb.mix(surface, 0, 0.28) else Rgb.mix(surface, surfaceText, 0.06)
    val page get() = if (isDark) back else surface

    companion object {
        const val AUTOMATIC = "Automatic"
        val all = listOf(
            Theme("NetSurfer Light", 0xdfe6f2, 0xffffff, 0x16213a, 0x1a3fae),
            Theme("NetSurfer Dark", 0x10151f, 0x1c2433, 0xe6ebf5, 0x6ea0ff),
            Theme("Deep Blue", 0x00004f, 0x0b1a7a, 0xeef2ff, 0xf0a83a),
            Theme("Aegean", 0x0d5c8c, 0xf4fafd, 0x10303f, 0x0b6ea8),
            Theme("Olive", 0xd9dec5, 0xfafaf2, 0x2b3014, 0x5d6b1f),
            Theme("Sunset", 0x3a1c2c, 0x4c2638, 0xffeee4, 0xff9b5e),
            Theme("Graphite", 0x202020, 0x2d2d2d, 0xf0f0f0, 0xffb84d, 4),
            Theme("Rose", 0xf3d9e0, 0xfffafb, 0x3f1a26, 0xb3305a, 14),
            Theme("Grey NS marble", 0xbcbcbc, 0xffffff, 0x000000, 0x1a3fae, 0, retro = true, marble = true),
            Theme("Blue-sea NS marble", 0xa6cbe6, 0xffffff, 0x000000, 0x1a3fae, 0, retro = true, marble = true, tint = 0x8cc4ec, tintAmount = 0.62f),
            Theme("Classic without marble", 0xd4d0c8, 0xffffff, 0x000000, 0x1a3fae, 0, retro = true),
        )
        /** Private tabs always have this look, so that they can't be mistaken for others. */
        val private = Theme("Private", 0x1b1030, 0x2a1b45, 0xf1eaff, 0xb794ff)
        fun find(name: String?, dark: Boolean) = all.firstOrNull { it.name == name } ?: all[if (dark) 1 else 0]
    }
}
