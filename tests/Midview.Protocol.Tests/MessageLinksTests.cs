using Midview.Protocol;
using Xunit;

public class MessageLinksTests
{
    private static string[] Texts(string message) =>
        MessageLinks.Find(message).Select(l => message.Substring(l.Start, l.Length)).ToArray();

    // The teacher's own message: instructions and three links, one per line.
    [Fact]
    public void EachLinkInTheMessage_IsFound_WithTheTextAroundItLeftOut()
    {
        const string message =
            "Assistir os  2 vídeos\n" +
            "https://www.youtube.com/watch?v=LBu-vwVoCqg\n" +
            "https://www.youtube.com/watch?v=cjtbK8Ax-q8\n\n" +
            "Fazer as atividades online, copiar e traduzir todas as frases no caderno.\n" +
            "https://wordwall.net/resource/26336444/modal-verbs";

        var links = MessageLinks.Find(message);

        Assert.Equal(
            new[]
            {
                "https://www.youtube.com/watch?v=LBu-vwVoCqg",
                "https://www.youtube.com/watch?v=cjtbK8Ax-q8",
                "https://wordwall.net/resource/26336444/modal-verbs",
            },
            links.Select(l => l.Address.AbsoluteUri));
        Assert.Equal(links.Select(l => l.Address.AbsoluteUri), Texts(message));
    }

    [Fact]
    public void AWwwAddress_OpensWithHttps()
    {
        var link = Assert.Single(MessageLinks.Find("Entrem em www.google.com agora"));

        Assert.Equal("https://www.google.com/", link.Address.AbsoluteUri);
        Assert.Equal("www.google.com", "Entrem em www.google.com agora".Substring(link.Start, link.Length));
    }

    [Theory]
    [InlineData("Abram https://wordwall.net/x.", "https://wordwall.net/x")]
    [InlineData("Abram https://wordwall.net/x, depois copiem", "https://wordwall.net/x")]
    [InlineData("(veja https://wordwall.net/x)", "https://wordwall.net/x")]
    [InlineData("Link: \"https://wordwall.net/x\"!", "https://wordwall.net/x")]
    [InlineData("https://pt.wikipedia.org/wiki/Sol_(estrela)", "https://pt.wikipedia.org/wiki/Sol_(estrela)")]
    [InlineData("HTTPS://WORDWALL.NET/x", "HTTPS://WORDWALL.NET/x")]
    public void PunctuationEndingTheSentence_IsNotPartOfTheLink(string message, string expected) =>
        Assert.Equal(new[] { expected }, Texts(message));

    // Only web pages open: nothing else a message could make the student's
    // computer run.
    [Theory]
    [InlineData("Sem link nenhum aqui.")]
    [InlineData("file://C:/Windows/System32/cmd.exe")]
    [InlineData("ms-settings:display")]
    [InlineData("https://")]
    [InlineData("https://localhost")]
    [InlineData("www.")]
    public void AnythingButAWebPage_IsNotALink(string message) =>
        Assert.Empty(MessageLinks.Find(message));

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/Windows/System32/cmd.exe")]
    [InlineData("C:\\Windows\\System32\\cmd.exe")]
    public void Address_RefusesWhatIsNotAWebPage(string link) =>
        Assert.Null(MessageLinks.Address(link));
}
