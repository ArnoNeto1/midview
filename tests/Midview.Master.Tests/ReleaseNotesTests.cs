using System.IO;
using Midview.Master;
using Xunit;
using static Midview.Master.ReleaseNotes;

public class ReleaseNotesTests
{
    // How the notes of each version are written today (0.0.48 on).
    private const string Today = """
        ## Novidades

        - **Senha de administrador obrigatória no Preparar.** Na etapa **"Papel de parede"** não dá mais.
        - **Correção:** salvar a senha podia fechar o Midview.

        ## Como atualizar

        1. No computador do professor, aceite o aviso **"Chegou uma versão nova do Midview"**.
        2. As máquinas dos alunos não precisam desta versão.

        ## Para trocar de rede quando precisar

        Com a **senha** definida, alguém da escola libera o Wi-Fi.
        """;

    [Fact]
    public void TheNotes_LeaveOutHowToUpdate_AndKeepTheRest()
    {
        var blocks = Blocks(Today);

        Assert.Equal(
            new[]
            {
                (BlockKind.Bullet, "Senha de administrador obrigatória no Preparar. Na etapa \"Papel de parede\" não dá mais."),
                (BlockKind.Bullet, "Correção: salvar a senha podia fechar o Midview."),
                (BlockKind.Heading, "Para trocar de rede quando precisar"),
                (BlockKind.Paragraph, "Com a senha definida, alguém da escola libera o Wi-Fi."),
            },
            blocks.Select(block => (block.Kind, block.Text)));
    }

    [Fact]
    public void BoldText_IsBold_AndTheRestIsNot()
    {
        var runs = Runs("**Correção:** salvar a senha **não** fecha mais.");

        Assert.Equal(
            new[] { new Run("Correção:", true), new Run(" salvar a senha ", false), new Run("não", true), new Run(" fecha mais.", false) },
            runs);
    }

    [Fact]
    public void CodeAndLinks_ShowAsTheirText_AndAnUnclosedBoldStaysAsWritten()
    {
        Assert.Equal("Rode o MidviewSetup.exe", string.Concat(Runs("Rode o `MidviewSetup.exe`").Select(r => r.Text)));
        Assert.Equal("veja o site", string.Concat(Runs("veja o [site](https://arnoneto1.github.io/midview/)").Select(r => r.Text)));
        Assert.Equal(new[] { new Run("2 ", false), new Run("**3", false) }, Runs("2 **3"));
    }

    // The first versions: a summary, then "Como atualizar", then "O que
    // mudou" with bold lines as titles, quotes and numbered steps.
    [Fact]
    public void TheFirstVersionsNotes_KeepTheirSummaryAndWhatChanged()
    {
        const string first = """
            Correções no computador do professor: **meio emoji** não fecha mais.

            ## Como atualizar

            1. Rode o `MidviewSetup.exe`.

            > Já funcionam com alunos na versão anterior.

            ## O que mudou

            **Meio emoji colado**

            Ao copiar um texto,
            às vezes um emoji vem cortado.

            1. Abra a **Mensagem**.
            2. Envie.
            """;

        var blocks = Blocks(first);

        Assert.Equal(
            new[]
            {
                (BlockKind.Paragraph, "Correções no computador do professor: meio emoji não fecha mais."),
                (BlockKind.Paragraph, "Meio emoji colado"),
                (BlockKind.Paragraph, "Ao copiar um texto, às vezes um emoji vem cortado."),
                (BlockKind.Numbered, "Abra a Mensagem."),
                (BlockKind.Numbered, "Envie."),
            },
            blocks.Select(block => (block.Kind, block.Text)));
        Assert.Equal(new[] { "1.", "2." }, blocks.Where(b => b.Kind == BlockKind.Numbered).Select(b => b.Marker));
    }

    [Fact]
    public void AHeadingThatIsNotJustNews_IsShown()
    {
        var blocks = Blocks("## Correção urgente\n\nO Midview não abria.");

        Assert.Equal(BlockKind.Heading, blocks[0].Kind);
        Assert.Equal("Correção urgente", blocks[0].Text);
    }

