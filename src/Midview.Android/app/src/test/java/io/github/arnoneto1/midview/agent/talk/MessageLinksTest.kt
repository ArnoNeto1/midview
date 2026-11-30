package io.github.arnoneto1.midview.agent.talk

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

// The same cases as the PC's MessageLinksTests: a message's links work alike
// on a PC and on a phone.
class MessageLinksTest {
    private fun texts(message: String) = MessageLinks.find(message).map { message.substring(it.start, it.end) }

    // The teacher's own message: instructions and three links, one per line.
    @Test fun eachLinkInTheMessageIsFoundWithTheTextAroundItLeftOut() {
        val message =
            "Assistir os  2 vídeos\n" +
                "https://www.youtube.com/watch?v=LBu-vwVoCqg\n" +
                "https://www.youtube.com/watch?v=cjtbK8Ax-q8\n\n" +
                "Fazer as atividades online, copiar e traduzir todas as frases no caderno.\n" +
                "https://wordwall.net/resource/26336444/modal-verbs"
        val expected = listOf(
            "https://www.youtube.com/watch?v=LBu-vwVoCqg",
            "https://www.youtube.com/watch?v=cjtbK8Ax-q8",
            "https://wordwall.net/resource/26336444/modal-verbs",
        )

        assertEquals(expected, MessageLinks.find(message).map { it.address })
        assertEquals(expected, texts(message))
    }

    @Test fun aWwwAddressOpensWithHttps() {
        val message = "Entrem em www.google.com agora"
        val link = MessageLinks.find(message).single()

        assertEquals("https://www.google.com", link.address)
        assertEquals("www.google.com", message.substring(link.start, link.end))
    }

    @Test fun punctuationEndingTheSentenceIsNotPartOfTheLink() {
        val cases = mapOf(
            "Abram https://wordwall.net/x." to "https://wordwall.net/x",
            "Abram https://wordwall.net/x, depois copiem" to "https://wordwall.net/x",
            "(veja https://wordwall.net/x)" to "https://wordwall.net/x",
            "Link: \"https://wordwall.net/x\"!" to "https://wordwall.net/x",
            "https://pt.wikipedia.org/wiki/Sol_(estrela)" to "https://pt.wikipedia.org/wiki/Sol_(estrela)",
            "HTTPS://WORDWALL.NET/x" to "HTTPS://WORDWALL.NET/x",
        )
        for ((message, expected) in cases) {
            assertEquals(message, listOf(expected), texts(message))
        }
    }

    // Only web pages open: nothing else a message could make the phone open.
    @Test fun anythingButAWebPageIsNotALink() {
        for (message in listOf(
            "Sem link nenhum aqui.",
            "file://C:/Windows/System32/cmd.exe",
            "ms-settings:display",
            "https://",
            "https://localhost",
            "www.",
        )) {
            assertTrue(message, MessageLinks.find(message).isEmpty())
        }
    }

    @Test fun addressRefusesWhatIsNotAWebPage() {
        assertNull(MessageLinks.address("javascript:alert(1)"))
        assertNull(MessageLinks.address("file:///sdcard/Download/x.apk"))
        assertNull(MessageLinks.address("intent://scan/#Intent;scheme=zxing;end"))
        assertNull(MessageLinks.address("content://media/external/file/1"))
    }
}
