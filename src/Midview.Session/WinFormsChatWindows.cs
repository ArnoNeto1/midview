using System.Drawing;
using System.Windows.Forms;
using Midview.Protocol;

namespace Midview.Session;

// The student's side of a private chat: one window per conversation, on its
// own STA thread (Session is a console app with no UI thread of its own).
// Website addresses in it are links (ChatTranscript), opened in the
// student's browser.
public sealed class WinFormsChatWindows : IChatWindows
{
    // How long the window stays once the teacher has ended the conversation,
    // for the last lines to be read; then it closes by itself.
    public static readonly TimeSpan EndedLinger = TimeSpan.FromSeconds(30);

    public const string EndedLine = "— O professor encerrou a conversa —";
    public const string ClosingLine = "Esta janela fecha sozinha em 30 segundos.";

    private readonly IWebsiteOpener _websiteOpener;

    public WinFormsChatWindows(IWebsiteOpener? websiteOpener = null)
    {
        _websiteOpener = websiteOpener ?? new WindowsWebsiteOpener();
    }

    public IChatWindow Open(Func<string, bool> sendToTeacher)
    {
        ChatForm? form = null;
        // Not disposed: HandleCreated fires again if Windows ever recreates
        // the handle, and Set on a disposed event would crash that thread.
        var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            form = new ChatForm(sendToTeacher, _websiteOpener);
            form.HandleCreated += (_, _) => ready.Set();
            Application.Run(form);
        })
        {
            IsBackground = true,
            Name = "Chat with the teacher",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        // The form can only be called into (BeginInvoke) once its handle exists.
        if (!ready.Wait(TimeSpan.FromSeconds(10)) || form is null)
        {
            throw new InvalidOperationException("The chat window didn't open");
        }
        return form;
    }

    private sealed class ChatForm : Form, IChatWindow
    {
        private readonly Func<string, bool> _sendToTeacher;
        private readonly IWebsiteOpener _websiteOpener;
        private readonly ChatTranscript _transcript;
        private readonly TextBox _input;
        private readonly Button _send;
        private readonly System.Windows.Forms.Timer _closeLater = new() { Interval = (int)EndedLinger.TotalMilliseconds };
        private bool _conversationEnded;

        public ChatForm(Func<string, bool> sendToTeacher, IWebsiteOpener websiteOpener)
        {
            _sendToTeacher = sendToTeacher;
            _websiteOpener = websiteOpener;
            Text = "Conversa com o professor";
            SessionIcon.ApplyTo(this);
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(460, 380);
            var font = new Font(SystemFonts.MessageBoxFont?.FontFamily ?? FontFamily.GenericSansSerif, 11f);

            _transcript = new ChatTranscript
            {
                Dock = DockStyle.Fill,
                Font = font,
            };
            _transcript.WebsiteClicked += OpenWebsite;
            _input = new TextBox { Dock = DockStyle.Fill, MaxLength = TextMessage.MaxLength, Font = font };
            _send = new Button { Text = "Enviar", Dock = DockStyle.Right, Width = 90 };
            var inputRow = new Panel { Dock = DockStyle.Bottom, Height = 34, Padding = new Padding(0, 4, 0, 0) };

            inputRow.Controls.Add(_send);
            inputRow.Controls.Add(_input);
            _input.BringToFront(); // fills whatever the Send button leaves
            Controls.Add(inputRow);
            Controls.Add(_transcript);
            _transcript.BringToFront();

            AcceptButton = _send; // Enter sends
            _send.Click += (_, _) => SendInput();
            Shown += (_, _) => _input.Focus();
            _closeLater.Tick += (_, _) => Close();

            // While the conversation is on, closing only hides the window;
            // the teacher's next line brings it back.
            FormClosing += (_, e) =>
            {
                if (!_conversationEnded && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    Hide();
                }
            };
        }

        public void ShowTeacherMessage(string text) => RunOnUiThread(() =>
        {
            Append($"Professor: {text}");
            TopMost = true; // in front again, also over a site opened from a link
            if (!Visible)
            {
                Show();
            }
            Activate();
        });

        // The last lines stay EndedLinger to be read, then the window goes
        // by itself; the student can close it before that.
        public void ShowConversationEnded() => RunOnUiThread(() =>
        {
            if (_conversationEnded)
            {
                return;
            }
            _conversationEnded = true;
            if (!Visible)
            {
                Close(); // hidden and over: nothing left to show
                return;
            }
            Append(EndedLine);
            Append(ClosingLine);
            _input.Enabled = false;
            _send.Enabled = false;
            _closeLater.Start();
        });

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _closeLater.Dispose();
            base.OnFormClosed(e);
        }

        // In the student's browser, which goes in front: the chat stops being
        // always on top until the teacher's next line. Windows can take a
        // while to start the browser, and the chat keeps answering meanwhile;
        // with no browser to open it, nothing to do.
        private void OpenWebsite(Uri address)
        {
            TopMost = false;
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
        }

        private void SendInput()
        {
            var text = _input.Text.Trim();
            if (text.Length == 0 || _conversationEnded)
            {
                return;
            }

            _input.Clear();
            Append($"Você: {text}");
            // The network write happens off the UI thread.
            Task.Run(() => _sendToTeacher(text)).ContinueWith(sent =>
            {
                if (sent.IsFaulted || !sent.Result)
                {
                    RunOnUiThread(() => Append("(não enviada: a conversa caiu)"));
                }
            }, TaskScheduler.Default);
        }

        private void Append(string line) => _transcript.AppendLine(line);

        // Calls arrive from the connection's thread; the window may already
        // be gone (closed after the conversation ended), which is fine.
        private void RunOnUiThread(Action action)
        {
            try
            {
                BeginInvoke(action);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
            {
            }
        }
    }
}
