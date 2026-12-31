using System.IO;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing.Sharing;
using AutomationPlatform.Host.Desktop.Composition;
using AutomationPlatform.Host.Desktop.Guided;
using AutomationPlatform.Host.Desktop.Rendering;

namespace AutomationPlatform.Host.Desktop;

/// <summary>
/// Janela do assistente: o usuário não digita, só escolhe botões. Ao abrir, ela NÃO inicia nada: mostra as
/// boas-vindas; "Começar" leva à escolha da ajuda, e só o cartão escolhido começa o atendimento.
/// Quem conduz o fluxo é o <see cref="GuidedPresenter"/>; quem desenha é o <see cref="WpfGuidedScreen"/>.
/// Sem regra de negócio aqui.
/// <para>Com um atendimento aberto, o X esconde a janela (ícone na área de notificação) em vez de encerrar: fechar
/// sem querer não perde o atendimento. Ele só acaba pela resposta do usuário ou por inatividade.</para>
/// </summary>
public partial class MainWindow : Window
{
    public const string Sending = "Os detalhes deste atendimento serão enviados ao suporte.";
    public const string Sent = "Os detalhes deste atendimento foram enviados ao suporte.";
    public const string NotSaved = "Não consegui guardar os detalhes deste atendimento neste computador.";

    public static string SavedLocally(string path) => $"Os detalhes deste atendimento ficaram guardados neste computador: {path}";

    private readonly CancellationTokenSource _closing = new();
    private readonly ChatView _view;
    private readonly TrayIcon _tray;
    private readonly HashSet<Guid> _delivered = [];
    private readonly Dictionary<Guid, TextBlock> _deliveryNotes = [];
    private bool _inService;
    private bool _exitAllowed;

    /// <summary>
    /// Uma opção da tela "Com o que eu posso ajudar?": uma linha da lista, e o que acontece ao escolhê-la.
    /// Sem <c>Start</c> e sem <c>Children</c> = ainda não existe: a linha aparece apagada, com o selo "Em breve", e não leva a nada.
    /// Com <c>Children</c>, o clique abre um submenu com essas opções.
    /// </summary>
    /// <param name="Section">O grupo da lista em que a linha entra (o título pequeno acima da caixa); linhas seguidas do mesmo grupo
    /// ficam na mesma caixa.</param>
    /// <param name="Tile">A cor do quadradinho do ícone (um tom do tema).</param>
    private sealed record HelpOption(
        string AutomationId, string Glyph, string Title, string Description, Func<Task>? Start, IReadOnlyList<HelpOption>? Children = null,
        string? Section = null, string Tile = "Brush.Tile.Blue");

    /// <summary>
    /// As ajudas que a janela oferece, na ordem da lista. Uma ajuda nova entra aqui, sem mexer no desenho.
    /// "Compartilhamento" é uma linha que abre um submenu (<see cref="HelpOption.Children"/>) com as ajudas do assunto.
    /// </summary>
    private IReadOnlyList<HelpOption> HelpOptions =>
    [
        new("btn-not-printing", "", "Impressora não imprime",
            "Descubro por que a impressão não sai e corrijo o que eu puder, com a sua confirmação.",
            () => StartAsync("Impressora não imprime", AppComposition.CreateGuidedFlow, verification: true),
            Section: "Impressão"),
        // Próximo passo do projeto. Até o fluxo existir, a linha só ocupa o lugar dela, sem levar a nada.
        new("btn-install-drivers", "", "Instalar drivers",
            "Instalo o driver certo para a sua impressora.",
            null, Section: "Impressão", Tile: "Brush.Tile.Green"),
        new("btn-sharing", "", "Compartilhamento",
            "Compartilhar uma impressora com outros computadores da rede, ou conectar a uma que já está compartilhada.",
            null,
            Children:
            [
                new("btn-share-server", "", "Compartilhar impressora",
                    "Eu compartilho a impressora e preparo o computador para receber conexões.",
                    () => StartAsync("Compartilhar impressora", AppComposition.CreateShareServerFlow),
                    Section: "A impressora está ligada neste computador", Tile: "Brush.Tile.Indigo"),
                new("btn-share-connect", "", "Conectar a uma impressora compartilhada",
                    "Eu conecto à impressora de outro computador e resolvo os erros no caminho.",
                    () => StartAsync("Conectar a uma impressora compartilhada", AppComposition.CreateConnectFlow),
                    Section: "Este computador vai imprimir em outro", Tile: "Brush.Tile.Teal"),
                new("btn-share-restore", "", "Restaurar proteções",
                    "Mostro cada ajuste que fiz neste computador para o compartilhamento e desfaço um deles ou todos.",
                    () => StartAsync("Restaurar proteções", AppComposition.CreateRestoreFlow),
                    Section: "Desfazer", Tile: "Brush.Tile.Orange")
            ],
            Section: "Rede", Tile: "Brush.Tile.Indigo")
    ];

