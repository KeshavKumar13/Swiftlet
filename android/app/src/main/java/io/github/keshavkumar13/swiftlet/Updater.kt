package io.github.keshavkumar13.swiftlet

import android.app.Activity
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.pm.PackageInstaller
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.provider.Settings
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import androidx.appcompat.app.AlertDialog
import androidx.core.content.FileProvider
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.progressindicator.LinearProgressIndicator
import org.json.JSONObject
import java.io.File
import java.net.HttpURLConnection
import java.net.URL

/**
 * Updates from the GitHub releases (the .apk next to the Windows installer). The file is downloaded by
 * Swiftlet itself (with a progress bar), checked to really be a newer Swiftlet signed for this app, then installed.
 */
object Updater {
    val current: String get() = BuildConfig.VERSION_NAME

    private class Release(val version: String, val apkUrl: String?, val size: Long)
    private class Check(val release: Release?, val error: String?)

    @Volatile private var busy = false
    private var pendingFile: File? = null   // waiting for "Install unknown apps" to be allowed

    private fun newer(a: String, b: String): Boolean {
        val x = a.split('.').map { it.toIntOrNull() ?: 0 }
        val y = b.split('.').map { it.toIntOrNull() ?: 0 }
        for (i in 0 until maxOf(x.size, y.size)) {
            val p = x.getOrElse(i) { 0 }
            val q = y.getOrElse(i) { 0 }
            if (p != q) return p > q
        }
        return false
    }

    private fun latest(): Check {
        val r = try { Net.get("https://api.github.com/repos/" + BuildConfig.UPDATE_REPO + "/releases/latest", 15000) }
        catch (_: Exception) { return Check(null, "No internet connection, or GitHub didn't answer.") }
        if (r.code == 403 || r.code == 429) return Check(null, "GitHub is limiting checks right now. Try again in an hour.")
        if (r.code != 200) return Check(null, "GitHub answered " + r.code + ".")
        return try {
            val o = JSONObject(r.body)
            val tag = o.optString("tag_name").trimStart('v', 'V')
            val assets = o.optJSONArray("assets")
            var url: String? = null
            var size = 0L
            if (assets != null) for (i in 0 until assets.length()) {
                val a = assets.optJSONObject(i) ?: continue
                if (a.optString("name").endsWith(".apk", true)) { url = a.optString("browser_download_url"); size = a.optLong("size"); break }
            }
            Check(Release(tag, url, size), null)
        } catch (_: Exception) { Check(null, "GitHub's answer couldn't be read.") }
    }

    /** Daily automatic check, or "Check for updates now" (manual: also says when you're up to date). */
    fun check(act: Activity, manual: Boolean) {
        if (busy) { if (manual) Toast.makeText(act, "An update is already downloading", Toast.LENGTH_SHORT).show(); return }
        if (!manual) {
            if (!Prefs.autoUpdate) return
            if (System.currentTimeMillis() - Prefs.long("last_update_check", 0) < 20 * 3600 * 1000L) return
        }
        Prefs.put("last_update_check", System.currentTimeMillis())
        if (manual) Toast.makeText(act, "Checking for updates…", Toast.LENGTH_SHORT).show()
        Work.bg {
            val res = latest()
            Work.ui {
                if (act.isFinishing) return@ui
                val rel = res.release
                when {
                    rel == null -> if (manual) message(act, "Couldn't check for updates", res.error ?: "")
                    !newer(rel.version, current) -> if (manual) Toast.makeText(act, "Swiftlet is up to date ($current)", Toast.LENGTH_SHORT).show()
                    rel.apkUrl == null -> if (manual) message(act, "Swiftlet ${rel.version} is almost ready",
                        "The Android file of this version is still being built. Try again in a few minutes.")
                    else -> MaterialAlertDialogBuilder(act)
                        .setTitle("Swiftlet ${rel.version} is available")
                        .setMessage("You have $current." + (if (rel.size > 0) " The update is " + (rel.size / 1048576.0).let { String.format("%.1f", it) } + " MB." else "") +
                            "\n\nYour tabs, bookmarks and settings are kept.")
                        .setPositiveButton("Update now") { _, _ -> download(act, rel) }
                        .setNegativeButton("Later", null)
                        .show()
                }
            }
        }
    }

