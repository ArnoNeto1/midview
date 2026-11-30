using System.Text.RegularExpressions;

namespace Midview.Protocol;

// The website addresses in a teacher's message or a line of a chat, which
// open in the browser when clicked: the teacher sends the instructions and
// the links together instead of a message and then "Abrir site". The same
// rules on the student's PC (Session) and in the teacher's chat (Master).
public static class MessageLinks
{
    public readonly record struct Link(int Start, int Length, Uri Address);

    // "https://..." or "http://...", or "www...." without them; up to the
    // next space, minus the punctuation that ends a sentence around it.
    private static readonly Regex Candidate = new(
        @"(?:https?://|www\.)[^\s<>""]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private const string TrailingPunctuation = ".,;:!?'\"";

    public static IReadOnlyList<Link> Find(string text)
    {
        var links = new List<Link>();
        foreach (Match match in Candidate.Matches(text))
        {
            var length = TrimmedLength(match.Value);
            if (Address(match.Value[..length]) is { } address)
            {
                links.Add(new Link(match.Index, length, address));
            }
        }
        return links;
    }

    // The address a link opens: only a web page (http or https), with "www."
    // getting "https://" in front; null for anything else.
    public static Uri? Address(string link)
    {
        var text = link.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + link : link;
        return Uri.TryCreate(text, UriKind.Absolute, out var address)
               && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp)
               && address.Host.Contains('.')
            ? address
            : null;
    }

    // "(veja https://a.com/x)." ends at "x": the sentence's "." and the
    // ")" that closes a bracket opened before the link aren't part of it,
    // but the ")" of "https://pt.wikipedia.org/wiki/Sol_(estrela)" is.
    private static int TrimmedLength(string candidate)
    {
        var length = candidate.Length;
        while (length > 0)
        {
            var last = candidate[length - 1];
            if (TrailingPunctuation.Contains(last)
                || (last == ')' && Count(candidate, '(', length) < Count(candidate, ')', length)))
            {
                length--;
                continue;
            }
            break;
        }
        return length;
    }

    private static int Count(string text, char c, int length) =>
        text.AsSpan(0, length).Count(c);
}
