using System.IO;
using System.Drawing;
using Forms = System.Windows.Forms;

namespace AutomationPlatform.Host.Desktop.Rendering;

/// <summary>
/// O ícone na área de notificação (a "setinha" ao lado do relógio) enquanto a janela está escondida com um
/// atendimento aberto. Clicar no ícone ou no aviso traz a janela de volta. Só desenha; quem decide é a janela.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    public const string BalloonTitle = "Automaxion";
    public const string BalloonText = "Seu atendimento continua aberto. Clique aqui para voltar.";

    private readonly Forms.NotifyIcon _icon;

    public TrayIcon(Action open)
    {
        _icon = new Forms.NotifyIcon
        {
            Text = "Automaxion: atendimento aberto",
            Icon = AppIcon(),
            Visible = false
        };
        _icon.MouseClick += (_, _) => open();
        _icon.BalloonTipClicked += (_, _) => open();
    }

    public void Show()
    {
        _icon.Visible = true;
        _icon.ShowBalloonTip(5000, BalloonTitle, BalloonText, Forms.ToolTipIcon.Info);
    }

    public void Hide() => _icon.Visible = false;

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }

    /// <summary>
    /// O símbolo sem fundo (o mesmo da barra de tarefas), no tamanho dos ícones pequenos deste Windows; se não der para ler, o
    /// ícone do exe e, por último, o ícone padrão de aplicativo do Windows.
    /// </summary>
    private static Icon AppIcon()
    {
        try
        {
            if (System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/automaxion-janela.ico")) is { } resource)
                using (var stream = resource.Stream)
                    return new Icon(stream, Forms.SystemInformation.SmallIconSize);
            if (Environment.ProcessPath is { } exe && Icon.ExtractAssociatedIcon(exe) is { } icon) return icon;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException) { }
        return SystemIcons.Application;
    }
}
