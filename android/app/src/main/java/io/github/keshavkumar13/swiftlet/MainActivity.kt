package io.github.keshavkumar13.swiftlet

import android.Manifest
import android.annotation.SuppressLint
import android.app.ActivityManager
import android.app.PictureInPictureParams
import android.app.SearchManager
import android.content.ComponentCallbacks2
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.pm.ActivityInfo
import android.content.pm.PackageManager
import android.content.res.ColorStateList
import android.content.res.Configuration
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.net.Uri
import android.net.http.SslError
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.Message
import android.print.PrintAttributes
import android.print.PrintManager
import android.text.Editable
import android.text.TextWatcher
import android.util.Base64
import android.util.Patterns
import android.util.Rational
import android.view.Gravity
import android.view.KeyEvent
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.view.WindowManager
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import android.webkit.CookieManager
import android.webkit.GeolocationPermissions
import android.webkit.PermissionRequest
import android.webkit.RenderProcessGoneDetail
import android.webkit.SslErrorHandler
import android.webkit.ValueCallback
import android.webkit.WebChromeClient
import android.webkit.WebResourceError
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebStorage
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.ImageButton
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import androidx.activity.OnBackPressedCallback
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AppCompatActivity
import androidx.appcompat.widget.PopupMenu
import androidx.core.content.ContextCompat
import androidx.core.content.pm.ShortcutInfoCompat
import androidx.core.content.pm.ShortcutManagerCompat
import androidx.core.graphics.drawable.IconCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.recyclerview.widget.GridLayoutManager
import androidx.recyclerview.widget.ItemTouchHelper
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import androidx.swiperefreshlayout.widget.SwipeRefreshLayout
import androidx.webkit.ProfileStore
import androidx.webkit.WebSettingsCompat
import androidx.webkit.WebViewCompat
import androidx.webkit.WebViewFeature
import com.google.android.material.bottomsheet.BottomSheetDialog
import com.google.android.material.card.MaterialCardView
import com.google.android.material.color.MaterialColors
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.floatingactionbutton.ExtendedFloatingActionButton
import com.google.android.material.materialswitch.MaterialSwitch
import com.google.android.material.progressindicator.LinearProgressIndicator
import com.google.android.material.snackbar.Snackbar
import com.google.android.material.tabs.TabLayout
import org.json.JSONArray
import org.json.JSONObject
import org.json.JSONTokener
import java.io.ByteArrayInputStream
import java.util.Locale

class MainActivity : AppCompatActivity() {

    // ------------------------------------------------------------------ state
    private val tabs = mutableListOf<Tab>()
    private var current: Tab? = null
    private var nextId = 1L
    private var privateProfile: String? = null
    private val closedTabs = ArrayDeque<SavedTab>()
    private var switcherPrivate = false

    // ------------------------------------------------------------------ views
    private lateinit var rootFrame: FrameLayout
    private lateinit var topSlot: FrameLayout
    private lateinit var bottomSlot: FrameLayout
    private lateinit var webContainer: FrameLayout
    private lateinit var refresh: SwipeRefreshLayout
    private lateinit var progress: LinearProgressIndicator
    private lateinit var suggestList: RecyclerView
    private lateinit var bottomBar: LinearLayout
    private lateinit var btnBack: ImageButton
    private lateinit var btnForward: ImageButton
    private lateinit var btnHome: ImageButton
    private lateinit var btnTabs: View
    private lateinit var tabCount: TextView
    private lateinit var btnMenu: ImageButton
    private lateinit var btnBookmarks: ImageButton
    private lateinit var btnDownloads: ImageButton
    private lateinit var addressBar: LinearLayout
    private lateinit var addressPill: LinearLayout
    private lateinit var btnSite: ImageButton
    private lateinit var urlInput: EditText
    private lateinit var btnTranslate: ImageButton
    private lateinit var btnChat: ImageButton
    private lateinit var btnReload: ImageButton
    private lateinit var findBar: LinearLayout
    private lateinit var findInput: EditText
    private lateinit var findCount: TextView
    private lateinit var tabsOverlay: LinearLayout
    private lateinit var tabsGrid: RecyclerView
    private lateinit var tabsMode: TabLayout
    private lateinit var tabsEmpty: TextView
    private lateinit var fullscreenHolder: FrameLayout

    private lateinit var suggestAdapter: SuggestAdapter
    private lateinit var tabsAdapter: TabsAdapter

    // ------------------------------------------------------------------ helpers for other screens and the system
    private var fileCallback: ValueCallback<Array<Uri>>? = null
    private var pendingPermission: ((Boolean) -> Unit)? = null
    private var pendingDownload: (() -> Unit)? = null
    private var customView: View? = null
    private var customCallback: WebChromeClient.CustomViewCallback? = null
    private var printView: WebView? = null
    private var videoW = 0              // the full-screen video's shape (portrait videos aren't turned sideways)
    private var videoH = 0
    private var reloadIcon = 0
    private var scriptsKey = ""
    private var suppressWatcher = false
    private var suggestGen = 0
    private var lastNight = false

    private val fileLauncher = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { r ->
        fileCallback?.onReceiveValue(WebChromeClient.FileChooserParams.parseResult(r.resultCode, r.data))
        fileCallback = null
    }
    private val permLauncher = registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { res ->
        val cb = pendingPermission
        pendingPermission = null
        cb?.invoke(res.values.all { it })
    }
    private val listLauncher = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { r ->
        val url = r.data?.getStringExtra("url") ?: return@registerForActivityResult
        if (r.data?.getBooleanExtra("newTab", false) == true) openTab(url, current?.private ?: false, true, null)
        else loadInCurrent(url)
    }

