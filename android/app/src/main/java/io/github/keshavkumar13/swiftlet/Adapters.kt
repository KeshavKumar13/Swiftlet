package io.github.keshavkumar13.swiftlet

import android.annotation.SuppressLint
import android.content.res.ColorStateList
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.ImageButton
import android.widget.ImageView
import android.widget.TextView
import androidx.core.content.ContextCompat
import androidx.recyclerview.widget.RecyclerView
import com.google.android.material.card.MaterialCardView
import com.google.android.material.color.MaterialColors

/** A row under the address bar while typing. */
class Suggestion(val type: Int, val title: String, val sub: String, val target: String, val insert: String) {
    companion object {
        const val SEARCH = 0
        const val URL = 1
        const val HISTORY = 2
        const val BOOKMARK = 3
    }
}

class SuggestAdapter(
    private val onPick: (String) -> Unit,
    private val onInsert: (String) -> Unit,
) : RecyclerView.Adapter<SuggestAdapter.VH>() {

    private var rows: List<Suggestion> = emptyList()

    class VH(v: View) : RecyclerView.ViewHolder(v) {
        val icon: ImageView = v.findViewById(R.id.sIcon)
        val title: TextView = v.findViewById(R.id.sTitle)
        val sub: TextView = v.findViewById(R.id.sSub)
        val insert: ImageButton = v.findViewById(R.id.sInsert)
    }

    @SuppressLint("NotifyDataSetChanged")
    fun set(list: List<Suggestion>) {
        rows = list
        notifyDataSetChanged()
    }

    override fun onCreateViewHolder(parent: ViewGroup, viewType: Int) =
        VH(LayoutInflater.from(parent.context).inflate(R.layout.item_suggest, parent, false))

    override fun getItemCount() = rows.size

    override fun onBindViewHolder(h: VH, position: Int) {
        val r = rows[position]
        val ctx = h.itemView.context
        val icon = when (r.type) {
            Suggestion.URL -> R.drawable.ic_globe
            Suggestion.HISTORY -> R.drawable.ic_history
            Suggestion.BOOKMARK -> R.drawable.ic_star
            else -> R.drawable.ic_search
        }
        val fav = if (r.type == Suggestion.HISTORY || r.type == Suggestion.BOOKMARK) Store.icon(Store.hostOf(r.target)) else null
        if (fav != null) {
            h.icon.setImageBitmap(fav)
            h.icon.imageTintList = null
        } else {
            h.icon.setImageResource(icon)
            h.icon.imageTintList = ColorStateList.valueOf(MaterialColors.getColor(h.itemView, com.google.android.material.R.attr.colorOnSurfaceVariant))
        }
        h.title.text = r.title
        h.sub.text = r.sub
        h.sub.visibility = if (r.sub.isEmpty()) View.GONE else View.VISIBLE
        h.itemView.setOnClickListener { onPick(r.target) }
        h.insert.setOnClickListener { onInsert(r.insert) }
        h.insert.contentDescription = ctx.getString(R.string.address_hint)
    }
}

/** Tab cards in the tab switcher. */
class TabsAdapter(
    private val onOpen: (Tab) -> Unit,
    private val onClose: (Tab) -> Unit,
) : RecyclerView.Adapter<TabsAdapter.VH>() {

    var items: List<Tab> = emptyList()
        private set
    private var selected: Tab? = null

    class VH(v: View) : RecyclerView.ViewHolder(v) {
        val card: MaterialCardView = v as MaterialCardView
        val icon: ImageView = v.findViewById(R.id.tabIcon)
        val title: TextView = v.findViewById(R.id.tabTitle)
        val close: ImageButton = v.findViewById(R.id.tabClose)
        val thumb: ImageView = v.findViewById(R.id.tabThumb)
    }

    @SuppressLint("NotifyDataSetChanged")
    fun set(list: List<Tab>, current: Tab?) {
        items = list
        selected = current
        notifyDataSetChanged()
    }

    override fun onCreateViewHolder(parent: ViewGroup, viewType: Int) =
        VH(LayoutInflater.from(parent.context).inflate(R.layout.item_tab, parent, false))

    override fun getItemCount() = items.size

    override fun onBindViewHolder(h: VH, position: Int) {
        val t = items[position]
        val ctx = h.itemView.context
        h.title.text = t.displayTitle
        val fav = t.favicon
        if (fav != null) {
            h.icon.setImageBitmap(fav)
            h.icon.imageTintList = null
        } else {
            h.icon.setImageResource(if (t.private) R.drawable.ic_private else R.drawable.ic_globe)
            h.icon.imageTintList = ColorStateList.valueOf(MaterialColors.getColor(h.itemView, com.google.android.material.R.attr.colorOnSurfaceVariant))
        }
        val thumb = t.thumbnail
        if (thumb != null) h.thumb.setImageBitmap(thumb) else h.thumb.setImageDrawable(null)
        val isSel = t === selected
        h.card.strokeWidth = if (isSel) (3 * ctx.resources.displayMetrics.density).toInt() else 0
        h.card.strokeColor = MaterialColors.getColor(h.itemView, com.google.android.material.R.attr.colorPrimary)
        if (t.private) h.card.setCardBackgroundColor(ContextCompat.getColor(ctx, R.color.private_pill))
        else h.card.setCardBackgroundColor(MaterialColors.getColor(h.itemView, com.google.android.material.R.attr.colorSurface))
        h.title.setTextColor(if (t.private) ContextCompat.getColor(ctx, R.color.private_text)
            else MaterialColors.getColor(h.itemView, com.google.android.material.R.attr.colorOnSurface))
        h.close.imageTintList = h.title.textColors
        h.itemView.setOnClickListener { onOpen(t) }
        h.close.setOnClickListener { onClose(t) }
    }
}
