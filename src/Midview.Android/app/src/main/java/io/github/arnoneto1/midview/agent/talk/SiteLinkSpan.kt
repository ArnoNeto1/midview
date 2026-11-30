package io.github.arnoneto1.midview.agent.talk

import android.text.TextPaint
import android.text.style.ClickableSpan
import android.util.Log
import android.view.View
import io.github.arnoneto1.midview.agent.programs.AndroidPackages

// A website address in the teacher's message or a chat (MessageLinks),
// underlined: tapped, it opens in Chrome, and from then on it shows in
// openedInk. opened: the addresses already tapped on that screen.
class SiteLinkSpan(
    private val address: String,
    private val opened: MutableSet<String>,
    private val ink: Int,
    private val openedInk: Int,
) : ClickableSpan() {
    override fun onClick(widget: View) {
        opened += address
        widget.invalidate()
        try {
            widget.context.startActivity(AndroidPackages.siteIntent(address))
        } catch (e: RuntimeException) {
            // No Chrome to open it with (or blocked): the screen stays as it is.
            Log.w(TAG, "A link did not open", e)
        }
    }

    override fun updateDrawState(ds: TextPaint) {
        ds.color = if (address in opened) openedInk else ink
        ds.isUnderlineText = true
    }

    private companion object {
        const val TAG = "MidviewLink"
    }
}