    // ================================================================== life cycle

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)
        lastNight = isNight()
        bindViews()
        setupAddressBar()
        setupBottomBar()
        setupFindBar()
        setupTabSwitcher()
        setupBack()
        applyBarPosition()
        cleanupPrivateProfiles()
        AdBlock.enabled = Prefs.adBlock
        scriptsKey = scriptsKey()

        // tabs: after a theme change (kept in memory), else the last session
        val survivors = survivingTabs
        survivingTabs = null
        if (survivors != null) {
            survivors.forEach { addRestoredTab(it) }
            tabs.getOrNull(survivingSelected)?.let { selectTab(it) }
        } else if (Prefs.restoreTabs) {
            val (saved, sel) = Store.readSession()
            saved.forEach { addRestoredTab(it) }
            tabs.getOrNull(sel)?.let { selectTab(it) }
        }
        if (!handleIntent(intent) && current == null) {
            if (tabs.isNotEmpty()) selectTab(tabs.last()) else openTab(homeUrl(), false, true, null)
        }
        Work.uiDelayed(4000) { if (!isFinishing) Updater.check(this, false) }
        if (!Prefs.bool("asked_bar_position", false)) Work.uiDelayed(600) { if (!isFinishing) askBarPosition() }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handleIntent(intent)
    }

    override fun onPause() {
        super.onPause()
        saveSession()
        Store.flush()
        CookieManager.getInstance().flush()
    }

    override fun onResume() {
        super.onResume()
        Updater.resumePending(this)
        current?.let { if (it.isNewTab) fillNewTab(it) } // pins / bookmarks may have changed
        applyBarPosition()
        AdBlock.enabled = Prefs.adBlock
        refreshPageScripts()
        for (t in tabs) t.webView?.let { applySettings(it, t) }
        refresh.isEnabled = Prefs.pullRefresh
        updateUi()
    }

    /** Android is short of memory: background tabs go to sleep now (their page history is kept). */
    override fun onTrimMemory(level: Int) {
        super.onTrimMemory(level)
        @Suppress("DEPRECATION")
        val low = level == ComponentCallbacks2.TRIM_MEMORY_RUNNING_LOW || level == ComponentCallbacks2.TRIM_MEMORY_RUNNING_CRITICAL ||
            level >= ComponentCallbacks2.TRIM_MEMORY_MODERATE
        if (low) for (t in tabs) if (t !== current && t.webView != null) sleepTab(t)
    }

    // ------------------------------------------------------------------ picture-in-picture for full-screen videos
    override fun onUserLeaveHint() {
        super.onUserLeaveHint()
        // Android 12 and later go to picture-in-picture by themselves (setAutoEnterEnabled)
        if (customView != null && Build.VERSION.SDK_INT in 26..30 && Prefs.pip)
            try { enterPictureInPictureMode(pipParams(false)) } catch (_: Exception) { }
    }

    override fun onPictureInPictureModeChanged(isInPictureInPictureMode: Boolean, newConfig: Configuration) {
        super.onPictureInPictureModeChanged(isInPictureInPictureMode, newConfig)
        // the small window was closed (not opened back up): stop the video, like Chrome
        if (!isInPictureInPictureMode && !lifecycle.currentState.isAtLeast(androidx.lifecycle.Lifecycle.State.STARTED)) {
            current?.webView?.evaluateJavascript("document.querySelectorAll('video,audio').forEach(function(m){try{m.pause()}catch(e){}})", null)
            exitFullscreen()
        }
    }

    @androidx.annotation.RequiresApi(26)
    private fun pipParams(autoEnter: Boolean): PictureInPictureParams {
        val b = PictureInPictureParams.Builder()
        val w = videoW; val h = videoH
        if (w > 0 && h > 0) {
            // Android accepts shapes between 1:2.39 and 2.39:1
            val r = (w.toDouble() / h).coerceIn(1 / 2.39 + 0.01, 2.39 - 0.01)
            b.setAspectRatio(Rational((r * 1000).toInt(), 1000))
        } else b.setAspectRatio(Rational(16, 9))
        if (Build.VERSION.SDK_INT >= 31) b.setAutoEnterEnabled(autoEnter)
        return b.build()
    }

    override fun onDestroy() {
        for (t in tabs) destroyView(t)
        printView?.destroy()
        super.onDestroy()
    }

    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        // light / dark changed: rebuild the screen with the new colours, keeping the tabs
        if (isNight() != lastNight) {
            lastNight = isNight()
            survivingTabs = tabs.map { SavedTab(it.url, it.title, it.private) }
            survivingSelected = tabs.indexOf(current).coerceAtLeast(0)
            recreate()
            return
        }
        tabsGrid.layoutManager = GridLayoutManager(this, spanCount())
    }

    private fun isNight() = (resources.configuration.uiMode and Configuration.UI_MODE_NIGHT_MASK) == Configuration.UI_MODE_NIGHT_YES

    // ================================================================== views

    private fun bindViews() {
        rootFrame = findViewById(R.id.rootFrame)
        topSlot = findViewById(R.id.topSlot)
        bottomSlot = findViewById(R.id.bottomSlot)
        webContainer = findViewById(R.id.webContainer)
        refresh = findViewById(R.id.refresh)
        progress = findViewById(R.id.progress)
        suggestList = findViewById(R.id.suggestList)
        bottomBar = findViewById(R.id.bottomBar)
        btnBack = findViewById(R.id.btnBack)
        btnForward = findViewById(R.id.btnForward)
        btnHome = findViewById(R.id.btnHome)
        btnBookmarks = findViewById(R.id.btnBookmarks)
        btnDownloads = findViewById(R.id.btnDownloads)
        findBar = findViewById(R.id.findBar)
        findInput = findViewById(R.id.findInput)
        findCount = findViewById(R.id.findCount)
        tabsOverlay = findViewById(R.id.tabsOverlay)
        tabsGrid = findViewById(R.id.tabsGrid)
        tabsMode = findViewById(R.id.tabsMode)
        tabsEmpty = findViewById(R.id.tabsEmpty)
        fullscreenHolder = findViewById(R.id.fullscreenHolder)

        addressBar = LayoutInflater.from(this).inflate(R.layout.address_bar, topSlot, false) as LinearLayout
        addressPill = addressBar.findViewById(R.id.addressPill)
        btnSite = addressBar.findViewById(R.id.btnSite)
        urlInput = addressBar.findViewById(R.id.urlInput)
        btnTranslate = addressBar.findViewById(R.id.btnTranslate)
        btnChat = addressBar.findViewById(R.id.btnChat)
        btnReload = addressBar.findViewById(R.id.btnReload)
        // tab count and menu sit next to the address, like Chrome, and move with it (top or bottom)
        btnTabs = addressBar.findViewById(R.id.btnTabs)
        tabCount = addressBar.findViewById(R.id.tabCount)
        btnMenu = addressBar.findViewById(R.id.btnMenu)

        refresh.setColorSchemeColors(MaterialColors.getColor(refresh, com.google.android.material.R.attr.colorPrimary))
        refresh.setOnChildScrollUpCallback { _, _ -> (current?.webView?.scrollY ?: 0) > 0 || current?.isNewTab == true }
        refresh.setOnRefreshListener {
            current?.let { reloadTab(it) }
            Work.uiDelayed(600) { refresh.isRefreshing = false }
        }
        refresh.isEnabled = Prefs.pullRefresh
    }

    /** The address bar goes above the page, or above the toolbar at the bottom. */
    private fun applyBarPosition() {
        val want = if (Prefs.barBottom) bottomSlot else topSlot
        if (addressBar.parent === want) return
        (addressBar.parent as? ViewGroup)?.removeView(addressBar)
        want.addView(addressBar)
        (suggestList.layoutManager as? LinearLayoutManager)?.apply {
            reverseLayout = Prefs.barBottom
            stackFromEnd = Prefs.barBottom
        }
    }

    private fun color(attr: Int) = MaterialColors.getColor(rootFrame, attr)

    private fun setBarBottom(bottom: Boolean) {
        Prefs.put("bar_bottom", bottom)
        applyBarPosition()
        updateUi()
    }

    /** First start: top (like Chrome) or bottom (like Edge and Firefox's option)? Changeable any time in the menu. */
    private fun askBarPosition() {
        Prefs.put("asked_bar_position", true)
        MaterialAlertDialogBuilder(this)
            .setTitle("Where do you want the address bar?")
            .setMessage("You can change this any time in ⋮ → Settings → Address bar at the bottom.")
            .setPositiveButton("Bottom") { _, _ -> setBarBottom(true) }
            .setNegativeButton("Top") { _, _ -> setBarBottom(false) }
            .show()
    }

    private fun snack(text: String, action: String? = null, onAction: (() -> Unit)? = null) {
        val s = Snackbar.make(rootFrame, text, Snackbar.LENGTH_LONG)
        if (action != null && onAction != null) s.setAction(action) { onAction() }
        s.anchorView = if (Prefs.barBottom) addressBar else bottomBar
        s.show()
    }

    private fun hideKeyboard() {
        val imm = getSystemService(Context.INPUT_METHOD_SERVICE) as InputMethodManager
        imm.hideSoftInputFromWindow(rootFrame.windowToken, 0)
    }

    // ================================================================== tabs

    private fun homeUrl(): String = Prefs.homePage.let { if (it.isEmpty()) NEW_TAB_URL else normalize(it) ?: NEW_TAB_URL }

    private fun addRestoredTab(s: SavedTab) {
        val t = Tab(nextId++, s.private)
        t.url = s.url
        t.title = s.title
        if (t.private && WebViewFeature.isFeatureSupported(WebViewFeature.MULTI_PROFILE).not()) return
        tabs.add(t)
    }

    /** Opens a tab. url = null: an empty tab for a page that opens a window itself. */
    private fun openTab(url: String?, private: Boolean, select: Boolean, parent: Tab?): Tab {
        val t = Tab(nextId++, private)
        t.url = url ?: ""
        if (parent != null) t.parentId = parent.id
        val anchor = parent ?: current
        val at = if (anchor != null && tabs.contains(anchor)) tabs.indexOf(anchor) + 1 else tabs.size
        tabs.add(at, t)
        if (select) selectTab(t) else if (url == null) ensureView(t)
        updateTabCount()
        return t
    }

    private fun selectTab(t: Tab) {
        val old = current
        if (old != null && old !== t) {
            captureThumb(old)
            old.webView?.let { webContainer.removeView(it) }
        }
        current = t
        t.lastUsed = System.currentTimeMillis()
        val wv = ensureView(t)
        if (wv.parent !== webContainer) {
            (wv.parent as? ViewGroup)?.removeView(wv)
            webContainer.addView(wv, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
        }
        hideFind()
        trimLiveViews()
        updateUi()
        updateTabCount()
    }

    private fun ensureView(t: Tab): SwiftletWebView {
        t.webView?.let { return it }
        val wv = createWebView(t)
        t.webView = wv
        val state = t.savedState
        t.savedState = null
        if (state != null && wv.restoreState(state) != null) Unit
        else if (t.url.isNotEmpty()) wv.loadUrl(t.url)
        return wv
    }

    /** Phones with little memory (Android's "low RAM" devices) keep fewer pages loaded. */
    private val maxBackground by lazy {
        val am = getSystemService(Context.ACTIVITY_SERVICE) as? ActivityManager
        if (am?.isLowRamDevice == true) 2 else 5
    }

    /** At most 6 pages stay loaded; older tabs sleep (their history is kept) and wake up when opened. */
    private fun trimLiveViews() {
        val live = tabs.filter { it.webView != null && it !== current }.sortedBy { it.lastUsed }
        val extra = live.size - maxBackground
        if (extra <= 0) return
        for (t in live.take(extra)) sleepTab(t)
    }

    private fun sleepTab(t: Tab) {
        val b = Bundle()
        try { t.webView?.saveState(b); t.savedState = b } catch (_: Exception) { }
        captureThumb(t)
        destroyView(t)
    }

    private fun destroyView(t: Tab) {
        val wv = t.webView ?: return
        t.webView = null
        try {
            (wv.parent as? ViewGroup)?.removeView(wv)
            wv.stopLoading()
            wv.webChromeClient = null
            wv.destroy()
        } catch (_: Exception) { }
    }

    private fun closeTab(t: Tab, undo: Boolean = true) {
        val idx = tabs.indexOf(t)
        if (idx < 0) return
        if (!t.private && !t.isNewTab && t.url.isNotEmpty()) closedTabs.addLast(SavedTab(t.url, t.title, false))
        while (closedTabs.size > 25) closedTabs.removeFirst()
        tabs.remove(t)
        destroyView(t)
        if (t === current) {
            current = null
            val parent = tabs.firstOrNull { it.id == t.parentId && it.private == t.private }
            val next = parent
                ?: tabs.filter { it.private == t.private }.let { same -> same.getOrNull((idx - 1).coerceAtLeast(0)) ?: same.lastOrNull() }
                ?: tabs.lastOrNull()
            if (next != null) selectTab(next) else openTab(homeUrl(), false, true, null)
        }
        if (t.private && tabs.none { it.private }) dropPrivateProfile()
        updateTabCount()
        if (tabsOverlay.visibility == View.VISIBLE) refreshSwitcher()
        if (undo && !t.private && !t.isNewTab) snack("Tab closed", "Undo") { reopenClosedTab() }
    }

    /** Closes all normal (or all private) tabs at once, without waking up sleeping ones on the way. */
    private fun closeAll(private: Boolean) {
        val gone = tabs.filter { it.private == private }
        if (gone.isEmpty()) return
        val wasCurrent = current != null && current in gone
        for (t in gone) {
            if (!t.private && !t.isNewTab && t.url.isNotEmpty()) closedTabs.addLast(SavedTab(t.url, t.title, false))
            tabs.remove(t)
            destroyView(t)
        }
        while (closedTabs.size > 25) closedTabs.removeFirst()
        if (private) dropPrivateProfile()
        if (wasCurrent) {
            current = null
            val next = tabs.lastOrNull()
            if (next != null) selectTab(next) else openTab(homeUrl(), false, true, null)
        }
        updateTabCount()
        refreshSwitcher()
    }

    private fun reopenClosedTab() {
        val s = closedTabs.removeLastOrNull() ?: return
        openTab(s.url, false, true, null)
        hideSwitcher()
    }

    private fun captureThumb(t: Tab) {
        val wv = t.webView ?: return
        if (wv.width <= 0 || wv.height <= 0) return
        try {
            val scale = 0.35f
            val bmp = Bitmap.createBitmap((wv.width * scale).toInt().coerceAtLeast(1), (wv.height * scale).toInt().coerceAtLeast(1), Bitmap.Config.RGB_565)
            val c = Canvas(bmp)
            c.scale(scale, scale)
            c.translate(-wv.scrollX.toFloat(), -wv.scrollY.toFloat())
            wv.draw(c)
            t.thumbnail = bmp
        } catch (_: Throwable) { }
    }

    private fun updateTabCount() {
        val priv = current?.private == true
        val n = tabs.count { it.private == priv }
        tabCount.text = if (n > 99) ":D" else n.toString()
    }

    private fun saveSession() {
        val normal = tabs.filter { !it.private && it.url.isNotEmpty() }
        val sel = normal.indexOf(current).coerceAtLeast(0)
        Store.saveSession(normal.map { SavedTab(it.url, it.title, false) }, sel)
    }

    // ------------------------------------------------------------------ private tabs: their own cookies and storage when the phone's WebView allows it
    private fun privateProfileName(): String? {
        if (!WebViewFeature.isFeatureSupported(WebViewFeature.MULTI_PROFILE)) return null
        val existing = privateProfile
        if (existing != null) return existing
        val name = "private-" + System.currentTimeMillis()
        return try {
            ProfileStore.getInstance().getOrCreateProfile(name)
            privateProfile = name
            name
        } catch (_: Exception) { null }
    }

    private fun dropPrivateProfile() {
        val name = privateProfile ?: return
        privateProfile = null
        Work.uiDelayed(1500) { try { ProfileStore.getInstance().deleteProfile(name) } catch (_: Exception) { } }
    }

    private fun cleanupPrivateProfiles() {
        if (!WebViewFeature.isFeatureSupported(WebViewFeature.MULTI_PROFILE)) return
        try {
            val ps = ProfileStore.getInstance()
            ps.allProfileNames.filter { it.startsWith("private-") }.forEach { try { ps.deleteProfile(it) } catch (_: Exception) { } }
        } catch (_: Exception) { }
    }

    private fun cookiesFor(t: Tab?): CookieManager {
        val name = if (t?.private == true) privateProfile else null
        if (name != null) try { return ProfileStore.getInstance().getProfile(name)?.cookieManager ?: CookieManager.getInstance() } catch (_: Exception) { }
        return CookieManager.getInstance()
    }

    private fun storageFor(t: Tab?): WebStorage {
        val name = if (t?.private == true) privateProfile else null
        if (name != null) try { return ProfileStore.getInstance().getProfile(name)?.webStorage ?: WebStorage.getInstance() } catch (_: Exception) { }
        return WebStorage.getInstance()
    }

    // ================================================================== the page engine

    @SuppressLint("SetJavaScriptEnabled", "JavascriptInterface")
    private fun createWebView(t: Tab): SwiftletWebView {
        val wv = SwiftletWebView(this) { translateSelection(t) }
        if (t.private) privateProfileName()?.let { try { WebViewCompat.setProfile(wv, it) } catch (_: Exception) { } }
        wv.setBackgroundColor(color(com.google.android.material.R.attr.colorSurface))
        val s = wv.settings
        s.javaScriptEnabled = true
        s.domStorageEnabled = true
        s.setSupportZoom(true)
        s.builtInZoomControls = true
        s.displayZoomControls = false
        s.useWideViewPort = true
        s.loadWithOverviewMode = true
        s.mediaPlaybackRequiresUserGesture = false
        s.setSupportMultipleWindows(true)
        s.javaScriptCanOpenWindowsAutomatically = true
        s.allowFileAccess = false
        s.allowContentAccess = true
        s.setGeolocationEnabled(true)
        if (t.private) s.cacheMode = WebSettings.LOAD_NO_CACHE
        applySettings(wv, t)
        if (WebViewFeature.isFeatureSupported(WebViewFeature.REQUESTED_WITH_HEADER_ALLOW_LIST))
            try { WebSettingsCompat.setRequestedWithHeaderOriginAllowList(s, emptySet()) } catch (_: Exception) { }

        wv.webViewClient = PageClient(t)
        wv.webChromeClient = ChromeClient(t)
        wv.addJavascriptInterface(Bridge(t), "SwiftletAndroid")
        if (WebViewFeature.isFeatureSupported(WebViewFeature.DOCUMENT_START_SCRIPT)) {
            try {
                t.scripts = WebViewCompat.addDocumentStartJavaScript(wv, pageScripts(), setOf("*"))
                t.scriptsInjected = true
            } catch (_: Exception) { }
        }
        wv.setDownloadListener { url, ua, cd, mime, _ -> startDownload(t, url, ua, cd, mime) }
        wv.setOnLongClickListener { onLongPress(t) }
        wv.setFindListener { active, count, done -> if (done) findCount.text = if (count == 0) "0/0" else "${active + 1}/$count" }
        return wv
    }

    private fun pageScripts(): String {
        val sb = StringBuilder()
        if (Prefs.adBlock) sb.append(AdBlock.cosmeticScript()).append("\n")
        sb.append(Downloads.keepBlobsScript).append("\n")
        sb.append(Scripts.translate(this))
        return sb.toString()
    }

    /** What the page scripts depend on: when it changes (ad blocker on/off, a site allowed), open tabs get the new scripts. */
    private fun scriptsKey() = Prefs.adBlock.toString() + "|" + Prefs.adAllowSites.sorted().joinToString(",")

    private fun refreshPageScripts() {
        val key = scriptsKey()
        if (key == scriptsKey) return
        scriptsKey = key
        if (!WebViewFeature.isFeatureSupported(WebViewFeature.DOCUMENT_START_SCRIPT)) return
        val js = pageScripts()
        for (t in tabs) {
            val wv = t.webView ?: continue
            try {
                t.scripts?.remove()
                t.scripts = WebViewCompat.addDocumentStartJavaScript(wv, js, setOf("*"))
            } catch (_: Exception) { }
        }
    }

    /** Settings that can change while tabs are open. */
    private fun applySettings(wv: WebView, t: Tab) {
        val s = wv.settings
        s.textZoom = Prefs.textZoom
        s.userAgentString = userAgent(t.desktop)
        CookieManager.getInstance().setAcceptCookie(true)
        try { cookiesFor(t).setAcceptThirdPartyCookies(wv, !Prefs.blockThirdParty) } catch (_: Exception) { CookieManager.getInstance().setAcceptThirdPartyCookies(wv, !Prefs.blockThirdParty) }
        if (WebViewFeature.isFeatureSupported(WebViewFeature.ALGORITHMIC_DARKENING))
            try { WebSettingsCompat.setAlgorithmicDarkeningAllowed(s, Prefs.darkPages) } catch (_: Exception) { }
    }

    /** Looks like Chrome (sites that block "in-app browsers", like Google sign-in, then work). */
    private fun userAgent(desktop: Boolean): String {
        if (desktop) return "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36"
        return mobileUa
    }

    private val mobileUa: String by lazy {
        val def = try { WebSettings.getDefaultUserAgent(this) } catch (_: Exception) { Net.UA }
        def.replace("; wv", "").replace(Regex(" Version/\\d+(\\.\\d+)*"), "")
    }

    /** Reload, or try the address again after "Can't reach this page" (reloading that would only show it again). */
    private fun reloadTab(t: Tab) {
        val wv = t.webView ?: return
        val err = t.errorUrl
        if (err != null) wv.loadUrl(err) else wv.reload()
    }

    private fun loadInCurrent(url: String) {
        val t = current ?: openTab(url, false, true, null)
        hideSwitcher()
        t.url = url
        val wv = ensureView(t)
        wv.loadUrl(url)
        updateUi()
    }

    // ================================================================== page events

    private inner class PageClient(private val t: Tab) : WebViewClient() {
        private var errorShown = false
        private var errorPageComing = false   // Swiftlet's own "Can't reach this page" is being put in

        override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean {
            val url = request.url.toString()
            // a new tab a page opened: where it goes is known now, before anything loads (blocked ones never load)
            if (t.popupOpener != null && request.isForMainFrame && !url.startsWith("about:")) {
                decidePopup(t, url)
                if (t.webView !== view) return true
            }
            val scheme = request.url.scheme?.lowercase() ?: return false
            if (scheme in setOf("http", "https", "file", "about", "data", "blob", "javascript")) return false
            if (!request.isForMainFrame && !request.hasGesture()) return true
            return openExternal(url)
        }

        override fun onPageStarted(view: WebView, url: String, favicon: Bitmap?) {
            if (t.popupOpener != null) {
                if (url.startsWith("about:")) return
                decidePopup(t, url)
                if (t.webView !== view) return // blocked
            }
            if (errorPageComing) errorPageComing = false
            else { errorShown = false; t.errorUrl = null }
            t.url = url
            t.loading = true
            t.adsBlocked.set(0)
            val site = AdBlock.siteOf(Uri.parse(url).host)
            t.adSite = site
            t.adAllowed = AdBlock.allowedOn(site)
            t.trOn = false
            t.trAllowed = false
            t.pageLang = null
            if (favicon != null) t.favicon = favicon
            if (t === current) updateUi()
        }

        override fun onPageFinished(view: WebView, url: String) {
            t.loading = false
            t.url = url
            if (!t.scriptsInjected) view.evaluateJavascript(pageScripts(), null)
            // Swiftlet's "Can't reach this page" (also when you come back to it with Back): not a visit, and Reload retries
            val onErrorPage = errorShown || view.title == ERROR_TITLE
            if (onErrorPage && url.startsWith("http")) t.errorUrl = url
            if (t.isNewTab) fillNewTab(t)
            else if (!t.private && !onErrorPage && url.startsWith("http")) Store.addVisit(url, view.title ?: "")
            if (!t.isNewTab && url.startsWith("http") && !onErrorPage) {
                val site = AdBlock.siteOf(Uri.parse(url).host)
                if (Prefs.translateAlways || (t.trStickySite != null && t.trStickySite == site)) translatePage(t, "auto")
            }
            if (t === current) updateUi()
        }

        override fun doUpdateVisitedHistory(view: WebView, url: String, isReload: Boolean) {
            t.url = url
            if (t === current) updateUi()
        }

        // runs on the page engine's own thread, for every picture, script and frame the page asks for
        override fun shouldInterceptRequest(view: WebView, request: WebResourceRequest): WebResourceResponse? {
            if (!AdBlock.enabled || request.isForMainFrame) return null
            val host = request.url.host ?: return null
            val site = t.adSite
            if (site != null && host.endsWith(site) && (host.length == site.length || host[host.length - site.length - 1] == '.')) return null
            if (t.adAllowed || !AdBlock.isBlocked(host)) return null
            t.adsBlocked.incrementAndGet()
            return WebResourceResponse("text/plain", "utf-8", 403, "Blocked", null, ByteArrayInputStream(ByteArray(0)))
        }

        override fun onReceivedError(view: WebView, request: WebResourceRequest, error: WebResourceError) {
            if (!request.isForMainFrame) return
            val code = error.errorCode
            if (code == WebViewClient.ERROR_HOST_LOOKUP || code == WebViewClient.ERROR_CONNECT || code == WebViewClient.ERROR_TIMEOUT ||
                code == WebViewClient.ERROR_PROXY_AUTHENTICATION || code == WebViewClient.ERROR_UNKNOWN) {
                errorShown = true
                errorPageComing = true
                val url = request.url.toString()
                t.errorUrl = url
                view.loadDataWithBaseURL(url, errorPage(url, error.description?.toString() ?: ""), "text/html", "UTF-8", url)
            }
        }

        override fun onReceivedSslError(view: WebView, handler: SslErrorHandler, error: SslError) {
            if (t !== current) { handler.cancel(); return }
            MaterialAlertDialogBuilder(this@MainActivity)
                .setTitle("This connection isn't private")
                .setMessage((Uri.parse(error.url).host ?: "This site") + " has a security certificate that isn't valid. Someone might be trying to read what you send.")
                .setPositiveButton("Go back") { _, _ -> handler.cancel() }
                .setNegativeButton("Continue anyway") { _, _ -> handler.proceed() }
                .setOnCancelListener { handler.cancel() }
                .show()
        }

        override fun onRenderProcessGone(view: WebView, detail: RenderProcessGoneDetail): Boolean {
            if (t.webView === view) {
                t.webView = null
                try { (view.parent as? ViewGroup)?.removeView(view); view.destroy() } catch (_: Exception) { }
                if (t === current) {
                    selectTab(t)
                    snack("The page stopped working, so Swiftlet reloaded it")
                }
            } else try { view.destroy() } catch (_: Exception) { }
            return true
        }
    }

    private inner class ChromeClient(private val t: Tab) : WebChromeClient() {
        override fun onProgressChanged(view: WebView, newProgress: Int) {
            t.progress = newProgress
            if (t === current) updateProgress()
        }

        override fun onReceivedTitle(view: WebView, title: String?) {
            t.title = title ?: ""
            // (the error page's title isn't the site's: it mustn't replace the name the site has in your history)
            if (!t.private && t.url.startsWith("http") && t.title != ERROR_TITLE) Store.updateTitle(t.url, t.title)
            if (t === current) updateUi()
        }

        override fun onReceivedIcon(view: WebView, icon: Bitmap?) {
            if (icon == null) return
            t.favicon = icon
            if (!t.private) Store.hostOf(t.url)?.let { Store.saveIcon(it, icon) }
            if (t === current) updateSiteIcon()
        }

        override fun onCreateWindow(view: WebView, isDialog: Boolean, isUserGesture: Boolean, resultMsg: Message): Boolean {
            if (!isUserGesture) { snack("Pop-up blocked"); return false }
            val transport = resultMsg.obj as? WebView.WebViewTransport ?: return false
            // The new tab stays hidden until it's known where it goes: a real link, the site's own page or
            // a site you allowed opens; ad servers are blocked; anything else asks first (pop-under ads).
            val tapped = try {
                val h = view.hitTestResult
                if (h.type == WebView.HitTestResult.SRC_ANCHOR_TYPE) h.extra else null
            } catch (_: Exception) { null }
            val p = Tab(nextId++, t.private)
            p.parentId = t.id
            p.popupOpener = t
            p.popupTap = tapped
            val wv = createWebView(p)
            p.webView = wv
            p.progress = 100
            transport.webView = wv
            resultMsg.sendToTarget()
            checkPopupLater(p, 0)
            return true
        }

        override fun onCloseWindow(window: WebView) {
            if (t.popupOpener != null && t.webView === window) { t.popupOpener = null; destroyView(t); return }
            tabs.firstOrNull { it.webView === window }?.let { closeTab(it, false) }
        }

        override fun onShowCustomView(view: View, callback: CustomViewCallback) = enterFullscreen(view, callback)
        override fun onHideCustomView() = exitFullscreen()

        override fun onPermissionRequest(request: PermissionRequest) = handlePermission(t, request)

        override fun onGeolocationPermissionsShowPrompt(origin: String, callback: GeolocationPermissions.Callback) =
            handleLocation(t, origin, callback)

        override fun onShowFileChooser(view: WebView, filePathCallback: ValueCallback<Array<Uri>>, params: FileChooserParams): Boolean {
            fileCallback?.onReceiveValue(null)
            fileCallback = filePathCallback
            return try {
                fileLauncher.launch(params.createIntent())
                true
            } catch (_: Exception) {
                fileCallback = null
                false
            }
        }

        override fun getDefaultVideoPoster(): Bitmap = Bitmap.createBitmap(1, 1, Bitmap.Config.ARGB_8888)
    }

    /** Messages from page scripts (translator, chat saver, New tab page, error page, files made by pages). */
    private inner class Bridge(private val t: Tab) {
        @android.webkit.JavascriptInterface
        fun post(json: String) {
            Work.ui { onPageMessage(t, json) }
        }

        // A file the page made (blob:) comes in pieces; they're written to disk right here, on the bridge's own thread.
        @android.webkit.JavascriptInterface
        fun blobStart(id: String, name: String, mime: String): Boolean =
            Downloads.blobStart(applicationContext, t, id, Downloads.tidyName(name.ifBlank { t.blobName }, mime), mime)

        @android.webkit.JavascriptInterface
        fun blobPart(id: String, base64: String): Boolean = Downloads.blobPart(t, id, base64)

        @android.webkit.JavascriptInterface
        fun blobEnd(id: String, ok: Boolean) {
            Downloads.blobEnd(applicationContext, t, id, ok, t.url) { name ->
                if (!isFinishing) {
                    if (name != null) snack("Saved $name in Downloads", "Open") { Store.downloads.firstOrNull()?.let { Downloads.open(this@MainActivity, it) } }
                    else snack("Couldn't save this file")
                }
            }
        }
    }

    private fun onPageMessage(t: Tab, json: String) {
        val m = try { JSONObject(json) } catch (_: Exception) { return }
        val wv = t.webView ?: return
        when (m.optString("cmd")) {
            "tr.lang" -> { t.pageLang = m.optString("lang"); if (t === current) updateUi() }
            "tr.state" -> {
                // only translations Swiftlet started count (being "on" lets the page use Copy)
                t.trOn = m.optBoolean("on") && t.trAllowed
                t.trStickySite = if (t.trOn) AdBlock.siteOf(Uri.parse(t.url).host) else null
                if (t === current) updateUi()
            }
            "tr.req" -> if (t.trAllowed) {
                val id = m.optDouble("id")
                val arr = m.optJSONArray("items") ?: return
                val items = (0 until arr.length()).map { arr.optString(it) }
                if (items.isEmpty() || items.size > 100) return
                Work.bg {
                    val js = try {
                        val r = Translator.translate(items, true)
                        val pieces = JSONArray()
                        items.forEachIndexed { i, h -> pieces.put(Translator.splitPieces(h, r.texts.getOrNull(i))) }
                        "window.__swTr&&__swTr.res(" + jsNum(id) + "," + pieces + "," + JSONObject.quote(r.lang) + "," +
                            JSONObject.quote(Translator.languageName(r.lang)) + ")"
                    } catch (e: Exception) {
                        "window.__swTr&&__swTr.fail(" + jsNum(id) + "," + JSONObject.quote(e.message ?: "") + ")"
                    }
                    Work.ui { if (t.webView === wv) wv.evaluateJavascript(js, null) }
                }
            }
            "tr.copy" -> if ((t.trOn && t.trAllowed) || System.currentTimeMillis() - t.trBubbleAt < 5 * 60 * 1000L) copyText(m.optString("text"))
            "chat.export" -> onChatExported(t, m)
            // Swiftlet's "Can't reach this page": remember what to try again (also after going back to it)
            "err.page" -> m.optString("url").let { u -> if (u.startsWith("http") && sameUrl(u, t.url)) t.errorUrl = u }
            "err.retry" -> m.optString("url").let { u -> if (u.startsWith("http://") || u.startsWith("https://")) wv.loadUrl(u) }
            "nt.focus" -> if (t.isNewTab) focusAddress()
            "nt.ready" -> if (t.isNewTab) fillNewTab(t)
            "nt.private" -> if (t.isNewTab) openTab(homeUrl(), true, true, null)
            "nt.bookmarks" -> if (t.isNewTab) openList("bookmarks")
            "nt.history" -> if (t.isNewTab) openList("history")
            "nt.remove" -> if (t.isNewTab) removeShortcut(t, m.optString("url"))
        }
    }

    private fun sameUrl(a: String?, b: String?) = a != null && b != null && a.trimEnd('/').equals(b.trimEnd('/'), true)

    /** Where a hidden new tab is going is known: show it, block it, or ask. */
    private fun decidePopup(p: Tab, url: String) {
        val opener = p.popupOpener ?: return
        p.popupOpener = null
        val host = Uri.parse(url).host
        val site = AdBlock.siteOf(host)
        val origin = Store.originOf(opener.url)
        val rule = origin?.let { Store.perm(it, "popups") }
        fun keep() {
            val at = tabs.indexOf(opener).let { if (it >= 0) it + 1 else tabs.size }
            tabs.add(at, p)
            selectTab(p)
            updateTabCount()
        }
        fun drop(note: String?) {
            // often called from inside the new tab's own page events: let go of it now, destroy it a moment later
            val wv = p.webView
            p.webView = null
            if (wv != null) Work.ui {
                try { wv.stopLoading(); wv.webChromeClient = null; wv.destroy() } catch (_: Exception) { }
            }
            if (note != null && opener === current) snack(note)
        }
        when {
            url.startsWith("about:") -> drop(null)
            host != null && Prefs.adBlock && AdBlock.isBlocked(host) -> drop("Blocked a pop-up ad")
            rule == "block" -> drop("Pop-up blocked")
            rule == "allow" -> keep()
            site != null && site == opener.adSite -> keep()             // the site's own page (sign-in windows too)
            sameUrl(p.popupTap, url) -> keep()                          // the link you tapped opens in a new tab
            opener !== current || !tabs.contains(opener) -> drop(null)
            else -> {
                val fromHost = Uri.parse(opener.url).host ?: "This site"
                val remember = com.google.android.material.checkbox.MaterialCheckBox(this).apply {
                    text = "Remember for " + (opener.adSite ?: fromHost)
                    isChecked = false
                }
                val shown = if (url.length > 120) url.take(120) + "…" else url
                val box = LinearLayout(this).apply {
                    orientation = LinearLayout.VERTICAL
                    setPadding(dp(24), dp(4), dp(24), 0)
                    addView(TextView(this@MainActivity).apply {
                        text = shown
                        textSize = 13f
                        setTextColor(color(com.google.android.material.R.attr.colorOnSurfaceVariant))
                    })
                    addView(remember)
                }
                var answered = false
                MaterialAlertDialogBuilder(this)
                    .setTitle("$fromHost wants to open a new tab")
                    .setView(box)
                    .setPositiveButton("Allow") { _, _ ->
                        answered = true
                        if (remember.isChecked && origin != null) Store.setPerm(origin, "popups", "allow")
                        if (p.webView != null) keep()
                    }
                    .setNegativeButton("Block") { _, _ ->
                        answered = true
                        if (remember.isChecked && origin != null) Store.setPerm(origin, "popups", "block")
                        drop(null)
                    }
                    .setOnDismissListener { if (!answered) drop(null) }
                    .show()
            }
        }
    }

    /** A new tab that hasn't gone anywhere yet: still loading (a slow connection) → wait longer; nothing at all → drop it. */
    private fun checkPopupLater(p: Tab, tries: Int) {
        Work.uiDelayed(4000) {
            if (p.popupOpener == null) return@uiDelayed
            val wv = p.webView ?: return@uiDelayed
            val now = wv.url
            when {
                now != null && (now.startsWith("http://") || now.startsWith("https://")) -> decidePopup(p, now)
                p.progress < 100 && tries < 5 -> checkPopupLater(p, tries + 1)
                else -> decidePopup(p, "about:blank") // it never went anywhere
            }
        }
    }

    private fun jsNum(d: Double): String = if (d == Math.floor(d)) d.toLong().toString() else d.toString()

    private fun copyText(text: String) {
        if (text.isEmpty()) return
        val cm = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
        cm.setPrimaryClip(ClipData.newPlainText("Swiftlet", text))
        if (Build.VERSION.SDK_INT < 33) Toast.makeText(this, "Copied", Toast.LENGTH_SHORT).show()
    }

    private fun openExternal(url: String): Boolean {
        try {
            val intent = if (url.startsWith("intent:")) Intent.parseUri(url, Intent.URI_INTENT_SCHEME) else Intent(Intent.ACTION_VIEW, Uri.parse(url))
            intent.addCategory(Intent.CATEGORY_BROWSABLE)
            intent.component = null
            intent.selector = null
            try {
                startActivity(intent)
            } catch (_: Exception) {
                val fallback = intent.getStringExtra("browser_fallback_url")
                if (!fallback.isNullOrEmpty() && fallback.startsWith("http")) loadInCurrent(fallback)
                else snack("No app on this phone can open this link")
            }
        } catch (_: Exception) {
            snack("No app on this phone can open this link")
        }
        return true
    }

    private fun errorPage(url: String, why: String): String {
        val host = TextUtils_html(Uri.parse(url).host ?: url)
        val reason = TextUtils_html(why.removePrefix("net::"))
        val quoted = JSONObject.quote(url) // safe inside the script: "</" comes out as "<\/"
        return """<!DOCTYPE html><html><head><title>$ERROR_TITLE</title><meta name="viewport" content="width=device-width,initial-scale=1"><meta name="color-scheme" content="light dark">
<style>body{font-family:system-ui,Roboto,sans-serif;margin:0;padding:28vh 28px 0;color:#202124;background:#fff}
@media (prefers-color-scheme:dark){body{background:#1f2023;color:#e8eaed}.r{color:#9aa0a6}}
h1{font-size:22px;font-weight:600;margin:16px 0 8px}.r{color:#5f6368;font-size:14px;line-height:1.5}
button{margin-top:28px;border:0;border-radius:22px;padding:12px 26px;font-size:15px;background:#4f46e5;color:#fff}
svg{width:56px;height:56px;fill:#9aa0a6}</style></head><body>
<svg viewBox="0 0 24 24"><path d="M12,2C6.48,2 2,6.48 2,12s4.48,10 10,10 10,-4.48 10,-10S17.52,2 12,2zM13,17h-2v-2h2v2zM13,13h-2V7h2v6z"/></svg>
<h1>Can't reach this page</h1><div class="r">$host didn't answer. Check your internet connection, then try again.<br><small>$reason</small></div>
<button id="retry">Try again</button>
<script>
var U = $quoted;
function tell(o) { try { SwiftletAndroid.post(JSON.stringify(o)); return true; } catch (e) { return false; } }
tell({ cmd: 'err.page', url: U });
document.getElementById('retry').onclick = function () { if (!tell({ cmd: 'err.retry', url: U })) location.href = U; };
</script></body></html>"""
    }

    @Suppress("FunctionName")
    private fun TextUtils_html(s: String) = android.text.TextUtils.htmlEncode(s)

    // ================================================================== address bar

    private fun setupAddressBar() {
        suggestAdapter = SuggestAdapter(
            onPick = { navigate(it) },
            onInsert = { text -> suppressWatcher = true; urlInput.setText(text); urlInput.setSelection(text.length); suppressWatcher = false; updateSuggestions(text) }
        )
        suggestList.layoutManager = LinearLayoutManager(this)
        suggestList.adapter = suggestAdapter
        suggestList.setOnTouchListener { _, _ -> hideKeyboard(); false }

        urlInput.setOnFocusChangeListener { _, focused ->
            if (focused) {
                val t = current
                suppressWatcher = true
                urlInput.setText(if (t == null || t.isNewTab) "" else t.url)
                suppressWatcher = false
                urlInput.post { urlInput.selectAll() }
                suggestList.visibility = View.VISIBLE
                updateSuggestions("")
            } else {
                suggestList.visibility = View.GONE
            }
            updateUi()
        }
        urlInput.addTextChangedListener(object : TextWatcher {
            override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) {}
            override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) {}
            override fun afterTextChanged(s: Editable?) {
                if (!suppressWatcher && urlInput.hasFocus()) {
                    updateSuggestions(s?.toString() ?: "")
                    setReloadIcon(R.drawable.ic_close)
                }
            }
        })
        urlInput.setOnEditorActionListener { _, actionId, event ->
            if (actionId == EditorInfo.IME_ACTION_GO || (event != null && event.keyCode == KeyEvent.KEYCODE_ENTER && event.action == KeyEvent.ACTION_DOWN)) {
                navigate(urlInput.text.toString())
                true
            } else false
        }
        btnReload.setOnClickListener {
            if (urlInput.hasFocus()) {
                if (urlInput.text.isEmpty()) urlInput.clearFocus() else urlInput.setText("")
                return@setOnClickListener
            }
            val t = current ?: return@setOnClickListener
            val wv = t.webView ?: return@setOnClickListener
            if (t.loading) wv.stopLoading() else reloadTab(t)
        }
        btnSite.setOnClickListener {
            val t = current
            if (t == null || t.isNewTab || urlInput.hasFocus()) focusAddress() else showSiteInfo(t)
        }
        btnTranslate.setOnClickListener { current?.let { translatePage(it, "toggle") } }
        btnChat.setOnClickListener { current?.let { saveChat(it) } }
    }

    private fun focusAddress() {
        urlInput.requestFocus()
        val imm = getSystemService(Context.INPUT_METHOD_SERVICE) as InputMethodManager
        imm.showSoftInput(urlInput, InputMethodManager.SHOW_IMPLICIT)
    }

    private fun navigate(text: String) {
        val url = normalize(text) ?: return
        urlInput.clearFocus()
        hideKeyboard()
        loadInCurrent(url)
    }

    /** Typed text → web address, or a search. */
    private fun normalize(input: String): String? {
        val s = input.trim()
        if (s.isEmpty()) return null
        val lower = s.lowercase(Locale.ROOT)
        if (lower.startsWith("http://") || lower.startsWith("https://") || lower.startsWith("file://") ||
            lower.startsWith("about:") || lower.startsWith("data:") || lower.startsWith("view-source:")) return s
        if (!s.contains(' ')) {
            if (Regex("^(localhost|\\d{1,3}(\\.\\d{1,3}){3})(:\\d+)?(/.*)?$").matches(lower)) return "http://$s"
            if (s.contains('.') && Patterns.WEB_URL.matcher(s).matches() && !s.endsWith(".")) return "https://$s"
        }
        return Prefs.searchUrl(s)
    }

    private fun displayUrl(url: String): String = url.removePrefix("https://").removePrefix("http://").removePrefix("www.").trimEnd('/')

    private fun updateSuggestions(text: String) {
        val gen = ++suggestGen
        val q = text.trim()
        val rows = mutableListOf<Suggestion>()
        if (q.isEmpty()) {
            Store.history.take(8).forEach { rows.add(Suggestion(Suggestion.HISTORY, it.title.ifBlank { displayUrl(it.url) }, displayUrl(it.url), it.url, it.url)) }
            suggestAdapter.set(rows)
            return
        }
        val looksUrl = !q.contains(' ') && (q.contains('.') || q.startsWith("localhost"))
        if (looksUrl) rows.add(Suggestion(Suggestion.URL, q, "Open this address", normalize(q) ?: q, q))
        rows.add(Suggestion(Suggestion.SEARCH, q, "Search " + Prefs.engineName, Prefs.searchUrl(q), q))
        val seen = mutableSetOf<String>()
        // no lower-case copies of every entry at each key press; stops looking once there's enough
        Store.bookmarks.asSequence().filter { it.title.contains(q, true) || it.url.contains(q, true) }.take(3).forEach {
            if (seen.add(it.url)) rows.add(Suggestion(Suggestion.BOOKMARK, it.title, displayUrl(it.url), it.url, it.url))
        }
        // history: the site you're typing first ("you" → youtube.com), then the most visited, then the most recent
        Store.history.asSequence().filter { it.url.contains(q, true) || it.title.contains(q, true) }.take(60)
            .sortedByDescending { (if (displayUrl(it.url).startsWith(q, true)) 100000 else 0) + it.visits }
            .take(4).forEach {
                if (seen.add(it.url)) rows.add(Suggestion(Suggestion.HISTORY, it.title.ifBlank { displayUrl(it.url) }, displayUrl(it.url), it.url, it.url))
            }
        suggestAdapter.set(rows)
        if (current?.private == true) return
        Work.bg {
            val remote = try { remoteSuggestions(q) } catch (_: Exception) { emptyList() }
            Work.ui {
                if (gen != suggestGen || !urlInput.hasFocus()) return@ui
                val extra = remote.filter { !it.equals(q, true) }.take(6)
                    .map { Suggestion(Suggestion.SEARCH, it, "", Prefs.searchUrl(it), it) }
                val head = rows.takeWhile { it.type != Suggestion.BOOKMARK && it.type != Suggestion.HISTORY }
                val tail = rows.drop(head.size)
                suggestAdapter.set(head + extra.take(4) + tail + extra.drop(4))
            }
        }
    }

    private fun remoteSuggestions(q: String): List<String> {
        val e = java.net.URLEncoder.encode(q, "UTF-8")
        val url = when (Prefs.engine) {
            "ddg" -> "https://duckduckgo.com/ac/?type=list&q=$e"
            "bing" -> "https://api.bing.com/osjson.aspx?query=$e"
            else -> "https://suggestqueries.google.com/complete/search?client=firefox&q=$e"
        }
        val r = Net.get(url, 3000)
        if (r.code != 200) return emptyList()
        val arr = JSONArray(r.body).optJSONArray(1) ?: return emptyList()
        return (0 until arr.length()).map { arr.optString(it) }.filter { it.isNotBlank() }
    }

    // ================================================================== updating the toolbar

    private fun updateUi() {
        val t = current ?: return
        val editing = urlInput.hasFocus()
        val web = !t.isNewTab && t.url.startsWith("http")
        if (!editing) {
            suppressWatcher = true
            urlInput.setText(if (t.isNewTab) "" else displayUrl(t.url))
            suppressWatcher = false
        }
        urlInput.hint = getString(if (t.private) R.string.private_hint else R.string.address_hint)
        setReloadIcon(if (editing || t.loading) R.drawable.ic_close else R.drawable.ic_refresh)
        btnReload.visibility = if (t.isNewTab && !editing) View.GONE else View.VISIBLE
        val foreign = !t.pageLang.isNullOrEmpty() && !t.pageLang!!.startsWith("en", true)
        btnTranslate.visibility = if (!editing && web && Prefs.translateButton && (foreign || t.trOn)) View.VISIBLE else View.GONE
        btnTranslate.imageTintList = ColorStateList.valueOf(color(if (t.trOn) com.google.android.material.R.attr.colorPrimary else com.google.android.material.R.attr.colorOnSurface))
        btnChat.visibility = if (!editing && Prefs.chatButton && ChatExport.siteOf(t.url) != null) View.VISIBLE else View.GONE
        btnTabs.visibility = if (editing) View.GONE else View.VISIBLE
        btnMenu.visibility = if (editing) View.GONE else View.VISIBLE
        updateSiteIcon()
        btnBack.isEnabled = (t.webView?.canGoBack() == true) || tabs.any { it.id == t.parentId }
        btnForward.isEnabled = t.webView?.canGoForward() == true
        btnBack.alpha = if (btnBack.isEnabled) 1f else 0.35f
        btnForward.alpha = if (btnForward.isEnabled) 1f else 0.35f
        refresh.isEnabled = Prefs.pullRefresh && !t.isNewTab
        applyPrivateLook(t.private)
        updateProgress()
    }

    private fun updateSiteIcon() {
        val t = current ?: return
        val url = t.url
        val (icon, tint) = when {
            urlInput.hasFocus() || t.isNewTab -> Pair(R.drawable.ic_search, com.google.android.material.R.attr.colorOnSurfaceVariant)
            url.startsWith("https://") -> Pair(R.drawable.ic_lock, com.google.android.material.R.attr.colorOnSurfaceVariant)
            url.startsWith("http://") -> Pair(R.drawable.ic_warning, androidx.appcompat.R.attr.colorError)
            else -> Pair(R.drawable.ic_info, com.google.android.material.R.attr.colorOnSurfaceVariant)
        }
        btnSite.setImageResource(icon)
        btnSite.imageTintList = ColorStateList.valueOf(if (t.private) ContextCompat.getColor(this, R.color.private_text) else color(tint))
    }

    private fun updateProgress() {
        val t = current ?: return
        if (t.loading && t.progress < 100) {
            progress.visibility = View.VISIBLE
            progress.setProgressCompat(t.progress.coerceAtLeast(5), true)
        } else progress.visibility = View.GONE
        if (!urlInput.hasFocus()) setReloadIcon(if (t.loading) R.drawable.ic_close else R.drawable.ic_refresh)
    }

    /** The icon is only replaced when it changes (this runs at every step of a page's loading). */
    private fun setReloadIcon(res: Int) {
        if (reloadIcon == res) return
        reloadIcon = res
        btnReload.setImageResource(res)
    }

    private var privateLook: Boolean? = null

    private fun applyPrivateLook(private: Boolean) {
        if (privateLook == private) return
        privateLook = private
        val bar = if (private) ContextCompat.getColor(this, R.color.private_bar) else color(com.google.android.material.R.attr.colorSurface)
        val fg = if (private) ContextCompat.getColor(this, R.color.private_text) else color(com.google.android.material.R.attr.colorOnSurface)
        addressBar.setBackgroundColor(bar)
        bottomBar.setBackgroundColor(bar)
        addressPill.setBackgroundResource(if (private) R.drawable.bg_pill_private else R.drawable.bg_pill)
        urlInput.setTextColor(fg)
        urlInput.setHintTextColor(if (private) Color.argb(170, 232, 234, 237) else color(com.google.android.material.R.attr.colorOnSurfaceVariant))
        val tint = ColorStateList.valueOf(fg)
        for (b in listOf(btnBack, btnForward, btnHome, btnBookmarks, btnDownloads, btnMenu, btnReload, btnChat)) b.imageTintList = tint
        tabCount.setTextColor(fg)
        tabCount.background = android.graphics.drawable.GradientDrawable().apply {
            setStroke(dp(2), fg)
            cornerRadius = dp(6).toFloat()
            setColor(Color.TRANSPARENT)
        }
        window.statusBarColor = bar
        window.navigationBarColor = bar
        val ctl = WindowCompat.getInsetsController(window, window.decorView)
        val light = !private && !isNight()
        ctl.isAppearanceLightStatusBars = light
        ctl.isAppearanceLightNavigationBars = light
    }

    // ================================================================== bottom toolbar

    private fun setupBottomBar() {
        btnBack.setOnClickListener { goBack() }
        btnForward.setOnClickListener { current?.webView?.let { if (it.canGoForward()) it.goForward() } }
        btnHome.setOnClickListener { loadInCurrent(homeUrl()) }
        btnHome.setOnLongClickListener { openTab(homeUrl(), current?.private ?: false, true, null); true }
        btnTabs.setOnClickListener { showSwitcher() }
        btnTabs.setOnLongClickListener {
            val pm = PopupMenu(this, btnTabs)
            pm.menu.add(0, 1, 0, "New tab")
            pm.menu.add(0, 2, 1, "New private tab")
            pm.menu.add(0, 3, 2, "Close this tab")
            pm.setOnMenuItemClickListener {
                when (it.itemId) {
                    1 -> openTab(homeUrl(), false, true, null)
                    2 -> openTab(homeUrl(), true, true, null)
                    3 -> current?.let { c -> closeTab(c) }
                }
                true
            }
            pm.show()
            true
        }
        btnMenu.setOnClickListener { showMenu() }
        btnBookmarks.setOnClickListener { openList("bookmarks") }
        btnBookmarks.setOnLongClickListener {
            val t = current
            if (t != null && !t.isNewTab && t.url.startsWith("http")) {
                val added = Store.toggleBookmark(t.displayTitle, t.url)
                snack(if (added) "Bookmarked" else "Bookmark removed")
            }
            true
        }
        btnDownloads.setOnClickListener { openList("downloads") }
    }

    private fun goBack(): Boolean {
        val t = current ?: return false
        val wv = t.webView
        if (wv != null && wv.canGoBack()) { wv.goBack(); return true }
        val parent = tabs.firstOrNull { it.id == t.parentId }
        if (parent != null) { closeTab(t, false); selectTab(parent); return true }
        return false
    }

    private fun setupBack() {
        onBackPressedDispatcher.addCallback(this, object : OnBackPressedCallback(true) {
            override fun handleOnBackPressed() {
                when {
                    customView != null -> exitFullscreen()
                    tabsOverlay.visibility == View.VISIBLE -> hideSwitcher()
                    findBar.visibility == View.VISIBLE -> hideFind()
                    urlInput.hasFocus() -> { urlInput.clearFocus(); hideKeyboard() }
                    goBack() -> Unit
                    else -> { saveSession(); moveTaskToBack(true) }
                }
            }
        })
    }

    // ================================================================== tab switcher

    private fun spanCount(): Int = (resources.configuration.screenWidthDp / 180).coerceIn(2, 6)

    private fun setupTabSwitcher() {
        tabsAdapter = TabsAdapter(
            onOpen = { t -> hideSwitcher(); selectTab(t) },
            onClose = { t -> closeTab(t, true) }
        )
        tabsGrid.layoutManager = GridLayoutManager(this, spanCount())
        tabsGrid.adapter = tabsAdapter
        ItemTouchHelper(object : ItemTouchHelper.SimpleCallback(0, ItemTouchHelper.LEFT or ItemTouchHelper.RIGHT) {
            override fun onMove(rv: RecyclerView, vh: RecyclerView.ViewHolder, target: RecyclerView.ViewHolder) = false
            override fun onSwiped(vh: RecyclerView.ViewHolder, direction: Int) {
                tabsAdapter.items.getOrNull(vh.bindingAdapterPosition)?.let { closeTab(it, true) } ?: refreshSwitcher()
            }
        }).attachToRecyclerView(tabsGrid)
        tabsMode.addTab(tabsMode.newTab().setText("Tabs"))
        tabsMode.addTab(tabsMode.newTab().setText("Private"))
        tabsMode.addOnTabSelectedListener(object : TabLayout.OnTabSelectedListener {
            override fun onTabSelected(tab: TabLayout.Tab) { switcherPrivate = tab.position == 1; refreshSwitcher() }
            override fun onTabUnselected(tab: TabLayout.Tab) {}
            override fun onTabReselected(tab: TabLayout.Tab) {}
        })
        findViewById<ImageButton>(R.id.tabsBack).setOnClickListener { hideSwitcher() }
        findViewById<ExtendedFloatingActionButton>(R.id.tabsNew).setOnClickListener {
            hideSwitcher()
            openTab(homeUrl(), switcherPrivate, true, null)
        }
        findViewById<ImageButton>(R.id.tabsMore).setOnClickListener { v ->
            val pm = PopupMenu(this, v)
            pm.menu.add(0, 1, 0, if (switcherPrivate) "Close all private tabs" else "Close all tabs")
            if (closedTabs.isNotEmpty()) pm.menu.add(0, 2, 1, "Reopen closed tab")
            pm.setOnMenuItemClickListener {
                when (it.itemId) {
                    1 -> closeAll(switcherPrivate)
                    2 -> reopenClosedTab()
                }
                true
            }
            pm.show()
        }
    }

    private fun showSwitcher() {
        current?.let { captureThumb(it) }
        urlInput.clearFocus()
        hideKeyboard()
        switcherPrivate = current?.private == true
        tabsMode.getTabAt(if (switcherPrivate) 1 else 0)?.select()
        tabsOverlay.visibility = View.VISIBLE
        tabsOverlay.alpha = 0f
        tabsOverlay.animate().alpha(1f).setDuration(150).start()
        refreshSwitcher()
    }

    private fun hideSwitcher() {
        if (tabsOverlay.visibility != View.VISIBLE) return
        tabsOverlay.animate().alpha(0f).setDuration(120).withEndAction { tabsOverlay.visibility = View.GONE }.start()
    }

    private fun refreshSwitcher() {
        val list = tabs.filter { it.private == switcherPrivate }
        tabsAdapter.set(list, current)
        tabsMode.getTabAt(0)?.text = "Tabs (" + tabs.count { !it.private } + ")"
        tabsMode.getTabAt(1)?.text = "Private (" + tabs.count { it.private } + ")"
        tabsEmpty.visibility = if (list.isEmpty()) View.VISIBLE else View.GONE
        tabsEmpty.text = if (switcherPrivate)
            "Private tabs\n\nPages you open here aren't saved in your history" +
                (if (WebViewFeature.isFeatureSupported(WebViewFeature.MULTI_PROFILE)) ", and their cookies are deleted when you close the last private tab."
                else ". (Update “Android System WebView” from the Play Store to also keep their cookies separate.)")
        else "No tabs open"
        val idx = list.indexOf(current)
        if (idx >= 0) tabsGrid.scrollToPosition(idx)
    }

    // ================================================================== menu

    private class MenuEntry(val icon: Int, val label: String, val active: Boolean = false, val action: () -> Unit)

    private fun showMenu() {
        val t = current ?: return
        urlInput.clearFocus()
        val web = !t.isNewTab && t.url.startsWith("http")
        val dlg = BottomSheetDialog(this)
        val v = layoutInflater.inflate(R.layout.sheet_menu, rootFrame, false)
        dlg.setContentView(v)
        val header = v.findViewById<View>(R.id.menuHeader)
        if (web) {
            v.findViewById<ImageView>(R.id.menuIcon).apply {
                val fav = t.favicon
                if (fav != null) { setImageBitmap(fav); imageTintList = null } else setImageResource(R.drawable.ic_globe)
            }
            v.findViewById<TextView>(R.id.menuTitle).text = t.displayTitle
            v.findViewById<TextView>(R.id.menuUrl).text = displayUrl(t.url)
            val star = v.findViewById<ImageButton>(R.id.menuStar)
            fun paintStar() {
                val on = Store.isBookmarked(t.url)
                star.setImageResource(if (on) R.drawable.ic_star else R.drawable.ic_star_border)
                star.imageTintList = ColorStateList.valueOf(color(if (on) com.google.android.material.R.attr.colorPrimary else com.google.android.material.R.attr.colorOnSurface))
            }
            paintStar()
            star.setOnClickListener {
                val added = Store.toggleBookmark(t.displayTitle, t.url)
                paintStar()
                Toast.makeText(this, if (added) "Bookmarked" else "Bookmark removed", Toast.LENGTH_SHORT).show()
            }
            v.findViewById<ImageButton>(R.id.menuShare).setOnClickListener { dlg.dismiss(); share(t.displayTitle, t.url) }
        } else header.visibility = View.GONE

        val items = mutableListOf<MenuEntry>()
        items += MenuEntry(R.drawable.ic_add, "New tab") { openTab(homeUrl(), false, true, null) }
        items += MenuEntry(R.drawable.ic_private, "New private tab") { openTab(homeUrl(), true, true, null) }
        items += MenuEntry(R.drawable.ic_bookmarks, "Bookmarks") { openList("bookmarks") }
        items += MenuEntry(R.drawable.ic_history, "History") { openList("history") }
        items += MenuEntry(R.drawable.ic_download, "Downloads") { openList("downloads") }
        if (web) {
            items += MenuEntry(R.drawable.ic_find, "Find in page") { showFind() }
            if (Prefs.translateButton) items += MenuEntry(R.drawable.ic_translate, if (t.trOn) "Show original" else "Translate to English", t.trOn) { translatePage(t, "toggle") }
            items += MenuEntry(R.drawable.ic_desktop, "Desktop site", t.desktop) { toggleDesktop(t) }
            if (ChatExport.siteOf(t.url) != null) items += MenuEntry(R.drawable.ic_save, "Save this chat") { saveChat(t) }
            val site = t.adSite
            if (Prefs.adBlock && site != null) {
                val allowed = AdBlock.allowedOn(site)
                items += MenuEntry(R.drawable.ic_shield, if (allowed) "Ads allowed here" else "${t.adsBlocked.get()} ads blocked", !allowed) {
                    AdBlock.setAllowed(site, !allowed)
                    refreshPageScripts()
                    t.webView?.reload()
                    snack(if (allowed) "Blocking ads on $site again" else "Ads allowed on $site")
                }
            }
            items += MenuEntry(R.drawable.ic_homescreen, "Add to Home screen") { addToHome(t) }
            items += MenuEntry(R.drawable.ic_print, "Print / PDF") { printPage(t) }
        }
        items += MenuEntry(R.drawable.ic_refresh, "Check for updates") { Updater.check(this, true) }
        items += MenuEntry(R.drawable.ic_settings, "Settings") { startActivity(Intent(this, SettingsActivity::class.java)) }
        items += MenuEntry(R.drawable.ic_exit, "Quit") { saveSession(); finishAndRemoveTask() }

        val grid = v.findViewById<RecyclerView>(R.id.menuGrid)
        val cols = if (resources.configuration.screenWidthDp >= 480) 5 else 4
        grid.layoutManager = GridLayoutManager(this, cols)
        grid.adapter = object : RecyclerView.Adapter<RecyclerView.ViewHolder>() {
            override fun onCreateViewHolder(parent: ViewGroup, viewType: Int): RecyclerView.ViewHolder =
                object : RecyclerView.ViewHolder(layoutInflater.inflate(R.layout.item_menu, parent, false)) {}
            override fun getItemCount() = items.size
            override fun onBindViewHolder(h: RecyclerView.ViewHolder, pos: Int) {
                val e = items[pos]
                val icon = h.itemView.findViewById<ImageView>(R.id.mIcon)
                icon.setImageResource(e.icon)
                icon.setBackgroundResource(if (e.active) R.drawable.bg_circle_on else R.drawable.bg_circle)
                icon.imageTintList = ColorStateList.valueOf(color(if (e.active) com.google.android.material.R.attr.colorOnPrimaryContainer else com.google.android.material.R.attr.colorOnSurface))
                h.itemView.findViewById<TextView>(R.id.mLabel).text = e.label
                h.itemView.setOnClickListener { dlg.dismiss(); e.action() }
            }
        }
        dlg.show()
    }

    private fun openList(mode: String) {
        listLauncher.launch(Intent(this, ListActivity::class.java).putExtra("mode", mode))
    }

    private fun share(title: String, url: String) {
        val i = Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, url).putExtra(Intent.EXTRA_SUBJECT, title)
        startActivity(Intent.createChooser(i, "Share"))
    }

    private fun toggleDesktop(t: Tab) {
        t.desktop = !t.desktop
        val wv = t.webView ?: return
        wv.settings.userAgentString = userAgent(t.desktop)
        wv.reload()
    }

    private fun addToHome(t: Tab) {
        if (!Shortcuts.addToHomeScreen(this, t.displayTitle, t.url, t.favicon)) snack("Your home screen doesn't support this")
    }

    private fun printPage(t: Tab) {
        val wv = t.webView ?: return
        val pm = getSystemService(Context.PRINT_SERVICE) as PrintManager
        val name = t.displayTitle
        pm.print(name, wv.createPrintDocumentAdapter(name), PrintAttributes.Builder().build())
    }

    // ================================================================== find in page

    private fun setupFindBar() {
        findInput.addTextChangedListener(object : TextWatcher {
            override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) {}
            override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) {}
            override fun afterTextChanged(s: Editable?) {
                val q = s?.toString() ?: ""
                if (q.isEmpty()) { current?.webView?.clearMatches(); findCount.text = "" } else current?.webView?.findAllAsync(q)
            }
        })
        findInput.setOnEditorActionListener { _, _, _ -> current?.webView?.findNext(true); hideKeyboard(); true }
        findViewById<ImageButton>(R.id.findUp).setOnClickListener { current?.webView?.findNext(false) }
        findViewById<ImageButton>(R.id.findDown).setOnClickListener { current?.webView?.findNext(true) }
        findViewById<ImageButton>(R.id.findClose).setOnClickListener { hideFind() }
    }

    private fun showFind() {
        findBar.visibility = View.VISIBLE
        findInput.setText("")
        findCount.text = ""
        findInput.requestFocus()
        val imm = getSystemService(Context.INPUT_METHOD_SERVICE) as InputMethodManager
        imm.showSoftInput(findInput, InputMethodManager.SHOW_IMPLICIT)
    }

    private fun hideFind() {
        if (findBar.visibility != View.VISIBLE) return
        findBar.visibility = View.GONE
        current?.webView?.clearMatches()
        hideKeyboard()
    }

    // ================================================================== long-press on links and pictures

    private fun onLongPress(t: Tab): Boolean {
        val wv = t.webView ?: return false
        val hit = wv.hitTestResult
        return when (hit.type) {
            WebView.HitTestResult.SRC_ANCHOR_TYPE -> { linkMenu(t, hit.extra ?: return false, null); true }
            WebView.HitTestResult.IMAGE_TYPE -> { linkMenu(t, null, hit.extra ?: return false); true }
            WebView.HitTestResult.SRC_IMAGE_ANCHOR_TYPE -> {
                val img = hit.extra
                val h = Handler(Looper.getMainLooper()) { msg -> linkMenu(t, msg.data.getString("url"), img); true }
                wv.requestFocusNodeHref(h.obtainMessage())
                true
            }
            else -> false
        }
    }

    private fun linkMenu(t: Tab, link: String?, image: String?) {
        val labels = mutableListOf<String>()
        val acts = mutableListOf<() -> Unit>()
        fun add(l: String, a: () -> Unit) { labels.add(l); acts.add(a) }
        if (!link.isNullOrEmpty() && !link.startsWith("javascript:")) {
            add("Open in new tab") {
                val opened = openTab(link, t.private, false, t)
                snack("Opened in a new tab", "Switch") { if (tabs.contains(opened)) selectTab(opened) }
            }
            if (!t.private) add("Open in private tab") { openTab(link, true, true, null) }
            add("Copy link address") { copyText(link) }
            add("Share link") { share(link, link) }
            if (link.startsWith("http")) add("Download link") { startDownload(t, link, userAgent(false), null, null) }
        }
        if (!image.isNullOrEmpty()) {
            if (image.startsWith("http")) {
                add("Open image in new tab") { openTab(image, t.private, false, t); snack("Opened in a new tab") }
                add("Search with Google Lens") { openTab("https://lens.google.com/uploadbyurl?url=" + Uri.encode(image), t.private, true, t) }
            }
            add("Download image") { startDownload(t, image, userAgent(false), null, null) }
            if (image.startsWith("http")) add("Copy image address") { copyText(image) }
        }
        if (t.isNewTab && !link.isNullOrEmpty() && link.startsWith("http")) {
            labels.clear(); acts.clear() // a New tab shortcut: its own short menu
            add("Open in new tab") { openTab(link, t.private, true, t) }
            if (!t.private) add("Open in private tab") { openTab(link, true, true, null) }
            if (Shortcuts.isPinned(link)) add("Unpin") { Shortcuts.unpin(link); fillNewTab(t) }
            else add("Pin to the top") {
                val title = Store.history.firstOrNull { it.url == link }?.title ?: Store.hostOf(link) ?: link
                Shortcuts.pin(link, title); fillNewTab(t)
            }
            add("Add to Home screen") {
                val title = Store.history.firstOrNull { it.url == link }?.title?.ifBlank { null } ?: Store.hostOf(link) ?: link
                if (!Shortcuts.addToHomeScreen(this, title, link, Store.icon(Store.hostOf(link)))) snack("Your home screen doesn't support this")
            }
            add("Remove from shortcuts") { removeShortcut(t, link) }
        }
        if (labels.isEmpty()) return
        MaterialAlertDialogBuilder(this)
            .setTitle((link ?: image ?: "").let { if (it.length > 80) it.take(80) + "…" else it })
            .setItems(labels.toTypedArray()) { _, i -> acts[i]() }
            .show()
    }

    // ================================================================== downloads

    private fun startDownload(t: Tab, url: String, ua: String?, cd: String?, mime: String?) {
        val go = {
            if (url.startsWith("blob:")) {
                // the name: the page's own (download="…"), else what the engine was told, else "download" + the type's extension
                val name = if (cd.isNullOrBlank()) "" else Downloads.fileName(url, cd, mime)
                t.blobName = name.ifEmpty { "download" }
                t.blobPendingAt = System.currentTimeMillis()
                t.webView?.evaluateJavascript(Downloads.blobScript(url, name), null)
                snack("Saving the file…")
            } else if (url.startsWith("data:")) {
                val name = Downloads.saveDataUrl(this, url, null, t.url)
                if (name != null) snack("Saved $name in Downloads", "Open") { Store.downloads.firstOrNull()?.let { Downloads.open(this, it) } }
                else snack("Couldn't save this file")
            } else {
                try {
                    val name = Downloads.enqueue(this, url, ua, cd, mime, t.url, cookiesFor(t))
                    snack("Downloading $name", "Show") { openList("downloads") }
                } catch (e: Exception) {
                    snack("Couldn't download this file")
                }
            }
        }
        if (Build.VERSION.SDK_INT < 29 && ContextCompat.checkSelfPermission(this, Manifest.permission.WRITE_EXTERNAL_STORAGE) != PackageManager.PERMISSION_GRANTED) {
            pendingPermission = { ok -> if (ok) go() else snack("Swiftlet needs storage access to save downloads") }
            permLauncher.launch(arrayOf(Manifest.permission.WRITE_EXTERNAL_STORAGE))
            return
        }
        go()
    }

    // ================================================================== site permissions

    private fun androidPermsFor(kinds: Collection<String>): Array<String> = kinds.flatMap {
        when (it) {
            "camera" -> listOf(Manifest.permission.CAMERA)
            "microphone" -> listOf(Manifest.permission.RECORD_AUDIO, Manifest.permission.MODIFY_AUDIO_SETTINGS)
            "location" -> listOf(Manifest.permission.ACCESS_FINE_LOCATION, Manifest.permission.ACCESS_COARSE_LOCATION)
            else -> emptyList()
        }
    }.toTypedArray()

    /** Makes sure Android lets Swiftlet use the camera / microphone / location, then reports yes or no. */
    private fun withAndroidPermissions(kinds: Collection<String>, done: (Boolean) -> Unit) {
        val need = androidPermsFor(kinds).filter { ContextCompat.checkSelfPermission(this, it) != PackageManager.PERMISSION_GRANTED }
        if (need.isEmpty()) { done(true); return }
        pendingPermission = { ok ->
            // location: "approximate" is enough
            done(ok || (kinds.contains("location") && ContextCompat.checkSelfPermission(this, Manifest.permission.ACCESS_COARSE_LOCATION) == PackageManager.PERMISSION_GRANTED))
        }
        permLauncher.launch(need.toTypedArray())
    }

    private fun kindLabel(k: String) = when (k) { "camera" -> "camera"; "microphone" -> "microphone"; else -> "location" }

    /** A site asks for something: remembered answer, else ask (like Chrome). */
    private fun askSite(t: Tab, origin: String, kinds: List<String>, done: (Boolean) -> Unit) {
        val saved = kinds.map { Store.perm(origin, it) }
        if (saved.any { it == "block" }) { done(false); return }
        if (saved.all { it == "allow" }) { withAndroidPermissions(kinds, done); return }
        if (t !== current) { done(false); return }
        val host = Uri.parse(origin).host ?: origin
        val what = kinds.joinToString(" and ") { kindLabel(it) }
        val remember = com.google.android.material.checkbox.MaterialCheckBox(this).apply {
            text = "Remember for this site"
            isChecked = true
        }
        val box = FrameLayout(this).apply { setPadding(dp(20), dp(4), dp(20), 0); addView(remember) }
        var answered = false
        MaterialAlertDialogBuilder(this)
            .setTitle("$host wants to use your $what")
            .setView(box)
            .setPositiveButton("Allow") { _, _ ->
                answered = true
                if (remember.isChecked) kinds.forEach { Store.setPerm(origin, it, "allow") }
                withAndroidPermissions(kinds, done)
            }
            .setNegativeButton("Block") { _, _ ->
                answered = true
                if (remember.isChecked) kinds.forEach { Store.setPerm(origin, it, "block") }
                done(false)
            }
            .setOnDismissListener { if (!answered) done(false) }
            .show()
    }

    private fun handlePermission(t: Tab, request: PermissionRequest) {
        val origin = request.origin.toString().trimEnd('/')
        val grant = mutableListOf<String>()
        val kinds = mutableListOf<String>()
        for (r in request.resources) when (r) {
            PermissionRequest.RESOURCE_VIDEO_CAPTURE -> { kinds.add("camera"); grant.add(r) }
            PermissionRequest.RESOURCE_AUDIO_CAPTURE -> { kinds.add("microphone"); grant.add(r) }
            PermissionRequest.RESOURCE_PROTECTED_MEDIA_ID -> grant.add(r) // protected video (Netflix etc.)
        }
        if (grant.isEmpty()) { request.deny(); return }
        if (kinds.isEmpty()) { request.grant(grant.toTypedArray()); return }
        askSite(t, origin, kinds) { ok -> try { if (ok) request.grant(grant.toTypedArray()) else request.deny() } catch (_: Exception) { } }
    }

    private fun handleLocation(t: Tab, origin: String, callback: GeolocationPermissions.Callback) {
        askSite(t, origin.trimEnd('/'), listOf("location")) { ok -> callback.invoke(origin, ok, false) }
    }

    /** Tap the padlock: connection, permissions, ads, cookies. */
    private fun showSiteInfo(t: Tab) {
        val origin = Store.originOf(t.url) ?: return
        val host = Uri.parse(t.url).host ?: return
        val dlg = BottomSheetDialog(this)
        val col = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(20), dp(4), dp(20), dp(24)) }
        fun label(s: String, size: Float, bold: Boolean = false, colorAttr: Int = com.google.android.material.R.attr.colorOnSurface): TextView {
            val tv = TextView(this)
            tv.text = s
            tv.textSize = size
            tv.setTextColor(color(colorAttr))
            if (bold) tv.setTypeface(tv.typeface, android.graphics.Typeface.BOLD)
            return tv
        }
        fun divider() = View(this).apply {
            setBackgroundColor(color(com.google.android.material.R.attr.colorOutlineVariant))
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(1)).apply { setMargins(0, dp(14), 0, dp(14)) }
        }
        fun row(icon: Int, title: String, sub: String?, trailing: View?, onClick: (() -> Unit)?): View {
            val r = LinearLayout(this).apply {
                orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; minimumHeight = dp(56)
                if (onClick != null) {
                    val tv = android.util.TypedValue()
                    theme.resolveAttribute(android.R.attr.selectableItemBackground, tv, true)
                    setBackgroundResource(tv.resourceId)
                    setOnClickListener { onClick() }
                }
            }
            r.addView(ImageView(this).apply {
                setImageResource(icon)
                imageTintList = ColorStateList.valueOf(color(com.google.android.material.R.attr.colorOnSurfaceVariant))
                layoutParams = LinearLayout.LayoutParams(dp(24), dp(24))
            })
            val texts = LinearLayout(this).apply {
                orientation = LinearLayout.VERTICAL
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { marginStart = dp(18) }
            }
            texts.addView(label(title, 15.5f))
            if (sub != null) texts.addView(label(sub, 13f, colorAttr = com.google.android.material.R.attr.colorOnSurfaceVariant).apply { tag = "sub" })
            r.addView(texts)
            if (trailing != null) r.addView(trailing)
            return r
        }

        col.addView(label(host, 20f, true).apply { setPadding(0, dp(8), 0, dp(10)) })
        val https = t.url.startsWith("https://")
        col.addView(row(if (https) R.drawable.ic_lock else R.drawable.ic_warning,
            if (https) "Connection is secure" else "Connection is not secure",
            if (https) "What you send to this site is encrypted" else "Don't enter passwords or card details here", null, null))
        col.addView(divider())

        val permKinds = listOf(Triple("camera", "Camera", R.drawable.ic_camera), Triple("microphone", "Microphone", R.drawable.ic_mic),
            Triple("location", "Location", R.drawable.ic_location), Triple("popups", "Pop-ups and new tabs", R.drawable.ic_open_new))
        fun stateText(v: String?) = when (v) { "allow" -> "Allowed"; "block" -> "Blocked"; else -> "Ask (default)" }
        var changed = false
        for ((key, label, icon) in permKinds) {
            val sw = MaterialSwitch(this)
            sw.isChecked = Store.perm(origin, key) == "allow"
            val r = row(icon, label, stateText(Store.perm(origin, key)), sw, null)
            sw.setOnCheckedChangeListener { _, on ->
                Store.setPerm(origin, key, if (on) "allow" else "block")
                (r.findViewWithTag<TextView>("sub"))?.text = stateText(if (on) "allow" else "block")
                changed = true
                if (on) withAndroidPermissions(listOf(key)) { } // ask Android now, so the site doesn't wait later
            }
            col.addView(r)
        }
        if (Store.sitePerms.containsKey(origin)) {
            col.addView(com.google.android.material.button.MaterialButton(this, null, com.google.android.material.R.attr.borderlessButtonStyle).apply {
                text = "Reset permissions"
                setOnClickListener {
                    listOf("camera", "microphone", "location", "popups").forEach { Store.setPerm(origin, it, null) }
                    dlg.dismiss(); t.webView?.reload()
                }
            })
        }
        col.addView(divider())

        val site = t.adSite
        if (Prefs.adBlock && site != null) {
            val sw = MaterialSwitch(this)
            sw.isChecked = !AdBlock.allowedOn(site)
            sw.setOnCheckedChangeListener { _, on -> AdBlock.setAllowed(site, !on); refreshPageScripts(); changed = true }
            col.addView(row(R.drawable.ic_shield, "Block ads on this site", "${t.adsBlocked.get()} blocked on this page", sw, null))
        }
        col.addView(row(R.drawable.ic_cookie, "Cookies and site data", "Delete them (you'll probably be signed out)", null) {
            dlg.dismiss()
            MaterialAlertDialogBuilder(this)
                .setTitle("Delete data of $host?")
                .setMessage("Cookies and saved data of this site will be deleted. You'll probably be signed out.")
                .setPositiveButton("Delete") { _, _ -> clearSiteData(t, origin, host) }
                .setNegativeButton("Cancel", null)
                .show()
        })
        col.addView(row(R.drawable.ic_settings, "All site permissions", null, null) { dlg.dismiss(); openList("sites") })

        dlg.setContentView(androidx.core.widget.NestedScrollView(this).apply { addView(col) })
        dlg.setOnDismissListener { if (changed) snack("Reload the page to use the new settings", "Reload") { t.webView?.reload() } }
        dlg.show()
    }

    private fun clearSiteData(t: Tab, origin: String, host: String) {
        val cm = cookiesFor(t)
        val url = origin + "/"
        val names = (cm.getCookie(url) ?: "").split(';').map { it.substringBefore('=').trim() }.filter { it.isNotEmpty() }
        val domains = mutableListOf(host)
        var h = host
        while (h.count { it == '.' } >= 2) { h = h.substringAfter('.'); domains.add(h) }
        for (n in names) {
            cm.setCookie(url, "$n=; Max-Age=0; Path=/")
            for (d in domains) cm.setCookie(url, "$n=; Max-Age=0; Path=/; Domain=$d")
        }
        cm.flush()
        try { storageFor(t).deleteOrigin(origin) } catch (_: Exception) { }
        t.webView?.reload()
        snack("Deleted the data of $host")
    }

    // ================================================================== full-screen video

    private fun enterFullscreen(view: View, callback: WebChromeClient.CustomViewCallback) {
        if (customView != null) { callback.onCustomViewHidden(); return }
        customView = view
        customCallback = callback
        fullscreenHolder.addView(view, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
        fullscreenHolder.visibility = View.VISIBLE
        rootFrame.fitsSystemWindows = false
        WindowCompat.getInsetsController(window, window.decorView).apply {
            hide(WindowInsetsCompat.Type.systemBars())
            systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        }
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        // Sideways only for wide videos: an upright one (Shorts, Reels, a phone video) stays upright, like Chrome.
        videoW = 0; videoH = 0
        val wv = current?.webView
        if (wv == null) { requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE; return }
        wv.evaluateJavascript(VIDEO_SHAPE_JS) { res ->
            if (customView !== view) return@evaluateJavascript
            val shape = res?.trim('"') ?: ""
            videoW = shape.substringBefore('x').toIntOrNull() ?: 0
            videoH = shape.substringAfter('x', "").toIntOrNull() ?: 0
            if (videoW <= 0 || videoH <= 0 || videoW >= videoH) requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE
            if (Build.VERSION.SDK_INT >= 31 && Prefs.pip) try { setPictureInPictureParams(pipParams(true)) } catch (_: Exception) { }
        }
    }

    private fun exitFullscreen() {
        val v = customView ?: return
        fullscreenHolder.removeView(v)
        fullscreenHolder.visibility = View.GONE
        customView = null
        rootFrame.fitsSystemWindows = true
        WindowCompat.getInsetsController(window, window.decorView).show(WindowInsetsCompat.Type.systemBars())
        window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED
        rootFrame.requestApplyInsets()
        customCallback?.onCustomViewHidden()
        customCallback = null
        if (Build.VERSION.SDK_INT >= 31) try { setPictureInPictureParams(pipParams(false)) } catch (_: Exception) { }
    }

    // ================================================================== translate

    private fun translatePage(t: Tab, how: String) {
        val wv = t.webView ?: return
        if (!t.url.startsWith("http")) return
        if (how != "restore") t.trAllowed = true
        if (how == "toggle" && t.trOn) t.trStickySite = null
        val call = when (how) { "auto" -> "auto()"; "restore" -> "restore()"; else -> "toggle()" }
        wv.evaluateJavascript("window.__swTr&&window.__swTr.$call", null)
    }

    private fun translateSelection(t: Tab) {
        val wv = t.webView ?: return
        t.trBubbleAt = System.currentTimeMillis()
        wv.evaluateJavascript("(function(){var s=String(window.getSelection()||'').trim();if(s&&window.__swTr)__swTr.bubble(s,null,'');return s;})()") { res ->
            val text = try { JSONTokener(res).nextValue() as? String } catch (_: Exception) { null }
            if (text.isNullOrBlank()) return@evaluateJavascript
            val src = if (text.length > 5000) text.take(5000) else text
            Work.bg {
                val js = try {
                    val r = Translator.translate(listOf(src), false)
                    "window.__swTr&&__swTr.bubble(" + JSONObject.quote(src) + "," + JSONObject.quote((r.texts.firstOrNull() ?: "").trim()) + "," +
                        JSONObject.quote(Translator.languageName(r.lang)) + ")"
                } catch (e: Exception) {
                    "window.__swTr&&__swTr.bubble(" + JSONObject.quote(src) + "," + JSONObject.quote("Couldn't translate this. " + (e.message ?: "")) + ",'')"
                }
                Work.ui { if (t.webView === wv) wv.evaluateJavascript(js, null) }
            }
        }
    }

    // ================================================================== save a whole AI chat

    private fun saveChat(t: Tab) {
        val wv = t.webView ?: return
        t.chatPendingAt = System.currentTimeMillis()
        snack("Reading the chat…")
        wv.evaluateJavascript(Scripts.chatExport(this), null)
    }

    private fun onChatExported(t: Tab, m: JSONObject) {
        if (System.currentTimeMillis() - t.chatPendingAt > 90000 || ChatExport.siteOf(t.url) == null) return
        t.chatPendingAt = 0
        val data = m.optJSONObject("data")
        if (data == null) {
            MaterialAlertDialogBuilder(this).setTitle("Couldn't read this chat")
                .setMessage(m.optString("error").ifEmpty { "No messages found." }).setPositiveButton("OK", null).show()
            return
        }
        val chat = ChatExport.parse(data)
        if (chat.messages.isEmpty()) return
        val formats = arrayOf("PDF (print or save as PDF)", "Web page (.html)", "Markdown (.md)", "Text (.txt)")
        MaterialAlertDialogBuilder(this)
            .setTitle("Save “" + chat.title + "” (" + chat.messages.size + " messages)")
            .setItems(formats) { _, which ->
                when (which) {
                    0 -> printHtml(ChatExport.html(chat), chat.title)
                    1 -> saveText(ChatExport.fileName(chat, ".html"), "text/html", ChatExport.html(chat), t.url)
                    2 -> saveText(ChatExport.fileName(chat, ".md"), "text/markdown", ChatExport.markdown(chat), t.url)
                    else -> saveText(ChatExport.fileName(chat, ".txt"), "text/plain", ChatExport.text(chat), t.url)
                }
            }
            .setNegativeButton("Cancel", null)
            .show()
        if (chat.how == "page") snack("Read from the page: pictures and very old messages may be missing")
    }

    private fun saveText(name: String, mime: String, text: String, source: String) {
        val saved = Downloads.saveBytes(this, name, mime, text.toByteArray(Charsets.UTF_8), source)
        if (saved != null) snack("Saved $saved in Downloads", "Open") { Store.downloads.firstOrNull()?.let { Downloads.open(this, it) } }
        else snack("Couldn't save the file")
    }

    /** PDF: Android's print screen, where "Save as PDF" is a printer. */
    private fun printHtml(html: String, title: String) {
        printView?.destroy()
        val pv = WebView(this)
        printView = pv
        pv.webViewClient = object : WebViewClient() {
            override fun onPageFinished(view: WebView, url: String) {
                val pm = getSystemService(Context.PRINT_SERVICE) as PrintManager
                pm.print(title, view.createPrintDocumentAdapter(title), PrintAttributes.Builder().setMediaSize(PrintAttributes.MediaSize.ISO_A4).build())
            }
        }
        pv.loadDataWithBaseURL("https://swiftlet.local/", html, "text/html", "UTF-8", null)
    }

    // ================================================================== New tab page

    // the New tab page's icons, made once per icon (not again each time the page is shown)
    private val iconDataCache = HashMap<String, Pair<Bitmap, String>>()

    private fun iconData(host: String): String? {
        val bmp = Store.icon(host) ?: return null
        iconDataCache[host]?.let { if (it.first === bmp) return it.second }
        val out = java.io.ByteArrayOutputStream()
        bmp.compress(Bitmap.CompressFormat.PNG, 100, out)
        val data = "data:image/png;base64," + Base64.encodeToString(out.toByteArray(), Base64.NO_WRAP)
        iconDataCache[host] = Pair(bmp, data)
        return data
    }

    /** Hides a site from the New tab shortcuts (its history stays). */
    private fun removeShortcut(t: Tab, url: String) {
        val host = Store.hostOf(url) ?: return
        Shortcuts.unpin(url)
        val hidden = Prefs.ntHidden.toMutableSet()
        hidden.add(host)
        Prefs.ntHidden = hidden
        fillNewTab(t)
        snack("Shortcut removed", "Undo") {
            Prefs.ntHidden = Prefs.ntHidden.toMutableSet().apply { remove(host) }
            fillNewTab(t)
        }
    }

    private val starterSites = listOf(
        "https://www.google.com/" to "Google",
        "https://www.youtube.com/" to "YouTube",
        "https://www.wikipedia.org/" to "Wikipedia",
        "https://mail.google.com/" to "Gmail",
        "https://www.amazon.in/" to "Amazon",
        "https://github.com/" to "GitHub",
        "https://chatgpt.com/" to "ChatGPT",
        "https://news.google.com/" to "News",
    )

    private fun fillNewTab(t: Tab) {
        val wv = t.webView ?: return
        val tiles = JSONArray()
        val hidden = Prefs.ntHidden
        val pinned = Shortcuts.pinned()
        val pinnedHosts = pinned.mapNotNull { Store.hostOf(it.first) }.toSet()
        for ((u, title) in pinned) {
            val host = Store.hostOf(u) ?: continue
            val o = JSONObject().put("url", u).put("title", title).put("host", host).put("pinned", true)
            iconData(host)?.let { o.put("icon", it) }
            tiles.put(o)
        }
        val sites = Store.topSites(24).filter { val h = Store.hostOf(it.url); h !in hidden && h !in pinnedHosts }
            .take((8 - pinned.size).coerceAtLeast(0)).toMutableList()
        // a new install has no history yet: start with well-known sites, like Firefox and Chrome
        for ((u, name) in starterSites) {
            if (sites.size + pinned.size >= 8) break
            val host = Store.hostOf(u)
            if (host in hidden || host in pinnedHosts || sites.any { Store.hostOf(it.url) == host }) continue
            sites.add(Visit(u, name, 0, 0))
        }
        for (v in sites) {
            val host = Store.hostOf(v.url) ?: continue
            val o = JSONObject().put("url", v.url).put("title", v.title.ifBlank { host }).put("host", host)
            iconData(host)?.let { o.put("icon", it) }
            tiles.put(o)
        }
        val data = JSONObject().put("tiles", tiles).put("private", t.private).put("engine", Prefs.engineName).put("webIcons", !t.private)
        wv.evaluateJavascript("window.render&&render($data)", null)
    }

    // ================================================================== links from other apps

    private fun handleIntent(intent: Intent?): Boolean {
        if (intent == null) return false
        val url: String? = when (intent.action) {
            Intent.ACTION_VIEW -> intent.dataString
            Intent.ACTION_SEND -> intent.getStringExtra(Intent.EXTRA_TEXT)?.let { text ->
                val m = Patterns.WEB_URL.matcher(text)
                if (m.find() && text.contains("://")) normalize(m.group()) else normalize(text)
            }
            Intent.ACTION_WEB_SEARCH -> intent.getStringExtra(SearchManager.QUERY)?.let { normalize(it) }
            else -> null
        }
        if (url.isNullOrEmpty()) return false
        intent.action = null // don't open it again after rotating
        hideSwitcher()
        openTab(url, false, true, null)
        return true
    }

    companion object {
        // keeps the tabs (private ones too) when the screen is rebuilt for light / dark mode
        private var survivingTabs: List<SavedTab>? = null
        private var survivingSelected = 0
        private const val ERROR_TITLE = "Can't reach this page"

        /** "1920x1080" for the video being shown full screen (or the one playing), "" if none can be seen. */
        private const val VIDEO_SHAPE_JS = "(function(){var e=document.fullscreenElement||document.webkitFullscreenElement;" +
            "var v=e?(e.tagName==='VIDEO'?e:e.querySelector('video')):null;" +
            "if(!v){var a=document.querySelectorAll('video');for(var i=0;i<a.length;i++){if(!a[i].paused){v=a[i];break;}}}" +
            "return v&&v.videoWidth?v.videoWidth+'x'+v.videoHeight:'';})()"
    }
}

/** Page scripts that ship in the app (shared with Windows Swiftlet). */
object Scripts {
    private var translate: String? = null
    private var chat: String? = null
    private fun asset(ctx: Context, name: String) = try { ctx.assets.open(name).bufferedReader().use { it.readText() } } catch (_: Exception) { "" }
    fun translate(ctx: Context): String = translate ?: asset(ctx, "translate.js").also { translate = it }
    fun chatExport(ctx: Context): String = chat ?: asset(ctx, "chatexport.js").also { chat = it }
}
