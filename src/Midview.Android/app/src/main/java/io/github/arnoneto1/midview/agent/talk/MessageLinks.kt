package io.github.arnoneto1.midview.agent.talk

import io.github.arnoneto1.midview.agent.programs.WebsiteCheck
import java.net.URI
import java.net.URISyntaxException

// The website addresses in a teacher's message, which the student taps to
// open in Chrome, as the PC Session's MessageLinks: the teacher sends the
// instructions and the links in one message instead of a message and then
// "Abrir site". No Android classes (JVM tests).
object MessageLinks {
    // start until end (exclusive) of the message's text opens address.
    data class Link(val start: Int, val end: Int, val address: String)

    // "https://..." or "http://...", or "www...." without them; up to the
    // next space, minus the punctuation that ends a sentence around it.
    private val candidate = Regex("""(?:https?://|www\.)[^\s\p{Z}<>"]+""", RegexOption.IGNORE_CASE)

    private const val TRAILING_PUNCTUATION = ".,;:!?'\""

    fun find(text: String): List<Link> =
        candidate.findAll(text).mapNotNull { match ->
            val link = match.value.substring(0, trimmedLength(match.value))
            address(link)?.let { Link(match.range.first, match.range.first + link.length, it) }
        }.toList()

    // The address a link opens: only a web page (http or https), with "www."
    // getting "https://" in front; null for anything else.
    fun address(link: String): String? {
        val text = if (link.startsWith("www.", ignoreCase = true)) "https://$link" else link
        val address = WebsiteCheck.address(text) ?: return null
        val host = try {
            URI(address).host
        } catch (e: URISyntaxException) {
            null
        }
        return if (host != null && host.contains('.')) address else null
    }

    // "(veja https://a.com/x)." ends at "x": the sentence's "." and the
    // ")" that closes a bracket opened before the link aren't part of it,
    // but the ")" of "https://pt.wikipedia.org/wiki/Sol_(estrela)" is.
    private fun trimmedLength(candidate: String): Int {
        var length = candidate.length
        while (length > 0) {
            val last = candidate[length - 1]
            val head = candidate.substring(0, length)
            if (last in TRAILING_PUNCTUATION || (last == ')' && head.count { it == '(' } < head.count { it == ')' })) {
                length--
            } else {
                break
            }
        }
        return length
    }
}
