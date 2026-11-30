using Midview.Session;
using Xunit;

// Where the links of a chat with the teacher are in the student's transcript:
// one character per line break, as the transcript (a RichEdit) counts them.
public class ChatTranscriptLinksTests
{
    [Fact]
    public void ALinkInTheFirstLine_IsWhereItIsInTheLine()
    {
        var transcript = new ChatTranscriptLinks();

        var (text, start, links) = transcript.Add("Professor: abram https://wordwall.net/resource/26336444 agora.");

        Assert.Equal(0, start);
        Assert.Equal("Professor: abram https://wordwall.net/resource/26336444 agora.", text);
        var link = Assert.Single(links);
        Assert.Equal(17, link.Start);
        Assert.Equal("https://wordwall.net/resource/26336444", link.Text);
        Assert.Equal(new Uri("https://wordwall.net/resource/26336444"), link.Address);
    }

    [Fact]
    public void LaterLines_ComeAfterOneLineBreak_AndTheirLinksAreCountedFromTheTop()
    {
        var transcript = new ChatTranscriptLinks();
        transcript.Add("Você: oi");

        var (text, start, links) = transcript.Add("Professor: www.google.com");

        Assert.Equal("\nProfessor: www.google.com", text);
        Assert.Equal(9, start); // "Você: oi" is 8, then the line break
        var link = Assert.Single(links);
        Assert.Equal(9 + "Professor: ".Length, link.Start);
        Assert.Equal(new Uri("https://www.google.com"), link.Address);
        Assert.Equal(9 + "Professor: www.google.com".Length, transcript.Length);
    }

    [Fact]
    public void ALineWithCrLf_CountsOneCharacterPerBreak()
    {
        var transcript = new ChatTranscriptLinks();

        var (text, _, links) = transcript.Add("Professor: veja\r\nhttps://a.com.br/x");

        Assert.Equal("Professor: veja\nhttps://a.com.br/x", text);
        Assert.Equal("Professor: veja\n".Length, Assert.Single(links).Start);
    }

    [Fact]
    public void At_FindsTheLinkOfACharacter_AndNothingBesideIt()
    {
        var transcript = new ChatTranscriptLinks();
        transcript.Add("Você: oi");
        var link = Assert.Single(transcript.Add("Professor: https://a.com.br e pronto").Links);

        Assert.Same(link, transcript.At(link.Start));
        Assert.Same(link, transcript.At(link.Start + link.Length - 1));
        Assert.Null(transcript.At(link.Start - 1));
        Assert.Null(transcript.At(link.Start + link.Length));
        Assert.Null(transcript.At(0));
    }

    [Fact]
    public void OnlyWebPages_AreLinks() =>
        Assert.Empty(new ChatTranscriptLinks().Add("Professor: file://c/x javascript:alert(1) localhost").Links);
}
