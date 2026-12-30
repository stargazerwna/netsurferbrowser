package com.netsurferbrowser.app

import android.app.Activity
import android.app.DownloadManager
import android.content.ActivityNotFoundException
import android.content.ContentValues
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import android.text.format.Formatter
import android.util.Base64
import android.webkit.CookieManager
import android.webkit.URLUtil
import android.webkit.ValueCallback
import android.webkit.WebChromeClient
import java.io.File

/** Downloads, uploads, and the bookmark files. */
class Files(private val a: MainActivity) {
    private var chooser: ValueCallback<Array<Uri>>? = null

    fun askDownload(tab: Tab, url: String, ua: String?, disposition: String?, mime: String?, size: Long) {
        // A tab that was opened only for the download would stay empty.
        if (tab.opener != null && tab.url == "about:blank") a.close(tab)
        val data = url.startsWith("data:", true)
        if (!data && !Address.isWeb(url)) return a.toast(R.string.download_unsupported)
        val name = if (data) URLUtil.guessFileName("https://x/netsurfer", null, url.drop(5).substringBefore(',').substringBefore(';')) else URLUtil.guessFileName(url, disposition, mime)
        val about = listOfNotNull(name, Formatter.formatFileSize(a, size).takeIf { size > 0 }, Address.host(url).ifEmpty { null }).joinToString("\n")
        a.ask(a.getString(R.string.download_ask) + "\n\n" + about, R.string.download, R.string.cancel) { yes ->
            if (!yes) return@ask
            val needed = if (Build.VERSION.SDK_INT < 29) listOf(android.Manifest.permission.WRITE_EXTERNAL_STORAGE) else emptyList()
            a.permission(needed) { ok -> if (ok) { if (data) saveData(url, name) else download(tab, url, ua, mime, name) } }
        }
    }

    private fun download(tab: Tab, url: String, ua: String?, mime: String?, name: String) = try {
        val cookies = ((if (tab.private) a.web.privateCookies() else null) ?: CookieManager.getInstance()).getCookie(url)
        val request = DownloadManager.Request(Uri.parse(url)).setTitle(name).setMimeType(mime)
            .setNotificationVisibility(DownloadManager.Request.VISIBILITY_VISIBLE_NOTIFY_COMPLETED)
            .setDestinationInExternalPublicDir(Environment.DIRECTORY_DOWNLOADS, name)
        if (cookies != null) request.addRequestHeader("Cookie", cookies)
        if (ua != null) request.addRequestHeader("User-Agent", ua)
        a.getSystemService(DownloadManager::class.java).enqueue(request)
        a.toast(R.string.download_started)
    } catch (_: Exception) { a.toast(R.string.file_failed) }

    private fun saveData(url: String, name: String) = try {
        val head = url.drop(5).substringBefore(',')
        val body = url.substringAfter(',')
        val bytes = if (head.endsWith(";base64", true)) Base64.decode(Uri.decode(body), Base64.DEFAULT) else Uri.decode(body).toByteArray()
        if (Build.VERSION.SDK_INT >= 29) {
            val values = ContentValues().apply { put(MediaStore.Downloads.DISPLAY_NAME, name); put(MediaStore.Downloads.MIME_TYPE, head.substringBefore(';').ifEmpty { "text/plain" }) }
            val uri = a.contentResolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values)!!
            a.contentResolver.openOutputStream(uri)!!.use { it.write(bytes) }
        } else {
            @Suppress("DEPRECATION") val folder = Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS).apply { mkdirs() }
            val base = name.substringBeforeLast('.'); val ext = name.substringAfterLast('.', "bin")
            generateSequence(0) { it + 1 }.map { File(folder, if (it == 0) name else "$base ($it).$ext") }.first { it.createNewFile() }.writeBytes(bytes)
        }
        a.toast(R.string.download_started)
    } catch (_: Exception) { a.toast(R.string.file_failed) }

    fun choose(callback: ValueCallback<Array<Uri>>, params: WebChromeClient.FileChooserParams): Boolean {
        chooser?.onReceiveValue(null)
        chooser = callback
        val intent = params.createIntent()
        if (params.mode == WebChromeClient.FileChooserParams.MODE_OPEN_MULTIPLE) intent.putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true)
        return try { a.startActivityForResult(intent, UPLOAD); true } catch (_: ActivityNotFoundException) { chooser = null; a.toast(R.string.no_app); false }
    }

    fun importBookmarks() = start(Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("*/*"), IMPORT)
    fun exportBookmarks() = start(Intent(Intent.ACTION_CREATE_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("text/html").putExtra(Intent.EXTRA_TITLE, "netsurfer-bookmarks.html"), EXPORT)
    private fun start(i: Intent, code: Int) { try { a.startActivityForResult(i, code) } catch (_: ActivityNotFoundException) { a.toast(R.string.no_app) } }

    fun result(code: Int, result: Int, data: Intent?) {
        val clip = data?.clipData
        val uris = if (result != Activity.RESULT_OK) emptyList() else if (clip != null) (0 until clip.itemCount).map { clip.getItemAt(it).uri } else listOfNotNull(data?.data)
        // Another app may answer with a file: address inside NetSurfer's own folder. Those are not handed to the page.
        val safe = uris.filter { it?.scheme == "content" && it.authority?.startsWith(a.packageName) != true }
        when (code) {
            UPLOAD -> { chooser?.onReceiveValue(safe.toTypedArray().ifEmpty { null }); chooser = null }
            IMPORT -> safe.firstOrNull()?.let { uri ->
                try {
                    val bytes = a.contentResolver.openInputStream(uri)!!.use { it.readBytes() }
                    val before = a.store.bookmarks
                    val after = Bookmarks.merge(before, Bookmarks.read(Bookmarks.decode(bytes)))
                    a.store.saveBookmarks(after)
                    a.toast(a.getString(R.string.imported, after.count { !it.isFolder } - before.count { !it.isFolder }))
                } catch (_: IllegalArgumentException) { a.toast(R.string.import_failed) } catch (_: Exception) { a.toast(R.string.file_failed) }
            }
            EXPORT -> safe.firstOrNull()?.let { uri ->
                try {
                    a.contentResolver.openOutputStream(uri, "wt")!!.use { it.write(Bookmarks.writeHtml(a.store.bookmarks, "NetSurfer").toByteArray()) }
                    a.toast(R.string.exported)
                } catch (_: Exception) { a.toast(R.string.file_failed) }
            }
        }
    }

    companion object { const val UPLOAD = 1; const val IMPORT = 2; const val EXPORT = 3 }
}