    private fun message(act: Activity, title: String, text: String) {
        MaterialAlertDialogBuilder(act).setTitle(title).setMessage(text).setPositiveButton("OK", null).show()
    }

    private fun download(act: Activity, rel: Release) {
        val url = rel.apkUrl ?: return
        busy = true
        val pad = act.dp(24)
        val box = LinearLayout(act).apply { orientation = LinearLayout.VERTICAL; setPadding(pad, act.dp(8), pad, 0) }
        val label = TextView(act).apply { text = "Starting the download…" }
        val bar = LinearProgressIndicator(act)
        bar.setMax(100)
        bar.isIndeterminate = true
        bar.setPadding(0, act.dp(12), 0, 0)
        box.addView(label)
        box.addView(bar)
        val cancelled = java.util.concurrent.atomic.AtomicBoolean(false)
        val dlg: AlertDialog = MaterialAlertDialogBuilder(act)
            .setTitle("Downloading Swiftlet ${rel.version}")
            .setView(box)
            .setCancelable(false)
            .setNegativeButton("Cancel") { _, _ -> cancelled.set(true) }
            .show()

        val dir = File(act.cacheDir, "update").apply { mkdirs() }
        dir.listFiles()?.forEach { it.delete() }
        val file = File(dir, "Swiftlet-${rel.version}.apk")
        Work.bg {
            var error: String? = null
            try {
                // GitHub sends the file from another address: follow up to 6 redirects
                var c = open(url)
                var hops = 0
                while (c.responseCode in 300..399 && hops < 6) {
                    val next = c.getHeaderField("Location") ?: break
                    c.disconnect()
                    c = open(URL(URL(c.url.toString()), next).toString())
                    hops++
                }
                if (c.responseCode !in 200..299) throw Exception("GitHub answered " + c.responseCode)
                val total = c.contentLengthLong.let { if (it > 0) it else rel.size }
                var done = 0L
                var lastUi = 0L
                c.inputStream.use { input ->
                    file.outputStream().use { out ->
                        val buf = ByteArray(64 * 1024)
                        while (true) {
                            if (cancelled.get()) throw Exception("cancelled")
                            val n = input.read(buf)
                            if (n < 0) break
                            out.write(buf, 0, n)
                            done += n
                            val now = System.currentTimeMillis()
                            if (now - lastUi > 150) {
                                lastUi = now
                                val d = done
                                Work.ui {
                                    if (total > 0) {
                                        bar.isIndeterminate = false
                                        bar.setProgressCompat((d * 100 / total).toInt(), true)
                                        label.text = String.format("%.1f of %.1f MB", d / 1048576.0, total / 1048576.0)
                                    } else label.text = String.format("%.1f MB", d / 1048576.0)
                                }
                            }
                        }
                    }
                }
                c.disconnect()
                if (total > 0 && done < total) throw Exception("the download stopped early")
                // make sure it's really Swiftlet and really newer
                @Suppress("DEPRECATION")
                val info = act.packageManager.getPackageArchiveInfo(file.path, 0)
                if (info == null || info.packageName != act.packageName) throw Exception("the downloaded file isn't a Swiftlet app")
                if (!newer(info.versionName ?: "0", current) && info.versionName != rel.version) throw Exception("the file isn't a newer version")
            } catch (e: Exception) {
                error = if (e.message == "cancelled") "cancelled" else (e.message ?: "unknown problem")
                file.delete()
            }
            Work.ui {
                busy = false
                try { dlg.dismiss() } catch (_: Exception) { }
                when {
                    error == "cancelled" -> Unit
                    error != null -> MaterialAlertDialogBuilder(act)
                        .setTitle("The update didn't download")
                        .setMessage("Swiftlet couldn't download the update: $error.")
                        .setPositiveButton("Try again") { _, _ -> download(act, rel) }
                        .setNegativeButton("Later", null)
                        .show()
                    else -> install(act, file)
                }
            }
        }
    }

    private fun open(link: String): HttpURLConnection {
        val c = URL(link).openConnection() as HttpURLConnection
        c.instanceFollowRedirects = false
        c.connectTimeout = 20000
        c.readTimeout = 30000
        c.setRequestProperty("User-Agent", Net.UA)
        return c
    }

