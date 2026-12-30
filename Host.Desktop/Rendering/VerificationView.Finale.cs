using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;
using AutomationPlatform.Diagnostics.Printing.Drivers;
using AutomationPlatform.Host.Desktop.Chat;
using AutomationPlatform.Host.Desktop.Guided;

namespace AutomationPlatform.Host.Desktop.Rendering;

/// <summary>
/// O fim do atendimento (desenho "6 · Concluído" e "6b · não saiu" do canvas): à esquerda, a impressora como objeto, com o que se
/// sabe dela e os atalhos para vê-la no Windows; no centro, o resultado, a história do atendimento com os horários VISTOS nesta
/// janela (nenhum é estimado) e a avaliação no mesmo lugar, sem a conversa solta embaixo.
/// </summary>
public sealed partial class VerificationView
{
    /// <summary>Largura da coluna da impressora no fim (à esquerda).</summary>
    private const double FinaleAsideWidth = 350;

    /// <summary>
    /// A pessoa já respondeu como saiu o teste, depois de uma correção ou sem nada que impedisse de imprimir: a tela vira a do
    /// fim. Com um problema que ficou sem correção, o fim continua sendo a conversa (há o que explicar e encaminhar).
    /// </summary>
    public bool IsFinale => _pending is null && _answered.ContainsKey(QuestionSlot.Closing)
        && _board is { HasRanking: true } board && (board.HasApplied || !board.Causes.Any(c => c.IsBlocking));

    /// <summary>O protocolo do atendimento (os 8 primeiros caracteres do relatório), para mostrar e copiar no fim.</summary>
    public string? Protocol { get; set; }

    // Os momentos que esta janela viu acontecer (hora local), para a linha do tempo. O que não foi visto não aparece.
    private GuidedBoard? _momentsOf;
    private DateTime? _choseAt, _foundAt, _appliedAt, _checkedAt, _testAt, _answerAt;
    private string? _foundTitle;
    private StepCounts? _foundCounts, _checkedCounts;
    private string? _answerTitle;
    private ResolutionAnswer? _answerValue;

    private ChatMessage? _conclusion;
    private FrameworkElement? _feedbackCard;
    private string? _rated;
    private bool _closed;

    private void NoteMoments(GuidedBoard board)
    {
        if (!ReferenceEquals(board, _momentsOf))
        {
            _momentsOf = board;
            _choseAt = _foundAt = _appliedAt = _checkedAt = _testAt = _answerAt = null;
            _foundTitle = _answerTitle = null;
            _foundCounts = _checkedCounts = null;
            _answerValue = null;
        }
        var now = DateTime.Now;
        if (_choseAt is null && board.Steps.Count > 0) _choseAt = now;
        if (_foundAt is null && board.HasRanking && !board.IsRecheck && !board.IsVerifying)
        {
            _foundAt = now;
            var cause = board.Causes.FirstOrDefault(c => c.IsBlocking);
            // O título da causa é para o cartão (longo, com porta e modelo); na linha do tempo basta o essencial.
            _foundTitle = cause is null ? null : DriverFor(cause.CandidateActionId) is not null ? "faltava o driver" : cause.Title;
            _foundCounts = board.Counts;
        }
        if (_appliedAt is null && board.HasApplied) _appliedAt = now;
        if (_checkedAt is null && board is { HasApplied: true, IsRecheck: true, IsVerifying: false, HasRanking: true })
        {
            _checkedAt = now;
            _checkedCounts = board.Counts;
        }
    }

    private void NoteTestSent() => _testAt = DateTime.Now;

    private void NoteTestAnswer(string title, ResolutionAnswer value)
    {
        _answerAt = DateTime.Now;
        _answerTitle = title;
        _answerValue = value;
    }

    /// <summary>A conclusão do atendimento chegou (o texto do "Copiar resumo"); no fim ela não vira bolha.</summary>
    public void ShowConclusion(ChatMessage conclusion) => OnUi(() =>
    {
        _conclusion = conclusion;
        Render();
    });