    /// <summary>O texto do aviso de configuração: o atendimento funciona, mas o suporte não recebe o relatório.</summary>
    public static string ConfigWarningMessage(string problem) =>
        $"⚠ O envio ao suporte não está funcionando: {problem.TrimEnd('.', ' ')}. Você pode usar o assistente, mas o suporte não receberá o relatório. Avise quem instalou o programa.";

    private enum Screen { Welcome, Choice, Chat }

    public MainWindow()
    {
        InitializeComponent();
        _view = new ChatView(Scroll, ChatPanel, AppComposition.Pacing, _closing.Token);
        _tray = new TrayIcon(BringBack);
        SourceInitialized += (_, _) => LightTitleBar.Apply(this);
        BuildToolBelt();
        BuildWelcome();
        // Abre sempre maximizada (decisão do autor). O tamanho do quadro, centralizado, fica para quando a pessoa restaurar.
        SourceInitialized += (_, _) =>
        {
            FitBoard(centered: true);
            WindowState = WindowState.Maximized;
        };
        StateChanged += (_, _) => { if (WindowState != WindowState.Minimized) _shownState = WindowState; };

        // Cada cortina ondula bem devagar (de 25 a 50 s por trecho): muda de inclinação, de lugar e de largura ao
        // acaso. Elas se cruzam em lugares diferentes toda vez e as cores se misturam sem repetir o desenho.
        Motion.Drift(AuraBlue, 18, 14, 380, (0.9, 1.7), (26, 46));
        Motion.Drift(AuraPurple, -24, 16, 420, (0.9, 1.6), (30, 50));
        Motion.Drift(AuraPink, 34, 14, 400, (0.8, 1.6), (25, 42));
        Motion.Drift(AuraMix, -8, 18, 360, (1.0, 1.8), (28, 48));

        if (AppComposition.DemoName is { } demo)
        {
            Title += " (DEMONSTRAÇÃO)";
            DemoBadge.Visibility = Visibility.Visible;
            WelcomeDemoBadge.Visibility = Visibility.Visible;
            _view.AddBubble(fromComputer: true, out var warning);
            warning.Text = $"⚠ MODO DEMONSTRAÇÃO: os dados abaixo são FALSOS (cenário \"{demo}\"). Nada do seu computador é lido.";
            warning.FontWeight = FontWeights.SemiBold;
        }
        // Instalação mal configurada não pode falhar em silêncio: o usuário (e quem instala) vê na primeira tela.
        if (AppComposition.Config.Problem is { } problem)
        {
            ConfigWarningText.Text = ConfigWarningMessage(problem);
            ConfigWarning.Visibility = Visibility.Visible;
        }
        _view.AddBubble(fromComputer: true, out var greeting);
        greeting.Text = "Olá! Vou investigar o que está acontecendo com a sua impressora.";

        // A caixa de saída é esvaziada ao abrir e de tempos em tempos (o que ficou para trás por falta de conexão).
        AppComposition.Local?.Tidy(AppComposition.Config.InactivityLimit + TimeSpan.FromMinutes(5), DateTime.UtcNow);
        if (AppComposition.Outbox is { } outbox)
        {
            outbox.Sender.Delivered += OnDelivered;
            _ = outbox.Sender.RunPeriodicallyAsync(AppComposition.RetryEvery, _closing.Token);
        }

        ShowChoice(null);

        Closing += OnClosing;
        Closed += (_, _) => _tray.Dispose();
    }

    /// <summary>Troca a tela visível. A conversa (e o que já foi dito nela) continua guardada quando sai de vista.</summary>
    private void ShowScreen(Screen screen)
    {
        WelcomePanel.Visibility = screen == Screen.Welcome ? Visibility.Visible : Visibility.Collapsed;
        Header.Visibility = screen == Screen.Welcome ? Visibility.Collapsed : Visibility.Visible;
        ChoicePanel.Visibility = screen == Screen.Choice ? Visibility.Visible : Visibility.Collapsed;
        Scroll.Visibility = Footer.Visibility = screen == Screen.Chat ? Visibility.Visible : Visibility.Collapsed;
        BackToChoice.Visibility = screen == Screen.Chat ? Visibility.Visible : Visibility.Collapsed;
        BackToChoice.IsEnabled = true;
        if (screen != Screen.Chat) VerificationHost.Visibility = Visibility.Collapsed;
        ResetHeader();
        // A aurora é só das boas-vindas; da escolha em diante o fundo é o mesmo do atendimento.
        AuroraLayer.Visibility = screen == Screen.Welcome ? Visibility.Visible : Visibility.Collapsed;
        Background = (System.Windows.Media.Brush)FindResource("Brush.Background");

        Motion.Enter(screen switch { Screen.Welcome => WelcomePanel, Screen.Choice => ChoicePanel, _ => Scroll });
    }