    private fun install(act: Activity, file: File) {
        if (Build.VERSION.SDK_INT >= 26 && !act.packageManager.canRequestPackageInstalls()) {
            pendingFile = file
            MaterialAlertDialogBuilder(act)
                .setTitle("One more step")
                .setMessage("Android asks you to allow Swiftlet to install its updates (once).\n\nTurn on “Allow from this source”, then come back: the update installs by itself.")
                .setPositiveButton("Open settings") { _, _ ->
                    try {
                        act.startActivity(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:" + act.packageName)))
                    } catch (_: Exception) {
                        act.startActivity(Intent(Settings.ACTION_SECURITY_SETTINGS))
                    }
                }
                .setNegativeButton("Cancel") { _, _ -> pendingFile = null }
                .show()
            return
        }
        pendingFile = null
        Toast.makeText(act, "Installing the update… Swiftlet will close and update", Toast.LENGTH_LONG).show()
        Work.bg {
            try {
                sessionInstall(act, file)
            } catch (e: Exception) {
                // older or unusual phones: Android's installer screen instead
                Work.ui { viewInstall(act, file) }
            }
        }
    }

    /**
     * Installs through Android's app-update service (what app stores use). From Android 12, once Swiftlet has
     * installed one update itself, the next ones go through without the installer screen; otherwise Android shows
     * its confirmation (InstallReceiver opens it).
     */
    private fun sessionInstall(act: Activity, file: File) {
        val installer = act.packageManager.packageInstaller
        val params = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL)
        params.setAppPackageName(act.packageName)
        params.setSize(file.length())
        if (Build.VERSION.SDK_INT >= 31) params.setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_NOT_REQUIRED)
        val id = installer.createSession(params)
        val session = installer.openSession(id)
        try {
            file.inputStream().use { input ->
                session.openWrite("swiftlet.apk", 0, file.length()).use { out ->
                    input.copyTo(out, 64 * 1024)
                    session.fsync(out)
                }
            }
            val intent = Intent(act, InstallReceiver::class.java).setAction(InstallReceiver.ACTION)
            val flags = PendingIntent.FLAG_UPDATE_CURRENT or (if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0)
            val sender = PendingIntent.getBroadcast(act, id, intent, flags)
            session.commit(sender.intentSender)
            session.close()
        } catch (e: Exception) {
            try { session.abandon() } catch (_: Exception) { }
            throw e
        }
    }

    private fun viewInstall(act: Activity, file: File) {
        try {
            val uri = FileProvider.getUriForFile(act, act.packageName + ".files", file)
            val i = Intent(Intent.ACTION_VIEW).setDataAndType(uri, "application/vnd.android.package-archive")
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
            act.startActivity(i)
        } catch (e: Exception) {
            message(act, "The update couldn't start", e.message ?: "")
        }
    }

    /** Back from "Install unknown apps": carry on with the waiting update. */
    fun resumePending(act: Activity) {
        val f = pendingFile ?: return
        if (Build.VERSION.SDK_INT >= 26 && !act.packageManager.canRequestPackageInstalls()) return
        if (!f.exists()) { pendingFile = null; return }
        install(act, f)
    }
}

/** Hears back from Android's app-update service: shows Android's confirmation when it's needed, or why it failed. */
class InstallReceiver : BroadcastReceiver() {
    override fun onReceive(ctx: Context, intent: Intent) {
        when (intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)) {
            PackageInstaller.STATUS_PENDING_USER_ACTION -> {
                val confirm = androidx.core.content.IntentCompat.getParcelableExtra(intent, Intent.EXTRA_INTENT, Intent::class.java) ?: return
                confirm.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                try { ctx.startActivity(confirm) } catch (_: Exception) { }
            }
            PackageInstaller.STATUS_SUCCESS -> Unit // Swiftlet is replaced and restarts when opened
            PackageInstaller.STATUS_FAILURE_ABORTED -> Toast.makeText(ctx, "Update cancelled", Toast.LENGTH_SHORT).show()
            else -> {
                val why = intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE) ?: "unknown problem"
                Toast.makeText(ctx, "The update wasn't installed: $why", Toast.LENGTH_LONG).show()
            }
        }
    }

    companion object {
        const val ACTION = "io.github.keshavkumar13.swiftlet.INSTALL_STATUS"
    }
}
