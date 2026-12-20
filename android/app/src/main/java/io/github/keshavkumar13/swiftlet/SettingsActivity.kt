package io.github.keshavkumar13.swiftlet

import android.app.role.RoleManager
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.webkit.CookieManager
import android.webkit.WebStorage
import android.webkit.WebView
import android.widget.Toast
import androidx.appcompat.app.AppCompatActivity
import androidx.preference.EditTextPreference
import androidx.preference.Preference
import androidx.preference.PreferenceFragmentCompat
import androidx.webkit.WebViewCompat
import com.google.android.material.appbar.MaterialToolbar
import com.google.android.material.dialog.MaterialAlertDialogBuilder

class SettingsActivity : AppCompatActivity() {
    override fun onResume() {
        super.onResume()
        Updater.resumePending(this)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_settings)
        findViewById<MaterialToolbar>(R.id.toolbar).setNavigationOnClickListener { finish() }
        if (savedInstanceState == null)
            supportFragmentManager.beginTransaction().replace(R.id.settingsHost, SettingsFragment()).commit()
    }
}

class SettingsFragment : PreferenceFragmentCompat() {
    override fun onCreatePreferences(savedInstanceState: Bundle?, rootKey: String?) {
        setPreferencesFromResource(R.xml.prefs, rootKey)
        val ctx = requireContext()

        findPreference<EditTextPreference>("home_page")?.summaryProvider =
            Preference.SummaryProvider<EditTextPreference> { p ->
                val v = p.text?.trim().orEmpty()
                if (v.isEmpty()) "The New tab page" else v
            }
        findPreference<Preference>("theme")?.setOnPreferenceChangeListener { _, _ ->
            Work.ui { Prefs.applyTheme() }
            true
        }
        findPreference<Preference>("adblock")?.summary =
            "Blocking " + String.format("%,d", AdBlock.domainCount) + " ad and tracker domains (AdGuard and Peter Lowe's lists)"

        findPreference<Preference>("default_browser")?.setOnPreferenceClickListener {
            openDefaultBrowserSettings()
            true
        }
        findPreference<Preference>("site_permissions")?.setOnPreferenceClickListener {
            startActivity(Intent(ctx, ListActivity::class.java).putExtra("mode", "sites"))
            true
        }
        findPreference<Preference>("clear_data")?.setOnPreferenceClickListener {
            ClearData.show(requireActivity())
            true
        }
        val engine = try { WebViewCompat.getCurrentWebViewPackage(ctx)?.versionName } catch (_: Exception) { null }
        findPreference<Preference>("version")?.summary =
            "Version " + BuildConfig.VERSION_NAME + (if (engine != null) " · page engine (Chromium) $engine" else "")
        findPreference<Preference>("check_update")?.setOnPreferenceClickListener {
            Updater.check(requireActivity(), true)
            true
        }
        findPreference<Preference>("github")?.apply {
            summary = "github.com/" + BuildConfig.UPDATE_REPO
            setOnPreferenceClickListener {
                startActivity(Intent(Intent.ACTION_VIEW, Uri.parse("https://github.com/" + BuildConfig.UPDATE_REPO)).setPackage(ctx.packageName))
                true
            }
        }
    }

    private fun openDefaultBrowserSettings() {
        val ctx = requireContext()
        try {
            if (Build.VERSION.SDK_INT >= 29) {
                val rm = ctx.getSystemService(RoleManager::class.java)
                if (rm != null && rm.isRoleAvailable(RoleManager.ROLE_BROWSER) && !rm.isRoleHeld(RoleManager.ROLE_BROWSER)) {
                    @Suppress("DEPRECATION")
                    startActivityForResult(rm.createRequestRoleIntent(RoleManager.ROLE_BROWSER), 7)
                    return
                }
                if (rm != null && rm.isRoleHeld(RoleManager.ROLE_BROWSER)) {
                    Toast.makeText(ctx, "Swiftlet is already your default browser", Toast.LENGTH_SHORT).show()
                    return
                }
            }
            startActivity(Intent(Settings.ACTION_MANAGE_DEFAULT_APPS_SETTINGS))
        } catch (_: Exception) {
            try { startActivity(Intent(Settings.ACTION_SETTINGS)) } catch (_: Exception) { }
        }
    }

    private fun clearData() {
        val ctx = requireContext()
        val names = arrayOf("Browsing history", "Cookies and site data", "Cached images and files", "Download list")
        val checked = booleanArrayOf(true, false, true, false)
        MaterialAlertDialogBuilder(ctx)
            .setTitle("Clear browsing data")
            .setMultiChoiceItems(names, checked) { _, i, on -> checked[i] = on }
            .setPositiveButton("Clear") { _, _ ->
                if (checked[0]) Store.clearHistory()
                if (checked[1]) {
                    CookieManager.getInstance().removeAllCookies(null)
                    CookieManager.getInstance().flush()
                    WebStorage.getInstance().deleteAllData()
                }
                if (checked[2]) try { WebView(ctx).apply { clearCache(true); destroy() } } catch (_: Exception) { }
                if (checked[3]) Store.clearDownloads()
                Toast.makeText(ctx, "Cleared", Toast.LENGTH_SHORT).show()
            }
            .setNegativeButton("Cancel", null)
            .show()
    }
}