    private void OnStartClick(object sender, RoutedEventArgs e)
    {
        ShowChoice(null);
        ShowScreen(Screen.Choice);
    }

    /// <summary>O atendimento aberto agora pode ser deixado pelo "‹ Ajudas"; null = nenhum atendimento rodando.</summary>
    private CancellationTokenSource? _leave;

    /// <summary>
    /// "‹ Ajudas" no topo do atendimento. Com o atendimento rodando, ele é encerrado (abandonado, com o motivo no relatório, que
    /// vai ao suporte) e a escolha aparece quando o fluxo parar; já terminado, volta direto.
    /// </summary>
    private void OnBackToChoiceClick(object sender, RoutedEventArgs e)
    {
        if (_leave is { } leave)
        {
            BackToChoice.IsEnabled = false;
            leave.Cancel();
            return;
        }
        GoToChoice();
    }

    private void GoToChoice()
    {
        _view.ClearPinned();
        ShowChoice(null);
        ShowScreen(Screen.Choice);
    }

    private void OnOtherHelpClick(object sender, RoutedEventArgs e)
    {
        _view.ClearPinned();   // dados que só apareciam uma vez (a senha gerada) saem da tela
        ShowChoice(null);      // volta sempre à lista principal, nunca a um submenu
        ShowScreen(Screen.Choice);
    }

    /// <summary>O título do header na escolha; depois dela, o nome da ajuda aberta (StartAsync, submenu).</summary>
    private const string DefaultSubtitle = "Assistente de impressão";

    /// <summary>Largura em que as duas colunas do quadro cabem sem apertar (a tela pequena usa o que tem).</summary>
    private const double BoardWidth = 1080;
    private const double BoardHeight = 820;

    /// <summary>O cabeçalho volta ao padrão (subtítulo do assistente, sem protocolo) sempre que a tela troca.</summary>
    private void ResetHeader()
    {
        HeaderSubtitle.Text = DefaultSubtitle;
        ProtocolBadge.Visibility = Visibility.Collapsed;
        _protocol = null;
        AutomationPlatform.Platform.Windows.TestPagePrinter.CurrentProtocol = null;
        _toolPrinter = null;
        _concluded = false;
        StepsTrail.Visibility = Visibility.Collapsed;
        ToolStatus.Text = "";
        RefreshTools();
    }

    /// <summary>Troca a conversa pelo quadro de verificação e dá a ele a largura das duas colunas.</summary>
    private void EnterVerification()
    {
        Scroll.Visibility = Visibility.Collapsed;
        VerificationHost.Visibility = Visibility.Visible;
        AuroraLayer.Visibility = Visibility.Collapsed;   // o quadro não tem aurora: fundo cinza-claro, cartões brancos
        Background = Theme.BoardCanvas;
        HeaderSubtitle.Text = "Impressora não imprime";
        FitBoard(centered: false);
        Motion.Enter(VerificationHost);
    }

    /// <summary>
    /// Dá à janela o tamanho do quadro (o que couber na tela). Já ao abrir: as boas-vindas e a escolha têm o mesmo desenho do
    /// atendimento, e assim a janela não pula de tamanho quando ele começa.
    /// </summary>
    private void FitBoard(bool centered)
    {
        if (WindowState != WindowState.Normal) return;
        var area = SystemParameters.WorkArea;
        var wanted = Math.Min(BoardWidth, area.Width - 40);
        var center = centered ? area.Left + area.Width / 2 : Left + Width / 2;
        if (Width < wanted) Width = wanted;
        Left = Math.Max(area.Left, Math.Min(center - Width / 2, area.Right - Width));

        // O quadro e, no fim, a conversa embaixo dele precisam de altura.
        var tall = Math.Min(BoardHeight, area.Height - 20);
        if (Height < tall) Height = tall;
        Top = centered ? Math.Max(area.Top, area.Top + (area.Height - Height) / 2) : Math.Max(area.Top, Math.Min(Top, area.Bottom - Height));
    }

    private void ShowProtocol(string protocol)
    {
        _protocol = protocol;
        AutomationPlatform.Platform.Windows.TestPagePrinter.CurrentProtocol = protocol;   // vai na etiqueta de teste
        ProtocolText.Text = protocol;
        AutomationProperties.SetName(ProtocolText, $"Protocolo do atendimento: {protocol}");
        ProtocolBadge.Visibility = Visibility.Visible;
    }