    /// <summary>"Atendimento encerrado": a avaliação some e fica a nota final com onde o relatório está.</summary>
    public void ShowClosed() => OnUi(() =>
    {
        _closed = true;
        Render();
    });

    /// <summary>A avaliação no centro da tela do fim (estrelas, comentário, protocolo, "Copiar resumo" e "Concluir atendimento").</summary>
    public Task<ServiceFeedback> AskFeedbackAsync(CancellationToken cancellationToken)
    {
        var answer = new TaskCompletionSource<ServiceFeedback>(TaskCreationOptions.RunContinuationsAsynchronously);
        OnUi(() =>
        {
            var rating = 0;
            var stars = new List<Button>();
            var starRow = new StackPanel { Orientation = Orientation.Horizontal };
            for (var i = 1; i <= 5; i++)
            {
                var value = i;
                var star = new Button { Content = "☆", Style = Theme.StarButton, ToolTip = value == 1 ? "1 estrela" : $"{value} estrelas" };
                AutomationProperties.SetName(star, value == 1 ? "1 estrela" : $"{value} estrelas");
                star.Click += (_, _) =>
                {
                    rating = value;
                    for (var s = 0; s < stars.Count; s++) stars[s].Content = s < rating ? "★" : "☆";
                };
                stars.Add(star);
                starRow.Children.Add(star);
            }

            var comment = new TextBox
            {
                Style = Theme.CommentBox, MinHeight = 64, MaxLength = ServiceFeedback.MaxCommentLength, AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 10, 0, 0)
            };
            AutomationProperties.SetName(comment, GuidedSpeech.FeedbackComment);
            AutomationProperties.SetAutomationId(comment, "feedback-comment");

            var finish = new Button { Content = GuidedSpeech.Finish, Style = Theme.PrimaryButton, Margin = new Thickness(8, 0, 0, 0) };
            AutomationProperties.SetAutomationId(finish, "btn-finish");

            var bottom = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = true };
            DockPanel.SetDock(finish, Dock.Right);
            bottom.Children.Add(finish);
            if (_conclusion?.CopyText is { } summary)
            {
                var copy = new Button { Content = "Copiar resumo", Style = Theme.SecondaryButton, Margin = new Thickness(8, 0, 0, 0) };
                copy.Click += (_, _) => Copy(summary, copy, "Copiar resumo");
                DockPanel.SetDock(copy, Dock.Right);
                bottom.Children.Add(copy);
            }
            var info = Protocol is { } protocol
                ? Text($"Protocolo {protocol} · {GuidedSpeech.FeedbackInfo}", 11.5, Theme.TextMuted)
                : Text(GuidedSpeech.FeedbackInfo, 11.5, Theme.TextMuted);
            info.VerticalAlignment = VerticalAlignment.Center;
            bottom.Children.Add(info);

            var body = new StackPanel { Margin = new Thickness(16, 14, 16, 14) };
            var hint = Text("Toque numa estrela", 12, Theme.TextSubtle);
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.Margin = new Thickness(8, 0, 0, 0);
            starRow.Children.Add(hint);
            body.Children.Add(starRow);
            body.Children.Add(Text(GuidedSpeech.FeedbackComment, 12, Theme.TextMuted, margin: new Thickness(0, 12, 0, 0)));
            comment.Margin = new Thickness(0, 5, 0, 0);
            body.Children.Add(comment);
            body.Children.Add(bottom);
            var card = Box(body);

            finish.Click += (_, _) =>
            {
                var feedback = ServiceFeedback.Create(rating == 0 ? null : rating, comment.Text);
                _rated = feedback.Rating is { } r ? new string('★', r) + new string('☆', 5 - r) : null;
                _feedbackCard = null;
                Render();
                answer.TrySetResult(feedback);
            };
            _feedbackCard = card;
            Render();
        });
        cancellationToken.Register(() =>
        {
            OnUi(() => { _feedbackCard = null; Render(); });
            answer.TrySetCanceled(cancellationToken);
        });
        return answer.Task;
    }

    // ---------- desenho ----------

    /// <summary>Centro: o resultado, (se não saiu) o protocolo e o que conferir, a história do atendimento e a avaliação.</summary>
    private void RenderFinale()
    {
        var printed = _answerValue == ResolutionAnswer.Worked;
        var noun = IsLabelPrinter() ? "etiqueta" : "página";
        var driver = _board?.Actions.Where(a => a.Status == ActionStatus.Resolved).Select(a => DriverFor(a.ActionId)).FirstOrDefault(d => d is not null);
        var who = driver?.Manufacturer
            ?? (ChosenPrinter is { } chosen && DriverCatalog.Default.Models.FirstOrDefault(m => chosen.StartsWith(m.DisplayName, StringComparison.OrdinalIgnoreCase)) is { } m ? m.Manufacturer : "impressora");

        var tile = printed ? Tile("\uE73E", Theme.TileGreen, 44) : Tile("\uE7BA", Theme.TileOrange, 44);
        tile.Margin = new Thickness(0, 2, 14, 0);
        tile.VerticalAlignment = VerticalAlignment.Top;
        tile.Effect = new System.Windows.Media.Effects.DropShadowEffect
        {
            BlurRadius = 12, ShadowDepth = 3, Direction = 270, Opacity = 0.28,
            Color = printed ? Color.FromRgb(0x34, 0xC7, 0x59) : Color.FromRgb(0xFF, 0x95, 0x00)
        };
        var hero = new DockPanel { Margin = new Thickness(2, 0, 0, 18) };
        DockPanel.SetDock(tile, Dock.Left);
        hero.Children.Add(tile);
        var words = new StackPanel();
        words.Children.Add(printed
            ? Text(_closed ? "Atendimento encerrado" : "Atendimento concluído", 12, Theme.StatusOk, FontWeights.SemiBold)
            : Text("Falta um passo na impressora", 12, Theme.Warning, FontWeights.SemiBold));
        var title = Text(printed ? $"Sua {who} está instalada e imprimindo" : $"O Windows está pronto, mas a {noun} não saiu{(_answerValue == ResolutionAnswer.NothingPrinted ? "" : " certo")}",
            24, Theme.Text, FontWeights.SemiBold, new Thickness(0, 3, 0, 0));
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
        words.Children.Add(title);
        words.Children.Add(Text(printed ? DoneSentence(driver is not null, noun)
                : "O driver está instalado e o Windows mandou o teste. O que falta é na própria impressora, e isso o computador não enxerga.",
            13, Theme.TextMuted, margin: new Thickness(0, 5, 0, 0)));
        hero.Children.Add(words);
        _right.Children.Add(hero);

        if (!printed)
        {
            ProtocolCard();
            _right.Children.Add(SectionLabel("Enquanto isso, confira na impressora"));
            _right.Children.Add(Box(Checklist()));
        }

        _right.Children.Add(SectionLabel("O que aconteceu"));
        _right.Children.Add(Box(Timeline(driver, noun)));

        if (_feedbackCard is { } feedback)
        {
            _right.Children.Add(SectionLabel(GuidedSpeech.FeedbackTitle));
            Detach(feedback);
            _right.Children.Add(feedback);
        }
        else if (_closed || _rated is not null)
        {
            var end = new StackPanel { Margin = new Thickness(16, 12, 16, 12) };
            end.Children.Add(Text(_closed ? GuidedSpeech.Closed : "Obrigado pela avaliação.", 13, Theme.Text, FontWeights.SemiBold));
            if (_rated is not null) end.Children.Add(Text($"Sua avaliação: {_rated}", 12.5, Theme.TextMuted, margin: new Thickness(0, 3, 0, 0)));
            end.Children.Add(Text(ReportWhere(), 12.5, Theme.TextMuted, margin: new Thickness(0, 3, 0, 0)));
            _right.Children.Add(Box(end));
        }
    }

    private string DoneSentence(bool installedDriver, string noun)
    {
        if (_board is { HasApplied: false } nothing)
            return $"Verifiquei {nothing.Counts.Total} pontos, não encontrei nada que impedisse e você confirmou a {noun}.";
        var fix = installedDriver ? "instalei o driver" : "corrigi o que impedia";
        var lead = _choseAt is { } from && _answerAt is { } to
            ? (to - from).TotalMinutes < 1 ? "Em menos de um minuto: " : $"Em {Math.Ceiling((to - from).TotalMinutes):0} minutos: "
            : "";
        var sentence = $"encontrei o problema, {fix} e você confirmou a {noun}.";
        return lead.Length == 0 ? char.ToUpper(sentence[0]) + sentence[1..] : lead + sentence;
    }

    private static string ReportWhere() =>
        Composition.AppComposition.Local is { } local ? $"O relatório fica guardado neste computador, em {local.Folder}."
        : Composition.AppComposition.Outbox is null ? "Na demonstração nada é guardado." : "O relatório vai para o suporte.";

    /// <summary>"Informe este protocolo ao suporte", grande e com o botão de copiar (no "não saiu").</summary>
    private void ProtocolCard()
    {
        if (Protocol is not { } protocol) return;
        var copy = new Button { Content = "Copiar protocolo", Style = Theme.PrimaryButton, VerticalAlignment = VerticalAlignment.Center };
        copy.Click += (_, _) => Copy(protocol, copy, "Copiar protocolo");
        var line = new DockPanel { Margin = new Thickness(16, 14, 16, 14) };
        DockPanel.SetDock(copy, Dock.Right);
        line.Children.Add(copy);
        var words = new StackPanel();
        words.Children.Add(Text("Informe este protocolo ao suporte", 12, Theme.TextMuted));
        var code = new TextBlock { Text = protocol, FontFamily = Theme.Mono, FontSize = 26, FontWeight = FontWeights.SemiBold, Foreground = Theme.Text, Margin = new Thickness(0, 2, 0, 2) };
        AutomationProperties.SetName(code, $"Protocolo {protocol}");
        words.Children.Add(code);
        words.Children.Add(Text(ReportWhere(), 12, Theme.TextMuted));
        line.Children.Add(words);
        _right.Children.Add(Box(line));
    }

    /// <summary>O que a pessoa confere na impressora. A leitura das luzes só cita o manual que temos (OS-214 plus).</summary>
    private StackPanel Checklist()
    {
        var label = IsLabelPrinter();
        var argox = _board?.Connections.Any(c => c.Headline.Contains("OS-214", StringComparison.OrdinalIgnoreCase)) == true;
        var items = label
            ? new List<(string Title, string Detail)>
            {
                ("As luzes estão piscando?", argox
                    ? "Juntas costuma ser etiqueta; alternadas, ribbon (manual da OS-214 plus). Conte ao suporte como elas piscam."
                    : "Conte ao suporte se estão acesas paradas ou piscando, e como piscam."),
                ("Tem etiqueta e ela passa pelo sensor?", "Abra a tampa e confira se o rolo não enroscou."),
                ("Sua etiqueta usa ribbon?", "Se usa, confira se ele está colocado. Se não usa, o driver pode estar no modo errado: o suporte ajusta.")
            }
            : new List<(string Title, string Detail)>
            {
                ("Tem papel e a tampa está fechada?", "Confira a bandeja e se nada enroscou."),
                ("A impressora mostra luz ou mensagem de erro?", "Conte ao suporte o que aparece.")
            };
        var list = new StackPanel();
        for (var i = 0; i < items.Count; i++)
        {
            if (i > 0) list.Children.Add(Hairline(48));
            var number = Tile("", Theme.TileOrange, 22);
            ((TextBlock)number.Child).Text = (i + 1).ToString();
            ((TextBlock)number.Child).FontFamily = new FontFamily("Segoe UI");
            ((TextBlock)number.Child).FontSize = 12;
            ((TextBlock)number.Child).FontWeight = FontWeights.SemiBold;
            number.Margin = new Thickness(0, 1, 12, 0);
            number.VerticalAlignment = VerticalAlignment.Top;
            var row = new DockPanel { Margin = new Thickness(14, 10, 14, 10) };
            DockPanel.SetDock(number, Dock.Left);
            row.Children.Add(number);
            var words = new StackPanel();
            words.Children.Add(Text(items[i].Title, 13, Theme.Text));
            words.Children.Add(Text(items[i].Detail, 12, Theme.TextMuted, margin: new Thickness(0, 1, 0, 0)));
            row.Children.Add(words);
            list.Children.Add(row);
        }
        return list;
    }

    /// <summary>A história do atendimento, com os horários que esta janela viu. Linha sem horário visto não entra.</summary>
    private StackPanel Timeline(Diagnostics.Printing.Drivers.DriverModel? driver, string noun)
    {
        var printed = _answerValue == ResolutionAnswer.Worked;
        var items = new List<(DateTime At, string Title, string? Detail, Brush Dot)>();
        var usb = _board?.Connections.FirstOrDefault();
        if (_choseAt is { } chose)
            items.Add((chose, usb is null ? "Você escolheu a impressora" : $"Você escolheu a {usb.Headline}", usb?.Port is { } port ? $"Porta {port}" : null, Theme.TileGray));
        if (_foundAt is { } found)
            items.Add((found, _foundTitle is { } cause ? $"Encontrei: {LowerFirst(cause)}" : "Verifiquei: nada impedia de imprimir",
                _foundCounts is { } c ? $"{c.Healthy} de {c.Total} pontos estavam ok" : null, _foundTitle is null ? Theme.TileGreen : Theme.TileOrange));
        if (_appliedAt is { } applied)
        {
            var what = driver is not null ? $"Instalei o driver da {driver.Manufacturer} e conferi"
                : _board?.Actions.FirstOrDefault(a => a.Status == ActionStatus.Resolved)?.DisplayName ?? "Fiz a correção e conferi";
            var detail = new List<string>();
            if (driver?.Package is { } package) detail.Add($"Assinatura {package.Provider}");
            if (_checkedCounts is { } k) detail.Add($"{k.Healthy} de {k.Total} pontos ok");
            items.Add((applied, what, detail.Count > 0 ? string.Join(" · ", detail) : null, Theme.TileBlue));
        }
        if (_testAt is { } test)
        {
            var accepted = _board?.Actions.Any(a => a.ActionId == PrinterActionIds.PrintTestPage
                && a.Status is not (ActionStatus.ExecutionFailed or ActionStatus.ElevationDenied or ActionStatus.PreconditionFailed)) == true;
            items.Add((test, $"Mandei uma {noun} de teste", accepted ? "O Windows aceitou e enviou à impressora" : null, Theme.TilePurple));
        }
        if (_answerAt is { } said)
            items.Add((said, $"Você respondeu: {LowerFirst(_answerTitle ?? "")}",
                printed ? "Resolvido" : "Não resolvido: o suporte recebe tudo o que vi", printed ? Theme.TileGreen : Theme.TileOrange));

        var list = new StackPanel { Margin = new Thickness(0, 6, 0, 6) };
        for (var i = 0; i < items.Count; i++)
        {
            var last = i == items.Count - 1;
            var row = new Grid { Margin = new Thickness(16, 0, 16, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            row.ColumnDefinitions.Add(new ColumnDefinition());

            var time = new TextBlock { Text = items[i].At.ToString("HH:mm"), FontSize = 12, Foreground = Theme.TextSubtle, Margin = new Thickness(0, 9, 0, 0) };
            row.Children.Add(time);

            var rail = new Grid();
            rail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rail.RowDefinitions.Add(new RowDefinition());
            var dot = new Border
            {
                Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = items[i].Dot, Margin = new Thickness(0, 12, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            if (last) dot.BorderBrush = Frozen(Color.FromArgb(0x30, 0x34, 0xC7, 0x59));
            rail.Children.Add(dot);
            if (!last)
            {
                var line = new Border { Width = 2, Background = Theme.Hairline, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0) };
                Grid.SetRow(line, 1);
                rail.Children.Add(line);
            }
            Grid.SetColumn(rail, 1);
            row.Children.Add(rail);

            var words = new StackPanel { Margin = new Thickness(8, 8, 0, 8) };
            words.Children.Add(Text(items[i].Title, 13, Theme.Text, last ? FontWeights.SemiBold : FontWeights.Normal));
            if (items[i].Detail is { } detail) words.Children.Add(Text(detail, 12, Theme.TextMuted, margin: new Thickness(0, 1, 0, 0)));
            Grid.SetColumn(words, 2);
            row.Children.Add(words);
            AutomationProperties.SetName(row, $"{items[i].At:HH:mm}: {items[i].Title}");
            list.Children.Add(row);
        }
        return list;
    }

    private static string LowerFirst(string text) =>
        text.Length > 1 && char.IsUpper(text[0]) && !char.IsUpper(text[1]) ? char.ToLower(text[0]) + text[1..] : text;

    // ---------- coluna da impressora ----------

    /// <summary>Esquerda: a ilustração, o nome e o estado, o que se sabe dela e os atalhos "Ver no Windows".</summary>
    private void RenderFinalePrinter()
    {
        if (_board is not { } board) return;
        var printed = _answerValue == ResolutionAnswer.Worked;
        var name = ChosenPrinter ?? board.Connections.FirstOrDefault()?.Headline ?? "Impressora";
        var row = board.Printers.FirstOrDefault(p => p.Name == name);
        var port = board.Connections.FirstOrDefault(c => c.PrinterName == name)?.Port ?? ActivePort();
        var driver = board.Actions.Where(a => a.Status == ActionStatus.Resolved).Select(a => DriverFor(a.ActionId)).FirstOrDefault(d => d is not null);
        var label = IsLabelPrinter();

        var card = new StackPanel();
        var stage = new Grid { Height = 200 };
        stage.Background = new RadialGradientBrush(Color.FromRgb(0xEA, 0xF3, 0xFF), Color.FromRgb(0xE9, 0xE9, 0xEE))
        {
            GradientOrigin = new Point(0.5, 0.2), Center = new Point(0.5, 0.25), RadiusX = 0.9, RadiusY = 0.9
        };
        stage.Children.Add(PrinterArt(printed, label));
        var badge = printed ? Pill("Pronta", Theme.StatusOk, Theme.StatusOkSoft) : Pill("Instalada no Windows", Theme.PrimaryText, Theme.PrimarySoft);
        badge.HorizontalAlignment = HorizontalAlignment.Right;
        badge.VerticalAlignment = VerticalAlignment.Top;
        badge.Margin = new Thickness(0, 12, 12, 0);
        stage.Children.Add(badge);
        card.Children.Add(new Border { CornerRadius = new CornerRadius(12, 12, 0, 0), ClipToBounds = true, Child = stage });

        var head = new StackPanel { Margin = new Thickness(16, 14, 16, 8) };
        head.Children.Add(Text(name, 15, Theme.Text, FontWeights.SemiBold));
        var sub = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        var kind = string.Join(" · ", new[] { label ? "Etiquetas" : null, port }.Where(s => s is not null));
        if (kind.Length > 0)
        {
            var kindText = Text(kind, 12, Theme.TextMuted);
            kindText.Margin = new Thickness(0, 1, 8, 0);
            sub.Children.Add(kindText);
        }
        if (row?.IsDefault == true) sub.Children.Add(Pill("Padrão", Theme.PrimaryText, Theme.PrimarySoft));
        head.Children.Add(sub);
        card.Children.Add(head);
        var line = Hairline(0);
        line.Margin = new Thickness(16, 0, 16, 0);
        card.Children.Add(line);

        var facts = new StackPanel { Margin = new Thickness(16, 6, 16, 10) };
        void Fact(string key, string value, Border? pill = null)
        {
            var fact = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
            var k = Text(key, 12.5, Theme.TextMuted);
            DockPanel.SetDock(k, Dock.Left);
            fact.Children.Add(k);
            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var v = Text(value, 12.5, Theme.Text);
            v.TextAlignment = TextAlignment.Right;
            right.Children.Add(v);
            if (pill is not null)
            {
                pill.Margin = new Thickness(6, 0, 0, 0);
                right.Children.Add(pill);
            }
            fact.Children.Add(right);
            facts.Children.Add(fact);
        }
        if (driver?.Package is { } package) Fact("Driver", $"{package.Provider} {package.Version}", Pill("assinado", Theme.StatusOk, Theme.StatusOkSoft));
        if (_appliedAt is { } at) Fact("Instalada", $"hoje às {at:HH:mm}");
        if (_answerTitle is { } said) Fact("Teste", $"1 {(label ? "etiqueta" : "página")} · {LowerFirst(said)}");
        if (facts.Children.Count > 0) card.Children.Add(facts);

        var box = Box(card);
        AutomationProperties.SetName(box, $"{name}: {(printed ? "pronta" : "instalada no Windows")}");
        AutomationProperties.SetAutomationId(box, "installed-printer");
        _left.Children.Add(box);

        if (PrinterTools?.Invoke() is { Count: > 0 } tools)
        {
            _left.Children.Add(SectionLabel("Ver no Windows"));
            var list = new StackPanel();
            var shown = tools.Where(t => !t.IsSeparator && t.OnClick is not null).ToList();
            for (var i = 0; i < shown.Count; i++)
            {
                if (i > 0) list.Children.Add(Hairline(48));
                list.Children.Add(ToolRow(shown[i]));
            }
            _left.Children.Add(Box(list));
        }
    }

    private static Button ToolRow(HoverMenuRow tool)
    {
        var (glyph, color) = tool.Label switch
        {
            var l when l.Contains("Painel", StringComparison.OrdinalIgnoreCase) => ("\uE7F4", Theme.TileBlue),
            var l when l.Contains("Configura", StringComparison.OrdinalIgnoreCase) => ("\uE713", Theme.TileGray),
            var l when l.Contains("Fila", StringComparison.OrdinalIgnoreCase) => ("\uE8FD", Theme.TileIndigo),
            var l when l.Contains("Prefer", StringComparison.OrdinalIgnoreCase) => ("\uE9E9", Theme.TileOrange),
            var l when l.Contains("Propriedades", StringComparison.OrdinalIgnoreCase) => ("\uE90F", Theme.TilePurple),
            _ => ("\uE749", Theme.TileGray)
        };
        var icon = Tile(glyph, color, 22);
        icon.Margin = new Thickness(0, 0, 12, 0);
        var chevron = new TextBlock { Text = "\uE76C", FontFamily = Theme.Icons, FontSize = 10, Foreground = Theme.TextSubtle, VerticalAlignment = VerticalAlignment.Center };
        var content = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        content.Children.Add(icon);
        DockPanel.SetDock(chevron, Dock.Right);
        content.Children.Add(chevron);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Text(tool.Label, 13, Theme.Text));

        content.Children.Add(words);

        var button = new Button
        {
            Style = Theme.MenuRowButton, Content = content, Padding = new Thickness(14, 9, 14, 9),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, IsEnabled = tool.DisabledReason is null, ToolTip = tool.DisabledReason
        };
        AutomationProperties.SetName(button, tool.DisabledReason is { } why ? $"{tool.Label}: {why}" : tool.Label);
        ToolTipService.SetShowOnDisabled(button, true);
        button.Click += (_, _) => tool.OnClick?.Invoke();
        return button;
    }

    /// <summary>Uma impressora desenhada (sem imagem nem pacote): corpo claro, tampa escura, a etiqueta saindo e as duas luzes.</summary>
    private static FrameworkElement PrinterArt(bool printed, bool label)
    {
        var canvas = new Canvas { Width = 210, Height = 150, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        void Put(UIElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); canvas.Children.Add(e); }

        Put(new Border
        {
            Width = 174, Height = 14, CornerRadius = new CornerRadius(87, 87, 87, 87), Background = Frozen(Color.FromArgb(0x26, 0, 0, 0)),
            Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 10 }
        }, 18, 128);
        Put(new Border
        {
            Width = 178, Height = 116, CornerRadius = new CornerRadius(22, 22, 14, 14),
            Background = new LinearGradientBrush(Color.FromRgb(0xFD, 0xFD, 0xFE), Color.FromRgb(0xE2, 0xE2, 0xE8), 90),
            BorderBrush = Frozen(Color.FromArgb(0x1A, 0, 0, 0)), BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 4, Direction = 270, Opacity = 0.12 }
        }, 16, 18);
        Put(new Border
        {
            Width = 158, Height = 50, CornerRadius = new CornerRadius(18, 18, 8, 8),
            Background = new LinearGradientBrush(Color.FromRgb(0x3A, 0x3A, 0x40), Color.FromRgb(0x1F, 0x1F, 0x24), 90)
        }, 26, 26);
        Put(new Border { Width = 26, Height = 6, CornerRadius = new CornerRadius(3), Background = Frozen(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)) }, 92, 36);
        Put(new Border { Width = 130, Height = 6, CornerRadius = new CornerRadius(3), Background = Frozen(Color.FromRgb(0x2C, 0x2C, 0x31)) }, 40, 86);

        // O papel saindo: com o teste certo, a etiqueta impressa; sem, só a ponta em branco.
        var paper = new Border
        {
            Width = 98, Height = printed ? 44 : 14, CornerRadius = new CornerRadius(0, 0, 3, 3), Background = Brushes.White,
            BorderBrush = Frozen(Color.FromArgb(0x14, 0, 0, 0)), BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 2, Direction = 270, Opacity = 0.12 }
        };
        if (printed)
        {
            var print = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var bars = new StackPanel { Orientation = Orientation.Horizontal, Height = 16, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var w in new[] { 2, 1, 3, 1, 2, 1, 3, 1, 2, 2, 1, 3, 1, 2, 1, 2 })
                bars.Children.Add(new Border { Width = w, Background = bars.Children.Count % 3 == 2 ? Brushes.White : Frozen(Color.FromRgb(0x1D, 0x1D, 0x1F)) });
            print.Children.Add(bars);
            print.Children.Add(new TextBlock { Text = label ? "AUTOMAXION · TESTE" : "PÁGINA DE TESTE", FontSize = 6.5, Foreground = Theme.TextMuted, Margin = new Thickness(0, 3, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
            paper.Child = print;
        }
        Put(paper, 56, 88);

        // As luzes: as duas verdes acesas quando saiu; quando não, uma laranja (sem afirmar qual padrão a sua mostra).
        Color first = printed ? Color.FromRgb(0x34, 0xC7, 0x59) : Color.FromRgb(0xFF, 0x95, 0x00);
        Color second = printed ? Color.FromRgb(0x34, 0xC7, 0x59) : Color.FromRgb(0x5A, 0x5A, 0x60);
        Put(Led(first, true), 160, 98);
        Put(Led(second, printed), 172, 98);
        return canvas;

        static Border Led(Color color, bool glow) => new()
        {
            Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), Background = new SolidColorBrush(color),
            Effect = glow ? new System.Windows.Media.Effects.DropShadowEffect { Color = color, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.9 } : null
        };
    }

    private static void Copy(string text, Button button, string label)
    {
        try { Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.ExternalException) { return; }   // a área de transferência estava ocupada
        button.Content = "Copiado ✓";
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
        timer.Tick += (_, _) => { timer.Stop(); button.Content = label; };
        timer.Start();
    }
}
