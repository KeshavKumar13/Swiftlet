package io.github.keshavkumar13.swiftlet

import android.app.Activity
import android.app.DownloadManager
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.Settings
import android.widget.Toast
import androidx.core.content.ContextCompat
import androidx.core.content.FileProvider
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import org.json.JSONObject
import java.io.File

/** Updates from the GitHub releases (the same releases as Windows Swiftlet; the .apk file in each). */
object Updater {
    val current: String get() = BuildConfig.VERSION_NAME

    class Release(val version: String, val apkUrl: String, val notes: String)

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

    private fun latest(): Release? {
        val r = Net.get("https://api.github.com/repos/" + BuildConfig.UPDATE_REPO + "/releases/latest", 15000)
        if (r.code != 200) return null
        val o = JSONObject(r.body)
        val tag = o.optString("tag_name").trimStart('v', 'V')
        val assets = o.optJSONArray("assets") ?: return null
        for (i in 0 until assets.length()) {
            val a = assets.optJSONObject(i) ?: continue
            if (a.optString("name").endsWith(".apk", true))
                return Release(tag, a.optString("browser_download_url"), o.optString("body"))
        }
        return null
    }

    /** Daily check (manual = from Settings: also says when you're up to date). */
    fun check(act: Activity, manual: Boolean) {
        if (!manual) {
            if (!Prefs.autoUpdate) return
            if (System.currentTimeMillis() - Prefs.long("last_update_check", 0) < 20 * 3600 * 1000L) return
        }
        Prefs.put("last_update_check", System.currentTimeMillis())
        if (manual) Toast.makeText(act, "Checking for updates…", Toast.LENGTH_SHORT).show()
        Work.bg {
            val rel = try { latest() } catch (_: Exception) { null }
            Work.ui {
                if (act.isFinishing) return@ui
                if (rel != null && newer(rel.version, current)) {
                    MaterialAlertDialogBuilder(act)
                        .setTitle("Swiftlet ${rel.version} is available")
                        .setMessage("You have ${current}. Download and install the update now?")
                        .setPositiveButton("Update") { _, _ -> download(act, rel) }
                        .setNegativeButton("Later", null)
                        .show()
                } else if (manual) {
                    Toast.makeText(act, if (rel == null) "Couldn't check for updates" else "Swiftlet is up to date ($current)", Toast.LENGTH_SHORT).show()
                }
            }
        }
    }

    private fun download(act: Activity, rel: Release) {
        val ctx = act.applicationContext
        val name = "Swiftlet-${rel.version}.apk"
        val dir = ctx.getExternalFilesDir(Environment.DIRECTORY_DOWNLOADS) ?: return
        File(dir, name).delete()
        val dm = ctx.getSystemService(Context.DOWNLOAD_SERVICE) as DownloadManager
        val req = DownloadManager.Request(Uri.parse(rel.apkUrl))
            .setTitle("Swiftlet ${rel.version}")
            .setMimeType("application/vnd.android.package-archive")
            .setNotificationVisibility(DownloadManager.Request.VISIBILITY_VISIBLE)
            .setDestinationInExternalFilesDir(ctx, Environment.DIRECTORY_DOWNLOADS, name)
        val id = dm.enqueue(req)
        Toast.makeText(act, "Downloading the update…", Toast.LENGTH_SHORT).show()
        val receiver = object : BroadcastReceiver() {
            override fun onReceive(c: Context, intent: Intent) {
                if (intent.getLongExtra(DownloadManager.EXTRA_DOWNLOAD_ID, -1) != id) return
                try { ctx.unregisterReceiver(this) } catch (_: Exception) { }
                install(ctx, File(dir, name))
            }
        }
        ContextCompat.registerReceiver(ctx, receiver, IntentFilter(DownloadManager.ACTION_DOWNLOAD_COMPLETE), ContextCompat.RECEIVER_EXPORTED)
    }

    fun install(ctx: Context, file: File) {
        if (!file.exists()) { Toast.makeText(ctx, "The update didn't download. Try again later.", Toast.LENGTH_LONG).show(); return }
        if (Build.VERSION.SDK_INT >= 26 && !ctx.packageManager.canRequestPackageInstalls()) {
            Toast.makeText(ctx, "Allow Swiftlet to install updates, then check for updates again", Toast.LENGTH_LONG).show()
            try {
                ctx.startActivity(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:" + ctx.packageName))
                    .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
            } catch (_: Exception) { }
            return
        }
        val uri = FileProvider.getUriForFile(ctx, ctx.packageName + ".files", file)
        val i = Intent(Intent.ACTION_VIEW).setDataAndType(uri, "application/vnd.android.package-archive")
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
        try { ctx.startActivity(i) } catch (_: Exception) { }
    }
}
