using System.IO;
using System.Net.Sockets;
using System.Security.Authentication;

namespace Midview.Master;

// "Controlar" goes through the Desk helper, which can follow the UAC prompt;
// when it can't reach the helper it controls through the Session instead
// ("modo compatível"), which can't. The yellow band under the toolbar says
// so, and now why, so the teacher knows what to do about it.
public static class HelperFallback
{
    public const string Mode = "Controle em modo compatível: não responde à tela do UAC.";

    // helperProblem: what reaching the helper failed with; null when it
    // wasn't tried or the reason isn't known.
    public static string Note(Exception? helperProblem) => helperProblem is null
        ? Mode
        : $"{Mode} O ajudante do Midview nesta máquina {Reason(helperProblem)}";

    private static string Reason(Exception ex) => ex switch
    {
        SocketException { SocketErrorCode: SocketError.ConnectionRefused } =>
            "não está rodando: reinicie o computador do aluno ou atualize o Midview dele.",
        AuthenticationException => "não reconheceu este professor: pareie a máquina de novo.",
        SocketException or OperationCanceledException or TimeoutException or IOException =>
            "não respondeu: atualize o Midview do aluno (o firewall dele pode estar bloqueando o ajudante), feche esta janela e clique em Controlar de novo.",
        _ => $"falhou ({Midview.Protocol.ErrorText.Describe(ex)}).",
    };
}
