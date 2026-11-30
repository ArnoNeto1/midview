using System.Drawing;
using System.Windows.Forms;
using Midview.Protocol;

namespace Midview.Session;

// Where each line of a chat begins in the transcript and which of its
// characters are website addresses (MessageLinks: the rules of the teacher's
// message). One character per line break, as the transcript's RichEdit counts
// them, so a line with a "\r\n" in it is given with "\n" only.
public sealed class ChatTranscriptLinks
{
    private readonly List<ChatLink> _links = new();

    public sealed class ChatLink(int start, string text, Uri address)
    {
        public int Start { get; } = start;
        public string Text { get; } = text;
        public Uri Address { get; } = address;
        public int Length => Text.Length;
        public bool Opened { get; set; }
    }

    // Characters in the transcript so far.
    public int Length { get; private set; }

    // The line as it goes in (after a line break when it isn't the first),
    // its start, and its links, placed in the whole transcript.
    public (string Text, int Start, IReadOnlyList<ChatLink> Links) Add(string line)
    {
        var text = line.Replace("\r\n", "\n").Replace('\r', '\n');
        if (Length > 0)
        {
            text = "\n" + text;
        }
        var start = Length + (Length > 0 ? 1 : 0);
        var links = MessageLinks.Find(text)
            .Select(link => new ChatLink(Length + link.Start, text.Substring(link.Start, link.Length), link.Address))
            .ToList();
        _links.AddRange(links);
        Length += text.Length;
        return (text, start, links);
    }

    // The link a character of the transcript belongs to, if any.
    public ChatLink? At(int index) =>
        _links.FirstOrDefault(link => index >= link.Start && index < link.Start + link.Length);
}

// The lines of the chat with the teacher, read-only and selectable as before,
// with the website addresses in them as links: one clicked raises
// WebsiteClicked with its address, and shows from then on in another color.
public sealed class ChatTranscript : RichTextBox
{
    private static readonly Color LinkInk = Color.FromArgb(0, 95, 184);
    private static readonly Color OpenedLinkInk = Color.FromArgb(118, 52, 150);

    private readonly ChatTranscriptLinks _links = new();
    private Font? _linkFont;

    public event Action<Uri>? WebsiteClicked;

    public ChatTranscript()
    {
        ReadOnly = true;
        DetectUrls = false; // only MessageLinks' addresses, never file: or the like
        ScrollBars = RichTextBoxScrollBars.Vertical;
        BackColor = SystemColors.Window;
        TabStop = false;
    }

    public void AppendLine(string line)
    {
        var end = _links.Length;
        var (text, _, links) = _links.Add(line);
        // Plain text from the end on: what is added after a link at the end
        // of a line would otherwise take the link's color.
        Select(end, 0);
        SelectionFont = Font;
        SelectionColor = ForeColor;
        SelectedText = text;
        foreach (var link in links)
        {
            Tint(link, LinkInk);
        }
        Select(_links.Length, 0);
        ScrollToCaret();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        _linkFont?.Dispose();
        _linkFont = null; // made again from the new font
    }

    private void Tint(ChatTranscriptLinks.ChatLink link, Color ink)
    {
        Select(link.Start, link.Length);
        SelectionFont = _linkFont ??= new Font(Font, FontStyle.Underline);
        SelectionColor = ink;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var cursor = LinkAt(e.Location) is null ? Cursors.IBeam : Cursors.Hand;
        if (Cursor != cursor)
        {
            Cursor = cursor;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        // A drag that selected text is not a click on a link.
        if (e.Button != MouseButtons.Left || SelectionLength > 0 || LinkAt(e.Location) is not { } link)
        {
            return;
        }
        if (!link.Opened)
        {
            link.Opened = true;
            var caret = SelectionStart;
            Tint(link, OpenedLinkInk);
            Select(caret, 0);
        }
        WebsiteClicked?.Invoke(link.Address);
    }

    // The link under the mouse: only one whose character the point is on, not
    // the blank past a line's end (where the nearest character is the line's
    // last). The nearest boundary RichEdit gives is the character's, or, on
    // its right half, the next one's: both are checked.
    private ChatTranscriptLinks.ChatLink? LinkAt(Point point)
    {
        var nearest = GetCharIndexFromPosition(point);
        foreach (var index in new[] { nearest, nearest - 1 })
        {
            if (index >= 0 && _links.At(index) is { } link && IsOn(point, index, link))
            {
                return link;
            }
        }
        return null;
    }

    private bool IsOn(Point point, int index, ChatTranscriptLinks.ChatLink link)
    {
        var left = GetPositionFromCharIndex(index);
        var next = GetPositionFromCharIndex(index + 1);
        var font = _linkFont ?? Font;
        var right = index + 1 < link.Start + link.Length && next.Y == left.Y
            ? next.X
            : left.X + TextRenderer.MeasureText(link.Text[index - link.Start].ToString(), font,
                Size.Empty, TextFormatFlags.NoPadding).Width;
        return point.X >= left.X && point.X < right && point.Y >= left.Y && point.Y < left.Y + font.Height;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _linkFont?.Dispose();
        }
        base.Dispose(disposing);
    }
}
