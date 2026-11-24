using System.IO;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using AutomationPlatform.Contracts;
using AutomationPlatform.Host.Desktop.Composition;
using AutomationPlatform.Host.Desktop.Guided;
using AutomationPlatform.Host.Desktop.Rendering;

namespace AutomationPlatform.Host.Desktop;

/// <summary>
/// Janela do assistente: o usuário não digita, só escolhe botões. Ao abrir, ela NÃO inicia nada: só mostra a
/// saudação e a opção. Quem conduz o fluxo é o <see cref="GuidedPresenter"/>; quem desenha é o
/// <see cref="WpfGuidedScreen"/>. Sem regra de negócio aqui.
/// <para>Com um atendimento aberto, o X esconde a janela (ícone na área de notificação) em vez de encerrar: fechar
/// sem querer não perde o atendimento. Ele só acaba pela resposta do usuário ou por inatividade.</para>
/// </summary>
public partial class MainWindow : Window
{
    public const string Sending = "Os detalhes deste atendimento serão enviados ao suporte.";
    public const string Sent = "Os detalhes deste atendimento foram enviados ao suporte.";

    private readonly CancellationTokenSource _closing = new();
    private readonly ChatView _view;
    private readonly TrayIcon _tray;
    private readonly HashSet<Guid> _delivered = [];
    private readonly Dictionary<Guid, TextBlock> _deliveryNotes = [];
    private bool _inService;
    private bool _exitAllowed;

    public MainWindow()
    {
        InitializeComponent();
        _view = new ChatView(Scroll, ChatPanel, AppComposition.Pacing, _closing.Token);
        _tray = new TrayIcon(BringBack);
        SourceInitialized += (_, _) => DarkTitleBar.Apply(this);

        // Cada mancha passeia num laço próprio, com duração diferente: elas se cruzam e as cores se misturam.
        Motion.Wander(AuraBlue, [new(0, 0), new(220, 120), new(120, 320), new(-60, 160)], TimeSpan.FromSeconds(12), 1.25);
        Motion.Wander(AuraPurple, [new(0, 0), new(-240, -100), new(-120, -300), new(60, -160)], TimeSpan.FromSeconds(14), 1.2);
        Motion.Wander(AuraPink, [new(0, 0), new(-200, 160), new(40, 280), new(180, 80)], TimeSpan.FromSeconds(10), 1.3);
        Motion.Wander(AuraMix, [new(0, 0), new(160, -140), new(-140, -60), new(-80, 140)], TimeSpan.FromSeconds(9), 1.2);

        if (AppComposition.DemoName is { } demo)
        {
            Title += " (DEMONSTRAÇÃO)";
            DemoBadge.Visibility = Visibility.Visible;
            _view.AddBubble(fromComputer: true, out var warning);
            warning.Text = $"⚠ MODO DEMONSTRAÇÃO: os dados abaixo são FALSOS (cenário \"{demo}\"). Nada do seu computador é lido.";
            warning.FontWeight = FontWeights.SemiBold;
        }
        _view.AddBubble(fromComputer: true, out var greeting);
        greeting.Text = "Olá! Vou investigar o que está acontecendo com a sua impressora.";

        // A caixa de saída é esvaziada ao abrir e de tempos em tempos (o que ficou para trás por falta de conexão).
        if (AppComposition.Outbox is { } outbox)
        {
            outbox.Sender.Delivered += OnDelivered;
            _ = outbox.Sender.RunPeriodicallyAsync(AppComposition.RetryEvery, _closing.Token);
        }

        Closing += OnClosing;
        Closed += (_, _) => _tray.Dispose();
    }

    /// <summary>Traz a janela de volta (clique no ícone, ou o programa aberto de novo pelo atalho).</summary>
    public void BringBack()
    {
        _tray.Hide();
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>O Windows está desligando ou encerrando a sessão: a janela pode fechar mesmo com atendimento aberto.</summary>
    public void AllowExit() => _exitAllowed = true;

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_inService && !_exitAllowed)
        {
            // O atendimento continua: o rascunho já está salvo e a pergunta segue esperando.
            e.Cancel = true;
            Hide();
            _tray.Show();
            return;
        }
        _closing.Cancel();
    }

    private void OnNotPrintingClick(object sender, RoutedEventArgs e) => _ = StartAsync();

    private async Task StartAsync()
    {
        NotPrintingButton.IsEnabled = false;
        _inService = true;
        _view.AddBubble(fromComputer: false, out var choice);
        choice.Text = "Impressora não imprime";

        try
        {
            // Dá um instante para a escolha "ser lida" antes de o computador começar a digitar.
            await _view.WaitAsync(_view.Pacing.AfterUserMessage);
            var presenter = new GuidedPresenter(_view.Pacing, AppComposition.ReportSink, AppComposition.Config.InactivityLimit)
            {
                Drafts = AppComposition.Outbox is { } outbox ? partial => SaveDraft(outbox, partial) : null
            };
            var report = await presenter.RunAsync(AppComposition.CreateGuidedFlow, new WpfGuidedScreen(_view, BoardHost), _closing.Token);
            ShowDelivery(report);
        }
        catch (OperationCanceledException) { /* o programa está fechando de verdade */ }
        finally
        {
            _inService = false;
            NotPrintingButton.IsEnabled = true;
        }

        // Terminou (por inatividade) com a janela escondida: tenta entregar e encerra, sem deixar processo invisível.
        if (!IsVisible && !_closing.IsCancellationRequested) await FinishHiddenAsync();
    }

    private static void SaveDraft(Reporting.OutboxReportSink outbox, DiagnosticReport partial)
    {
        // O rascunho é proteção extra: se o disco recusar, o atendimento continua normalmente.
        try { outbox.SaveDraft(partial); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>A tela diz a verdade sobre o envio: "serão enviados" até o servidor confirmar, depois "foram enviados".</summary>
    private void ShowDelivery(DiagnosticReport report)
    {
        if (AppComposition.Outbox is null || report.ReportId is not { } id) return;
        _view.AddBubble(fromComputer: true, out var note);
        note.Text = _delivered.Contains(id) ? Sent : Sending;
        note.Foreground = Theme.TextMuted;
        _deliveryNotes[id] = note;
    }

    private void OnDelivered(Guid reportId) => Dispatcher.BeginInvoke(() =>
    {
        _delivered.Add(reportId);
        if (_deliveryNotes.Remove(reportId, out var note)) note.Text = Sent;
    });

    private async Task FinishHiddenAsync()
    {
        _tray.Hide();
        if (AppComposition.Outbox is { } outbox)
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try { await outbox.Sender.SendPendingAsync(limit.Token); }
            catch (OperationCanceledException) { /* fica na caixa de saída para a próxima abertura */ }
        }
        _exitAllowed = true;
        Close();
    }
}