    /// <summary>O fim do atendimento: a conversa reaparece embaixo do quadro (conclusão, avaliação), sem esconder o que foi verificado.</summary>
    private void ShowConversationBelowBoard()
    {
        _concluded = true;
        ShowTrail(JourneyStage.Conclude);
        ChatPanel.Children.Clear();   // a saudação e a escolha do começo não interessam mais; fica só a conversa do fim
        Grid.SetRow(Scroll, 2);
        Scroll.MaxHeight = 300;
        Scroll.Visibility = Visibility.Visible;
        Motion.Enter(Scroll);
    }

    /// <summary>Traz a janela de volta (clique no ícone, ou o programa aberto de novo pelo atalho).</summary>
    public void BringBack()
    {
        _tray.Hide();
        Show();
        if (WindowState == WindowState.Minimized) WindowState = _shownState;   // volta como estava: maximizada ou não
        Activate();
    }

    /// <summary>Como a janela estava antes de minimizar (abre maximizada).</summary>
    private WindowState _shownState = WindowState.Maximized;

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

    /// <param name="verification">true = o atendimento é um quadro de verificação (duas colunas) em vez de uma conversa.</param>
    private async Task StartAsync(string chosen, Func<IUserInteraction, IGuidedFlow> createFlow, bool verification = false)
    {
        // Um atendimento por vez: a escolha só fica disponível de novo quando o anterior termina.
        if (_inService) return;
        _inService = true;
        OtherHelpButton.IsEnabled = false;

        // O quadro do atendimento anterior não pode aparecer no novo; a conversa volta para o lugar de sempre.
        VerificationHost.Child = null;
        Grid.SetRow(Scroll, 1);
        Scroll.MaxHeight = double.PositiveInfinity;
        ShowScreen(Screen.Chat);
        HeaderSubtitle.Text = chosen;   // o header diz qual ajuda está aberta
        _view.AddBubble(fromComputer: false, out var choice);
        choice.Text = chosen;

        var left = false;
        VerificationFrame? frame = null;
        if (verification)
        {
            var board = new VerificationView();
            VerificationHost.Child = board.Root;
            frame = new VerificationFrame(board, text => HeaderSubtitle.Text = text, ShowProtocol, ShowConversationBelowBoard);
            board.Changed += () => OnBoardChanged(board);
            board.PrinterTools = FinaleToolRows;
            EnterVerification();
            ShowTrail(JourneyStage.Choose);
        }

        try
        {
            // Dá um instante para a escolha "ser lida" antes de o computador começar a digitar (só na conversa).
            if (!verification) await _view.WaitAsync(_view.Pacing.AfterUserMessage);
            var presenter = new GuidedPresenter(_view.Pacing, AppComposition.ReportSink, AppComposition.Config.InactivityLimit)
            {
                Drafts = AppComposition.Outbox is { } outbox ? partial => SaveDraft(outbox.SaveDraft, partial)
                    : AppComposition.Local is { } local ? partial => SaveDraft(local.SaveDraft, partial) : null
            };
            using var leave = new CancellationTokenSource();
            _leave = leave;
            var report = await presenter.RunAsync(createFlow, new WpfGuidedScreen(_view, frame), _closing.Token, leave.Token);
            if (leave.IsCancellationRequested) left = true;   // saiu pelo "‹ Ajudas": o relatório já foi entregue
            else ShowDelivery(report);
        }
        catch (OperationCanceledException) { /* o programa está fechando de verdade */ }
        finally
        {
            _inService = false;
            _leave = null;
            OtherHelpButton.IsEnabled = true;
        }

        if (left) { GoToChoice(); return; }

        // Terminou (por inatividade) com a janela escondida: tenta entregar e encerra, sem deixar processo invisível.
        if (!IsVisible && !_closing.IsCancellationRequested) await FinishHiddenAsync();
    }

    private static void SaveDraft(Action<DiagnosticReport> save, DiagnosticReport partial)
    {
        // O rascunho é proteção extra: se o disco recusar, o atendimento continua normalmente.
        try { save(partial); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// A tela diz a verdade sobre o envio: "serão enviados" até o servidor confirmar, depois "foram enviados". Sem envio
    /// configurado, diz onde o relatório ficou neste computador (ou que não deu para gravar).
    /// </summary>
    private void ShowDelivery(DiagnosticReport report)
    {
        if (AppComposition.Local is { } local && report.ReportId is { } localId)
        {
            _view.AddBubble(fromComputer: true, out var saved);
            saved.Text = local.PathOf(localId) is { } path ? SavedLocally(path) : NotSaved;
            saved.Foreground = Theme.TextMuted;
            return;
        }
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
