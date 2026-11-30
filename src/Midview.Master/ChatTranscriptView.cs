using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Midview.Protocol;

namespace Midview.Master;

// The lines of a chat on the teacher's side (ChatWindow, ClassChatWindow),
// read-only and selectable as before, with the website addresses in them as
// links (MessageLinks, the same rules as on the student's side): a student
// can send one, and the teacher opens it with a click.
public sealed class ChatTranscriptView : RichTextBox
{
    public ChatTranscriptView()
    {
        IsReadOnly = true;
        IsDocumentEnabled = true; // links clickable while read-only
        BorderThickness = new Thickness(0);
        Background = Brushes.Transparent;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Document = new FlowDocument { PagePadding = new Thickness(2, 0, 2, 0) };
        SetResourceReference(ForegroundProperty, "TextBrush");
        SetResourceReference(CaretBrushProperty, "TextBrush");
        SetResourceReference(SelectionBrushProperty, "AccentBrush");
        SetResourceReference(SelectionTextBrushProperty, "OnAccentBrush");
    }

    public void AppendLine(string line)
    {
        var paragraph = new Paragraph { Margin = new Thickness(0) };
        var at = 0;
        foreach (var link in MessageLinks.Find(line))
        {
            if (link.Start > at)
            {
                paragraph.Inlines.Add(new Run(line[at..link.Start]));
            }
            var hyperlink = new Hyperlink(new Run(line.Substring(link.Start, link.Length)))
            {
                NavigateUri = link.Address,
                TextDecorations = TextDecorations.Underline,
                ToolTip = link.Address.AbsoluteUri,
            };
            // The theme's link look (Painel.Surfaces), looked up from outside
            // this box: Windows' own RichTextBox style carries a Hyperlink
            // style of its own, which a link in the document would find first
            // and show in Windows' dark blue.
            if ((Parent as FrameworkElement)?.TryFindResource(typeof(Hyperlink)) is Style linkStyle)
            {
                hyperlink.Style = linkStyle;
            }
            hyperlink.Click += OnLinkClicked;
            paragraph.Inlines.Add(hyperlink);
            at = link.Start + link.Length;
        }
        if (at < line.Length)
        {
            paragraph.Inlines.Add(new Run(line[at..]));
        }
        Document.Blocks.Add(paragraph);
        ScrollToEnd();
    }

    // In the teacher's browser; if none opens, the transcript says so, with
    // the address to copy.
    private void OnLinkClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Hyperlink { NavigateUri: { } address })
        {
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            AppendLine($"(o navegador não abriu: {address.AbsoluteUri})");
        }
    }
}
