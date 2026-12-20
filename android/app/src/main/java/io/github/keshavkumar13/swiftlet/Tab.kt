package io.github.keshavkumar13.swiftlet

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Bitmap
import android.graphics.Rect
import android.os.Bundle
import android.view.ActionMode
import android.view.Menu
import android.view.MenuItem
import android.view.View
import android.webkit.WebView

const val NEW_TAB_URL = "file:///android_asset/newtab.html"

/** One tab. Its page engine (WebView) is created when the tab is first shown and can be put to sleep to save memory. */
class Tab(val id: Long, val private: Boolean) {
    var webView: SwiftletWebView? = null
    var url: String = ""
    var title: String = ""
    var favicon: Bitmap? = null
    var thumbnail: Bitmap? = null
    var savedState: Bundle? = null    // the page history of a sleeping tab
    var parentId: Long = 0            // the tab that opened this one (Back closes it and returns there)
    var progress = 100
    var loading = false
    var desktop = Prefs.desktopDefault
    var adsBlocked = 0
    @Volatile var adSite: String? = null
    var lastUsed = System.currentTimeMillis()
    // translation
    var trOn = false
    var trAllowed = false
    var trStickySite: String? = null
    var pageLang: String? = null
    var chatPendingAt = 0L
    var trBubbleAt = 0L      // a translation bubble was shown (its Copy button may use the clipboard)
    var blobPendingAt = 0L
    var scriptsInjected = false
    // a new tab a page opened: kept out of sight until Swiftlet knows where it goes (pop-up ads)
    var popupOpener: Tab? = null
    var popupTap: String? = null       // the link you tapped just before (a real link opening in a new tab)

    val isNewTab get() = url.isEmpty() || url == NEW_TAB_URL
    val displayTitle get() = if (isNewTab) "New tab" else title.ifBlank { Store.hostOf(url) ?: url }
}

/** WebView with "Translate" added to the menu that appears when you select text. */
@SuppressLint("ViewConstructor")
class SwiftletWebView(context: Context, private val onTranslateSelection: () -> Unit) : WebView(context) {

    override fun startActionMode(callback: ActionMode.Callback?, type: Int): ActionMode? =
        super.startActionMode(wrap(callback), type)

    override fun startActionMode(callback: ActionMode.Callback?): ActionMode? =
        super.startActionMode(wrap(callback))

    private fun wrap(cb: ActionMode.Callback?): ActionMode.Callback? {
        if (cb == null || !Prefs.translateButton) return cb
        return object : ActionMode.Callback2() {
            override fun onCreateActionMode(mode: ActionMode, menu: Menu): Boolean {
                val r = cb.onCreateActionMode(mode, menu)
                if (menu.findItem(TRANSLATE_ID) == null) menu.add(Menu.NONE, TRANSLATE_ID, 150, "Translate")
                return r
            }
            override fun onPrepareActionMode(mode: ActionMode, menu: Menu): Boolean = cb.onPrepareActionMode(mode, menu)
            override fun onActionItemClicked(mode: ActionMode, item: MenuItem): Boolean {
                if (item.itemId == TRANSLATE_ID) {
                    onTranslateSelection()
                    mode.finish()
                    return true
                }
                return cb.onActionItemClicked(mode, item)
            }
            override fun onDestroyActionMode(mode: ActionMode) = cb.onDestroyActionMode(mode)
            override fun onGetContentRect(mode: ActionMode, view: View, outRect: Rect) {
                if (cb is ActionMode.Callback2) cb.onGetContentRect(mode, view, outRect)
                else super.onGetContentRect(mode, view, outRect)
            }
        }
    }

    companion object {
        private const val TRANSLATE_ID = 0x5717
    }
}
