using System.Drawing;
using System.Windows.Forms;
using Midview.Protocol;

namespace Midview.Session;

// Session has no UI thread of its own (it's a console app), so each message
// gets a short-lived STA thread running its own message loop until the
// student closes the window. Several messages can be open at once.
public sealed class WinFormsMessageDisplay : IMessageDisplay
{
    private static readonly TimeSpan LockCheck = TimeSpan.FromMilliseconds(300);

    private readonly ScreenLockState _lockState;
    private readonly IWebsiteOpener _websiteOpener;

    // Raised by CloseAll: a message asked for before then never shows, even
    // one still waiting for the lock screen to go.
    private int _closedTimes;

    public WinFormsMessageDisplay(ScreenLockState? lockState = null, IWebsiteOpener? websiteOpener = null)
    {
        _lockState = lockState ?? ScreenLockState.Default;
        _websiteOpener = websiteOpener ?? new WindowsWebsiteOpener();
    }

    public void CloseAll()
    {
        Interlocked.Increment(ref _closedTimes);
        TeacherMessageForm.CloseAllOpen();
    }

    public void Show(string text)
    {
        var asked = Volatile.Read(ref _closedTimes);
        bool Closed() => Volatile.Read(ref _closedTimes) != asked;
        var thread = new Thread(() =>
        {
            // Under the lock screen it would only be hidden: it waits, and
            // shows once the teacher unlocks.
            while (_lockState.IsLocked && !Closed())
            {
                Thread.Sleep(LockCheck);
            }
            if (!Closed())
            {
                Application.Run(new TeacherMessageForm(text, _lockState, Closed, _websiteOpener));
            }
        })
        {
            IsBackground = true,
            Name = "Teacher message",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    // Meant to be noticed: dark red, the message in big bold white letters,
    // and no X: the student closes it with "OK, ENTENDI" (or Enter). It
    // stays over everything and keeps the focus until then, checked every
    // second -- except under the lock screen, which covers it until it's
    // gone. With several open, the newest does that. Its website addresses
    // are links: one clicked opens in the student's browser, and from then
    // on the message stays open behind it instead of in front, for the next
    // link (the taskbar brings it back), until "OK, ENTENDI".
    private sealed class TeacherMessageForm : Form
    {
        private const string FontName = "Segoe UI";
        private static readonly Color Background = Color.DarkRed;
        private static readonly Color HeaderInk = Color.FromArgb(255, 205, 205);
        private static readonly Color LinkInk = Color.FromArgb(255, 226, 120);
        private static readonly Color OpenedLinkInk = Color.FromArgb(255, 190, 160);

        // The messages on screen, oldest first.
        private static readonly List<TeacherMessageForm> Open = new();

        private readonly string _text;
        private readonly Panel _messageArea;
        private readonly ScreenLockState _lockState;
        private readonly IWebsiteOpener _websiteOpener;
        private readonly System.Windows.Forms.Timer _keepInFront = new() { Interval = 1000 };

        // A link was clicked: the site goes in front, so the message no
        // longer forces its way back over it.
        private bool _behindTheSite;

        // Every message on screen, each closed on its own thread.
        public static void CloseAllOpen()
        {
            List<TeacherMessageForm> open;
            lock (Open)
            {
                open = Open.ToList();
            }
            foreach (var form in open)
            {
                try
                {
                    form.BeginInvoke(form.Close);
                }
                catch (InvalidOperationException)
                {
                    // Closed meanwhile.
                }
            }
        }

        // closed: CloseAll came after this message was asked for (it may
        // have been on its way to the screen meanwhile).
        public TeacherMessageForm(string text, ScreenLockState lockState, Func<bool> closed, IWebsiteOpener websiteOpener)
        {
            _lockState = lockState;
            _websiteOpener = websiteOpener;
            // One "\n" per line break: the links below are placed by
            // character, and a "\r\n" would count as one there, moving every
            // link after it a character over. The teacher's text may come
            // with either kind.
            _text = text.Replace("\r\n", "\n").Replace('\r', '\n');

            // No caption text and no control box: no title bar and no X.
            Text = string.Empty;
            AccessibleName = TeacherMessageLayout.Header;
            ControlBox = false;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            SessionIcon.ApplyTo(this);
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Background;
            ClientSize = new Size(800, 400);
            Padding = new Padding(24, 16, 24, 20);

            var header = new Label
            {
                Text = TeacherMessageLayout.Header,
                Dock = DockStyle.Top,
                Height = 36,
                Font = new Font(FontName, 12f),
                ForeColor = HeaderInk,
                TextAlign = ContentAlignment.MiddleCenter,
            };

            // Closed by hand: a button's DialogResult only closes a form shown
            // with ShowDialog, and this one runs modeless (Application.Run).
            var ok = new Button
            {
                Text = TeacherMessageLayout.OkButton,
                Size = new Size(250, 64),
                Font = new Font(FontName, 14f, FontStyle.Bold),
                BackColor = Color.White,
                ForeColor = Background,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
            };
            ok.FlatAppearance.BorderSize = 0;
            ok.Click += (_, _) => Close();
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 84 };
            bottom.Controls.Add(ok);
            bottom.Layout += (_, _) =>
                ok.Location = new Point((bottom.ClientSize.Width - ok.Width) / 2, bottom.ClientSize.Height - ok.Height);

            _messageArea = new Panel { Dock = DockStyle.Fill };

            Controls.Add(header);
            Controls.Add(bottom);
            Controls.Add(_messageArea);
            _messageArea.BringToFront(); // docked last, so it fills what the header and the button leave
            AcceptButton = ok;
            Shown += (_, _) =>
            {
                lock (Open)
                {
                    Open.Add(this);
                }
                // CloseAll ran while it was opening, before it was in Open.
                if (closed())
                {
                    BeginInvoke(Close);
                    return;
                }
                KeepInFront();
                ok.Focus();
                _keepInFront.Tick += (_, _) => KeepInFront();
                _keepInFront.Start();
            };
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _keepInFront.Dispose();
            lock (Open)
            {
                Open.Remove(this);
            }
            base.OnFormClosed(e);
        }

        private void KeepInFront()
        {
            if (_lockState.IsLocked || _behindTheSite)
            {
                return;
            }
            lock (Open)
            {
                if (Open.Count == 0 || Open[^1] != this)
                {
                    return;
                }
            }
            KeepOnTop.ComeToFront(this);
        }

        // The message goes in once the window has its real size on this
        // screen (scaled for its DPI), so the font can be fitted to it.
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            var box = _messageArea.ClientSize;
            var fitted = TeacherMessageLayout.FitFontSize(box, points =>
            {
                using var font = new Font(FontName, points, FontStyle.Bold);
                return TextRenderer.MeasureText(_text, font, new Size(box.Width, int.MaxValue), TextFormatFlags.WordBreak);
            });

            if (fitted is { } size)
            {
                var message = MessageText(size);
                message.Dock = DockStyle.Fill;
                message.TextAlign = ContentAlignment.MiddleCenter;
                _messageArea.Controls.Add(message);
                return;
            }

            // Too long even at the smallest size: it scrolls (the wheel over
            // the text scrolls the area it's in).
            var scrolling = MessageText(TeacherMessageLayout.MinFontSize);
            scrolling.AutoSize = true;
            scrolling.MaximumSize = new Size(box.Width - SystemInformation.VerticalScrollBarWidth, 0);
            _messageArea.AutoScroll = true;
            _messageArea.Controls.Add(scrolling);
        }

        // The message in white, its website addresses as links.
        private LinkLabel MessageText(float points)
        {
            var message = new LinkLabel
            {
                Text = _text,
                Font = new Font(FontName, points, FontStyle.Bold),
                ForeColor = Color.White,
                LinkColor = LinkInk,
                ActiveLinkColor = Color.White,
                VisitedLinkColor = OpenedLinkInk,
                LinkBehavior = LinkBehavior.AlwaysUnderline,
                UseMnemonic = false, // so "&" shows as typed
                TabStop = false, // Enter stays "OK, ENTENDI"
            };
            // A LinkLabel starts with all its text as one link.
            message.Links.Clear();
            foreach (var link in MessageLinks.Find(_text))
            {
                message.Links.Add(link.Start, link.Length, link.Address);
            }
            message.LinkClicked += (_, e) =>
            {
                if (e.Link?.LinkData is not Uri address)
                {
                    return;
                }
                e.Link.Visited = true;
                _behindTheSite = true;
                TopMost = false;
                // Windows can take a while to start the browser; the message
                // keeps answering meanwhile. No browser to open it with:
                // nothing to do but leave the message as it is.
                Task.Run(() =>
                {
                    try
                    {
                        _websiteOpener.Open(address);
                    }
                    catch (Exception)
                    {
                    }
                });
            };
            return message;
        }
    }
}