    [Fact]
    public void ALineUnderAListItem_GoesOnWithIt()
    {
        var blocks = Blocks("- **Pasta da turma:** escolha a turma\n  e clique em Começar.");

        var item = Assert.Single(blocks);
        Assert.Equal("Pasta da turma: escolha a turma e clique em Começar.", item.Text);
        Assert.True(item.Runs[0].Bold);
    }

    [Fact]
    public void GitHubsList_IsNewestVersionFirst_WithoutDraftsOrPreReleases()
    {
        const string json = """
            [
              { "tag_name": "v0.0.9", "draft": false, "prerelease": false, "published_at": "2026-10-12T15:24:57Z", "body": "## Novidades\n\n- Nove." },
              { "tag_name": "v0.0.71", "draft": false, "prerelease": false, "published_at": "2026-11-25T17:27:47Z", "body": "## Novidades\n\n- Setenta e um." },
              { "tag_name": "v0.0.72", "draft": true, "prerelease": false, "published_at": null, "body": "rascunho" },
              { "tag_name": "v0.0.70-teste", "draft": false, "prerelease": true, "published_at": "2026-11-24T13:50:56Z", "body": "teste" },
              { "tag_name": "v0.0.33", "draft": false, "prerelease": false, "published_at": "2026-10-29T17:18:06Z", "body": null }
            ]
            """;

        var releases = Parse(json);

        Assert.Equal(new[] { "0.0.71", "0.0.33", "0.0.9" }, releases.Select(r => r.Version.ToString()));
        Assert.Equal(new DateTimeOffset(2026, 11, 25, 17, 27, 47, TimeSpan.Zero), releases[0].Published);
        Assert.Equal("Setenta e um.", Assert.Single(releases[0].Blocks).Text);
        Assert.Empty(releases[1].Blocks);
    }

    [Fact]
    public void AnAnswerThatIsNotAList_CannotBeRead() =>
        Assert.Throws<InvalidDataException>(() => Parse("{ \"message\": \"API rate limit exceeded\" }"));

    // GitHub hands the list 100 at a time: past the 100th version, the older
    // ones are on the next page and must still be in the history.
    [Fact]
    public async Task MoreThanAHundredVersions_AreAllFetched_PageByPage()
    {
        var github = new PagedGitHub(
            Page(Enumerable.Range(4, 100).Reverse()), // 0.0.103 down to 0.0.4
            Page(new[] { 3, 2, 1 }));
        using var client = new HttpClient(github);

        var releases = await FetchAsync(client, CancellationToken.None);

        Assert.Equal(103, releases.Count);
        Assert.Equal("0.0.103", releases[0].Version.ToString());
        Assert.Equal("0.0.1", releases[^1].Version.ToString());
        Assert.Equal(new[] { "1", "2" }, github.PagesAsked);
    }

    [Fact]
    public async Task AShortFirstPage_IsTheWholeList()
    {
        var github = new PagedGitHub(Page(new[] { 2, 1 }));
        using var client = new HttpClient(github);

        var releases = await FetchAsync(client, CancellationToken.None);

        Assert.Equal(2, releases.Count);
        Assert.Equal(new[] { "1" }, github.PagesAsked);
    }

    private static string Page(IEnumerable<int> patches) =>
        "[" + string.Join(",", patches.Select(patch =>
            $$"""{ "tag_name": "v0.0.{{patch}}", "draft": false, "prerelease": false, "published_at": "2026-10-12T15:24:57Z", "body": "- Versão {{patch}}." }""")) + "]";

    // A made-up GitHub (never the network): page N of the list, an empty list past the last.
    private sealed class PagedGitHub(params string[] pages) : HttpMessageHandler
    {
        public List<string> PagesAsked { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query);
            var page = query["page"] ?? "1";
            PagesAsked.Add(page);
            var index = int.Parse(page) - 1;
            var body = index < pages.Length ? pages[index] : "[]";
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(body),
            });
        }
    }
}
