using System.Net.Sockets;
using System.Security.Authentication;
using Midview.Master;
using Xunit;

public class HelperFallbackTests
{
    // Without a reason the yellow band only said "modo compatível", and the
    // teacher had no way to know what to do about it.
    [Fact]
    public void NoReason_SaysOnlyTheMode() =>
        Assert.Equal("Controle em modo compatível: não responde à tela do UAC.", HelperFallback.Note(null));

    [Fact]
    public void NoAnswer_PointsAtTheFirewallOrAnOldMidview()
    {
        var note = HelperFallback.Note(new SocketException((int)SocketError.TimedOut));

        Assert.StartsWith("Controle em modo compatível: não responde à tela do UAC.", note);
        Assert.Contains("não respondeu", note);
        Assert.Contains("atualize", note);
        // The window it says this in no longer retries the helper at each
        // "Controlar" (ViewControlWindow.OnControlClicked): a new one does.
        Assert.Contains("feche esta janela e clique em Controlar de novo", note);
    }

    [Fact]
    public void Refused_SaysTheHelperIsNotRunning() =>
        Assert.Contains("não está rodando", HelperFallback.Note(new SocketException((int)SocketError.ConnectionRefused)));

    [Fact]
    public void ACertificateRefused_SaysItDoesntKnowThisTeacher() =>
        Assert.Contains("não reconheceu este professor", HelperFallback.Note(new AuthenticationException("no")));
}
