using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Midview.Master;

// "Sobre o Midview" (AboutWindow): the versions published on GitHub and what
// each one brought, read from the notes written for the teachers on each
// release, so the history in the program is the one on GitHub and on the site.
// The notes are a little Markdown: headings (##), lists (- and 1.), quotes
// (>), **bold**, `code` and [links](...); only what a teacher reads is kept,
// and how to update to that version ("Como atualizar") is left out, since the
// window has its own buttons for that.
public static class ReleaseNotes
{
    public const string ReleasesUrl = "https://api.github.com/repos/ArnoNeto1/midview/releases?per_page=100";
    public const string SiteUrl = "https://arnoneto1.github.io/midview/";
    public const string LatestSetupUrl = "https://github.com/ArnoNeto1/midview/releases/latest/download/" + TeacherUpdate.SetupAssetName;

    public enum BlockKind
    {
        Heading,
        Paragraph,
        Bullet,
        Numbered,
    }

    public sealed record Run(string Text, bool Bold);

    // Marker: "1." of a numbered line; empty otherwise.
    public sealed record Block(BlockKind Kind, string Marker, IReadOnlyList<Run> Runs)
    {
        public string Text => string.Concat(Runs.Select(run => run.Text));
    }

    public sealed record Release(Version Version, DateTimeOffset? Published, IReadOnlyList<Block> Blocks);

    // Sections of no use in the program: the window updates by itself.
    private static readonly string[] LeftOutSections = { "como atualizar" };

    // Headings that only say "here is what's new": the version's title says it.
    private static readonly string[] PlainHeadings = { "novidades", "novidade", "o que mudou" };

    private static readonly Regex NumberedLine = new(@"^(\d+)[.)]\s+(.*)$", RegexOptions.CultureInvariant);
    private static readonly Regex Link = new(@"\[([^\]]+)\]\([^)]*\)", RegexOptions.CultureInvariant);

    // GitHub hands the list 100 at a time (per_page in ReleasesUrl, its most);
    // the older versions are on the next pages. Ten pages at most, a thousand
    // versions, so a wrong answer can't keep it asking.
    private const int PageSize = 100;
    private const int MostPages = 10;

    // Newest first. HttpRequestException for the network,
    // InvalidDataException for an answer that can't be read.
    public static async Task<IReadOnlyList<Release>> FetchAsync(HttpClient client, CancellationToken cancellation)
    {
        var releases = new List<Release>();
        for (var page = 1; page <= MostPages; page++)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get, string.Create(CultureInfo.InvariantCulture, $"{ReleasesUrl}&page={page}"));
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await client.SendAsync(request, cancellation);
            response.EnsureSuccessStatusCode();
            releases.AddRange(ParsePage(await response.Content.ReadAsStringAsync(cancellation), out var listed));
            if (listed < PageSize)
            {
                break; // the last page
            }
        }
        return releases.OrderByDescending(release => release.Version).ToList();
    }

    // GitHub's list of releases, newest version first: drafts, pre-releases
    // and tags that aren't a version are left out.
    public static IReadOnlyList<Release> Parse(string json) =>
        ParsePage(json, out _).OrderByDescending(release => release.Version).ToList();

    // One page of the list, in GitHub's order. listed: how many releases the
    // page had, the left-out ones too, which says whether another page follows.
    private static List<Release> ParsePage(string json, out int listed)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var releases = new List<Release>();
            listed = 0;
            foreach (var release in document.RootElement.EnumerateArray())
            {
                listed++;
                if (Flag(release, "draft") || Flag(release, "prerelease")
                    || ParseVersion(Text(release, "tag_name")) is not { } version)
                {
                    continue;
                }
                var published = DateTimeOffset.TryParse(Text(release, "published_at"), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var at) ? at : (DateTimeOffset?)null;
                releases.Add(new Release(version, published, Blocks(Text(release, "body") ?? string.Empty)));
            }
            return releases;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException("a resposta do GitHub não pôde ser lida", ex);
        }
    }

    // A release's notes as the window shows them.
    public static IReadOnlyList<Block> Blocks(string markdown)
    {
        var blocks = new List<Block>();
        var paragraph = new StringBuilder();
        var leftOut = false;

        void EndParagraph()
        {
            if (paragraph.Length > 0)
            {
                blocks.Add(new Block(BlockKind.Paragraph, string.Empty, Runs(paragraph.ToString())));
                paragraph.Clear();
            }
        }

        foreach (var raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('#'))
            {
                EndParagraph();
                var heading = line.TrimStart('#').Trim();
                leftOut = LeftOutSections.Any(section => heading.StartsWith(section, StringComparison.OrdinalIgnoreCase));
                if (!leftOut && heading.Length > 0
                    && !PlainHeadings.Any(plain => string.Equals(heading, plain, StringComparison.OrdinalIgnoreCase)))
                {
                    blocks.Add(new Block(BlockKind.Heading, string.Empty, Runs(heading)));
                }
                continue;
            }
            if (leftOut)
            {
                continue;
            }
            if (line.Length == 0)
            {
                EndParagraph();
                continue;
            }
            if (line.StartsWith('>'))
            {
                line = line.TrimStart('>').Trim();
                if (line.Length == 0)
                {
                    continue;
                }
            }
            if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
            {
                EndParagraph();
                blocks.Add(new Block(BlockKind.Bullet, string.Empty, Runs(line[2..].Trim())));
                continue;
            }
            if (NumberedLine.Match(line) is { Success: true } numbered)
            {
                EndParagraph();
                blocks.Add(new Block(BlockKind.Numbered, numbered.Groups[1].Value + ".", Runs(numbered.Groups[2].Value.Trim())));
                continue;
            }
            // A line under a list item, without a blank line between, goes on with it.
            if (paragraph.Length == 0 && blocks.Count > 0 && blocks[^1].Kind is BlockKind.Bullet or BlockKind.Numbered
                && raw.StartsWith(' '))
            {
                var item = blocks[^1];
                blocks[^1] = item with { Runs = Runs(Markdownless(item) + " " + line) };
                continue;
            }
            if (paragraph.Length > 0)
            {
                paragraph.Append(' ');
            }
            paragraph.Append(line);
        }
        EndParagraph();
        return blocks;
    }

    // "**negrito**" as bold runs; `code` and [links](...) as their text.
    public static IReadOnlyList<Run> Runs(string text)
    {
        text = Link.Replace(text, "$1").Replace("`", string.Empty, StringComparison.Ordinal);
        var runs = new List<Run>();
        var parts = text.Split("**");
        for (var i = 0; i < parts.Length; i++)
        {
            // An unclosed "**" stays as written.
            var bold = i % 2 == 1 && i < parts.Length - 1;
            var part = i % 2 == 1 && !bold ? "**" + parts[i] : parts[i];
            if (part.Length > 0)
            {
                runs.Add(new Run(part, bold));
            }
        }
        return runs;
    }

    // A block's text with its bold marks back, to join a line onto it.
    private static string Markdownless(Block block) =>
        string.Concat(block.Runs.Select(run => run.Bold ? "**" + run.Text + "**" : run.Text));

    private static bool Flag(JsonElement release, string name) =>
        release.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static string? Text(JsonElement release, string name) =>
        release.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // "v0.0.71" or "0.0.71"; null for anything else.
    private static Version? ParseVersion(string? tag) =>
        tag is not null && Version.TryParse(tag.Trim().TrimStart('v', 'V'), out var version) && version.Build >= 0 ? version : null;
}
