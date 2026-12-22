using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AutomationPlatform.Contracts;
using AutomationPlatform.Host.Desktop.Chat;
using AutomationPlatform.Host.Desktop.Guided;

namespace AutomationPlatform.Host.Desktop.Rendering;

/// <summary>Um botão de resposta numa pergunta da conversa.</summary>
public sealed record ChatButton<T>(string Label, T Value, bool Primary = false);

/// <summary>
/// Desenha a conversa: bolhas, pontinhos de "digitando", cartões e o texto surgindo palavra por palavra.
/// Só desenha; não conhece diagnóstico, fluxo nem regra de negócio. Todas as esperas respeitam o
/// <c>closing</c>, para a janela poder fechar a qualquer momento.
/// </summary>
public sealed class ChatView(ScrollViewer scroll, Panel chat, ChatPacing pacing, CancellationToken closing)
{
    public ChatPacing Pacing => pacing;

    public Task WaitAsync(TimeSpan time) => time > TimeSpan.Zero ? Task.Delay(time, closing) : Task.CompletedTask;

    /// <summary>Faz o texto aparecer palavra por palavra, com a rolagem acompanhando.</summary>
    public async Task StreamAsync(TextBlock target, string text)
    {
        foreach (var token in ChatPacing.Tokens(text))
        {
            Motion.AppendFading(target, token);
            SmoothScroll.ToEnd(scroll);
            await WaitAsync(pacing.Delay(token));
        }
    }

    /// <summary>Bolha do computador com os pontinhos de "digitando" animados. A MESMA bolha vira a fala.</summary>
    public Border ShowTyping()
    {
        DimPrevious();
        var bubble = BubbleShell(fromComputer: true);
        bubble.Child = Motion.TypingDots(Theme.TextSubtle);
        AppendBubble(bubble, fromComputer: true);
        return bubble;
    }

    /// <summary>Uma fala do computador (ou do usuário) já com o texto pronto, sem animação de digitação.</summary>
    public Border AddBubble(bool fromComputer, out TextBlock text)
    {
        text = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = fromComputer ? Theme.Text : Theme.OnPrimary };
        DimPrevious();
        var bubble = BubbleShell(fromComputer);
        bubble.Child = text;
        AppendBubble(bubble, fromComputer);
        return bubble;
    }

    /// <summary>Troca os pontinhos pela fala, que surge palavra por palavra.</summary>
    public async Task SpeakAsync(Border typingBubble, string text)
    {
        var block = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Theme.Text };
        typingBubble.Child = block;
        await StreamAsync(block, text);
    }

    public void Remove(UIElement element) => chat.Children.Remove(element);

    /// <summary>Coloca um elemento próprio na conversa (ex.: o quadro de impressoras).</summary>
    public void Add(FrameworkElement element) => Append(element);

    /// <summary>
    /// Pergunta ao usuário: o computador fala, aparecem os botões, e a escolha vira uma bolha do usuário.
    /// Os botões somem depois do clique (não dá para responder duas vezes). Fechar a janela cancela a espera.
    /// </summary>
    public async Task<T> AskAsync<T>(string text, IReadOnlyList<ChatButton<T>> options, CancellationToken cancellationToken = default)
    {
        using var both = CancellationTokenSource.CreateLinkedTokenSource(closing, cancellationToken);
        var typing = ShowTyping();
        await WaitAsync(pacing.Thinking(text));
        await SpeakAsync(typing, text);

        var answer = new TaskCompletionSource<ChatButton<T>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var row = new WrapPanel { Margin = new Thickness(Indent, 2, 0, 10), HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var option in options)
        {
            var button = new Button
            {
                Content = option.Label,
                Style = option.Primary ? Theme.PrimaryButton : Theme.SecondaryButton,
                Margin = new Thickness(0, 0, 8, 6)
            };
            button.Click += (_, _) =>
            {
                foreach (var b in row.Children.OfType<Button>()) b.IsEnabled = false;
                answer.TrySetResult(option);
            };
            row.Children.Add(button);
        }
        Append(row);

        // Teclado: o primeiro botão já nasce com o foco, então Enter responde e Tab troca de opção (sem precisar do mouse).
        _ = row.Dispatcher.BeginInvoke(() => row.Children.OfType<Button>().FirstOrDefault(b => b.IsEnabled)?.Focus(),
            System.Windows.Threading.DispatcherPriority.Loaded);

        // A pergunta pode ser retirada (janela fechando, ou tempo de espera esgotado): os botões saem da tela.
        using var registration = both.Token.Register(() => answer.TrySetCanceled(both.Token));
        ChatButton<T> chosen;
        try { chosen = await answer.Task; }
        catch (OperationCanceledException) { Remove(row); throw; }

        Remove(row);
        AddBubble(fromComputer: false, out var reply);
        reply.Text = chosen.Label;
        return chosen.Value;
    }

    /// <summary>O cartão de conclusão: título colorido pelo tom e as linhas de detalhe.</summary>
    public async Task ShowCardAsync(ChatMessage message)
    {
        DimPrevious();
        var color = message.Tone switch
        {
            ChatTone.Good => Theme.Good,
            ChatTone.Problem => Theme.Problem,
            ChatTone.Error => Theme.Warning,
            _ => Theme.Neutral
        };

        var body = new StackPanel();
        var card = new Border
        {
            Background = Theme.Surface,
            BorderBrush = color,
            BorderThickness = new Thickness(4, 0, 0, 0),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 12, 16, 14),
            Margin = new Thickness(Indent, 4, 0, 12),
            MaxWidth = 480,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = body
        };
        Append(card);
        if (message.Keep) _pinned.Add(card);

        var headline = new TextBlock { FontWeight = FontWeights.SemiBold, FontSize = 16, Foreground = color, TextWrapping = TextWrapping.Wrap };
        body.Children.Add(headline);
        await StreamAsync(headline, message.Text);

        var rest = new List<string>();
        if (!string.IsNullOrWhiteSpace(message.Detail)) rest.Add(message.Detail);
        rest.AddRange(message.Lines ?? []);
        foreach (var line in rest)
        {
            var block = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Foreground = Theme.Text };
            body.Children.Add(block);
            await StreamAsync(block, line);
        }
        if (message.CopyText is { } note) body.Children.Add(CopyButton(note, message.CopyLabel ?? GuidedSpeech.CopySummary));
        SmoothScroll.ToEnd(scroll);
    }

    /// <summary>"Copiar resumo": põe o texto na área de transferência e diz o que aconteceu (ela pode estar em uso por outro programa).</summary>
    private static Button CopyButton(string note, string label)
    {
        var button = new Button
        {
            Content = label, Style = Theme.SecondaryButton,
            Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(button, "btn-copy-summary");
        button.Click += (_, _) =>
        {
            try { Clipboard.SetText(note); button.Content = GuidedSpeech.Copied; }
            catch (System.Runtime.InteropServices.ExternalException) { button.Content = GuidedSpeech.CouldNotCopy; }
        };
        return button;
    }

    /// <summary>
    /// A tela de avaliação do atendimento: cinco estrelas, um comentário e "Concluir atendimento". Tudo opcional.
    /// Depois do clique o cartão some e a escolha vira uma bolha do usuário, como nas outras perguntas.
    /// </summary>
    public async Task<ServiceFeedback> AskFeedbackAsync(CancellationToken cancellationToken = default)
    {
        using var both = CancellationTokenSource.CreateLinkedTokenSource(closing, cancellationToken);
        var typing = ShowTyping();
        await WaitAsync(pacing.Thinking(GuidedSpeech.FeedbackTitle));
        await SpeakAsync(typing, GuidedSpeech.FeedbackTitle);

        var rating = 0;
        var stars = new List<Button>();
        var starRow = new StackPanel { Orientation = Orientation.Horizontal };
        for (var i = 1; i <= 5; i++)
        {
            var value = i;
            var star = new Button
            {
                Content = "☆",
                Style = Theme.StarButton,
                ToolTip = value == 1 ? "1 estrela" : $"{value} estrelas"
            };
            System.Windows.Automation.AutomationProperties.SetName(star, value == 1 ? "1 estrela" : $"{value} estrelas");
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
            Style = Theme.CommentBox,
            MinHeight = 64,
            MaxLength = ServiceFeedback.MaxCommentLength,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 4, 0, 0)
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(comment, "feedback-comment");

        var finish = new Button
        {
            Content = GuidedSpeech.Finish,
            Style = Theme.PrimaryButton,
            Margin = new Thickness(0, 12, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(finish, "btn-finish");

        var body = new StackPanel();
        body.Children.Add(starRow);
        body.Children.Add(new TextBlock { Text = GuidedSpeech.FeedbackComment, Margin = new Thickness(0, 10, 0, 0), Foreground = Theme.TextMuted });
        body.Children.Add(comment);
        body.Children.Add(new TextBlock { Text = GuidedSpeech.FeedbackInfo, FontSize = 12, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap, Foreground = Theme.TextMuted });
        body.Children.Add(finish);

        var card = new Border
        {
            Background = Theme.Surface,
            BorderBrush = Theme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 12, 16, 14),
            Margin = new Thickness(Indent, 4, 0, 12),
            MaxWidth = 480,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = body
        };
        Append(card);

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        finish.Click += (_, _) => done.TrySetResult();
        using var registration = both.Token.Register(() => done.TrySetCanceled(both.Token));
        try { await done.Task; }
        catch (OperationCanceledException) { Remove(card); throw; }

        var feedback = ServiceFeedback.Create(rating == 0 ? null : rating, comment.Text);
        Remove(card);

        AddBubble(fromComputer: false, out var reply);
        reply.Text = feedback.IsEmpty
            ? GuidedSpeech.Finish
            : string.Join("  ", new[] { feedback.Rating is { } r ? new string('★', r) + new string('☆', 5 - r) : null, feedback.Comment }.Where(t => t is not null));
        return feedback;
    }

    /// <summary>
    /// Pergunta "quais?": o computador pergunta, aparece uma lista com caixas de seleção (e "Marcar todas"), "Continuar" só
    /// fica ativo com pelo menos uma marcada, e a resposta vira uma bolha do usuário com os nomes escolhidos.
    /// </summary>
    public async Task<IReadOnlyList<Choice>?> AskManyAsync(string text, IReadOnlyList<Choice> options, CancellationToken cancellationToken = default)
    {
        using var both = CancellationTokenSource.CreateLinkedTokenSource(closing, cancellationToken);
        var typing = ShowTyping();
        await WaitAsync(pacing.Thinking(text));
        await SpeakAsync(typing, text);

        var boxes = new List<(CheckBox Box, Choice Option)>();
        var list = new StackPanel();
        foreach (var option in options)
        {
            var box = new CheckBox { Content = option.Label, Foreground = Theme.Text, FontSize = 14, Margin = new Thickness(0, 3, 0, 3) };
            System.Windows.Automation.AutomationProperties.SetName(box, option.Label);
            boxes.Add((box, option));
            list.Children.Add(box);
        }

        var ok = new Button { Content = GuidedSpeech.Continue, Style = Theme.PrimaryButton, IsEnabled = false, Margin = new Thickness(0, 0, 8, 0) };
        var all = new Button { Content = GuidedSpeech.SelectAll, Style = Theme.SecondaryButton, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = GuidedSpeech.Cancel, Style = Theme.SecondaryButton };
        System.Windows.Automation.AutomationProperties.SetAutomationId(ok, "btn-many-ok");
        System.Windows.Automation.AutomationProperties.SetAutomationId(all, "btn-many-all");
        void Refresh() => ok.IsEnabled = boxes.Any(b => b.Box.IsChecked == true);
        foreach (var (box, _) in boxes) { box.Checked += (_, _) => Refresh(); box.Unchecked += (_, _) => Refresh(); }
        all.Click += (_, _) => { foreach (var (box, _) in boxes) box.IsChecked = true; };

        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var button in new[] { ok, all, cancel }) { button.Margin = new Thickness(0, 0, 8, 6); buttons.Children.Add(button); }
        var body = new StackPanel();
        body.Children.Add(list);
        body.Children.Add(buttons);

        var card = new Border
        {
            Background = Theme.Surface, BorderBrush = Theme.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 12, 16, 8), Margin = new Thickness(Indent, 4, 0, 12), MaxWidth = 480,
            HorizontalAlignment = HorizontalAlignment.Left, Child = body
        };
        Append(card);

        var done = new TaskCompletionSource<IReadOnlyList<Choice>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        ok.Click += (_, _) => done.TrySetResult([.. boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Option)]);
        cancel.Click += (_, _) => done.TrySetResult(null);
        using var registration = both.Token.Register(() => done.TrySetCanceled(both.Token));
        IReadOnlyList<Choice>? chosen;
        try { chosen = await done.Task; }
        catch (OperationCanceledException) { Remove(card); throw; }

        Remove(card);
        AddBubble(fromComputer: false, out var reply);
        reply.Text = chosen is null ? GuidedSpeech.Cancel : string.Join(", ", chosen.Select(c => c.Label));
        return chosen;
    }

    /// <summary>
    /// Pede um texto: o computador pergunta, aparece uma caixa (mascarada quando é senha) com "Continuar" e "Cancelar", e a
    /// resposta vira uma bolha do usuário (a senha só como pontinhos). Aqui o texto não é guardado em lugar nenhum.
    /// </summary>
    public async Task<string?> AskTextAsync(TextPrompt prompt, CancellationToken cancellationToken = default)
    {
        using var both = CancellationTokenSource.CreateLinkedTokenSource(closing, cancellationToken);
        var typing = ShowTyping();
        await WaitAsync(pacing.Thinking(prompt.Question));
        await SpeakAsync(typing, prompt.Question);

        Control input;
        Func<string> read;
        Action<Action> onChanged;
        if (prompt.Secret)
        {
            var box = new PasswordBox
            {
                Padding = new Thickness(8, 6, 8, 6), FontSize = 14, BorderBrush = Theme.Border, Background = Theme.Surface,
                Foreground = Theme.Text, MaxLength = 128
            };
            (input, read, onChanged) = (box, () => box.Password, changed => box.PasswordChanged += (_, _) => changed());
        }
        else
        {
            var box = new TextBox { Style = Theme.CommentBox, MaxLength = 253, FontSize = 14 };
            (input, read, onChanged) = (box, () => box.Text, changed => box.TextChanged += (_, _) => changed());
        }
        System.Windows.Automation.AutomationProperties.SetAutomationId(input, prompt.Secret ? "text-secret" : "text-input");
        System.Windows.Automation.AutomationProperties.SetName(input, prompt.Question);

        var ok = new Button { Content = GuidedSpeech.Continue, Style = Theme.PrimaryButton, IsEnabled = false, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = GuidedSpeech.Cancel, Style = Theme.SecondaryButton };
        System.Windows.Automation.AutomationProperties.SetAutomationId(ok, "btn-text-ok");
        onChanged(() => ok.IsEnabled = read().Trim().Length > 0);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var body = new StackPanel();
        body.Children.Add(input);
        if (prompt.Hint is { Length: > 0 } hint && !prompt.Secret)
            body.Children.Add(new TextBlock { Text = $"Exemplo: {hint}", FontSize = 12, Margin = new Thickness(0, 6, 0, 0), Foreground = Theme.TextMuted });
        body.Children.Add(buttons);

        var card = new Border
        {
            Background = Theme.Surface, BorderBrush = Theme.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 12, 16, 14), Margin = new Thickness(Indent, 4, 0, 12), MaxWidth = 480,
            HorizontalAlignment = HorizontalAlignment.Left, Child = body
        };
        Append(card);
        _ = input.Dispatcher.BeginInvoke(() => input.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);

        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        ok.Click += (_, _) => done.TrySetResult(prompt.Secret ? read() : read().Trim());
        cancel.Click += (_, _) => done.TrySetResult(null);
        input.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter && ok.IsEnabled) ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        using var registration = both.Token.Register(() => done.TrySetCanceled(both.Token));
        string? text;
        try { text = await done.Task; }
        catch (OperationCanceledException) { Remove(card); throw; }

        Remove(card);
        AddBubble(fromComputer: false, out var reply);
        reply.Text = text is null ? GuidedSpeech.Cancel : prompt.Secret ? new string('•', Math.Min(text.Length, 12)) : text;
        return text;
    }

    /// <summary>
    /// Um comando que a automação acabou de dar: a fala (digitada como as outras) e, dentro da MESMA bolha, um "Ver mais"
    /// que abre o que ele faz, por que agora, o que reduz, como desfazer e o equivalente técnico (só para o técnico ler).
    /// </summary>
    public async Task ShowExplanationAsync(string title, StepNote note, string? transcript = null)
    {
        DimPrevious();
        var bubble = ShowTyping();
        await WaitAsync(pacing.Thinking(title));

        var headline = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Theme.Text };
        var details = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
        void Line(string label, string text, bool mono = false)
        {
            details.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, FontSize = 12, Margin = new Thickness(0, 6, 0, 0), Foreground = Theme.TextMuted });
            details.Children.Add(new TextBlock
            {
                Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Theme.Text, FontSize = mono ? 12 : 13,
                FontFamily = mono ? new FontFamily("Consolas") : new TextBlock().FontFamily
            });
        }
        Line(GuidedSpeech.WhatItDoes, note.What);
        Line(GuidedSpeech.WhyNow, note.Why);
        Line(GuidedSpeech.WhatItLowers, note.Lowers);
        Line(GuidedSpeech.HowToUndo, note.Undo);
        // "Terminal": o comando equivalente e o que foi conferido. Cores fixas, para parecer um terminal nos dois temas.
        if ((transcript ?? (note.Equivalent is { Length: > 0 } e ? $"> {e}" : null)) is { } terminal)
            details.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x0C, 0x0C, 0x0C)), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 10, 0, 0),
                Child = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = GuidedSpeech.Equivalent.ToLowerInvariant(), FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x8A)) },
                        new TextBox
                        {
                            Text = terminal, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0),
                            Background = Brushes.Transparent, Foreground = new SolidColorBrush(Color.FromRgb(0xD6, 0xE8, 0xD6)),
                            FontFamily = new FontFamily("Consolas"), FontSize = 12
                        }
                    }
                }
            });

        var toggle = new Button
        {
            Content = GuidedSpeech.SeeMore, Style = Theme.SecondaryButton, FontSize = 12, Padding = new Thickness(10, 3, 10, 3),
            Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(toggle, "btn-see-more");
        toggle.Click += (_, _) =>
        {
            var open = details.Visibility != Visibility.Visible;
            details.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            toggle.Content = open ? GuidedSpeech.SeeLess : GuidedSpeech.SeeMore;
            SmoothScroll.ToEnd(scroll);
        };

        var content = new StackPanel();
        content.Children.Add(headline);
        content.Children.Add(toggle);
        content.Children.Add(details);
        bubble.Child = content;
        await StreamAsync(headline, title);
    }

    private readonly HashSet<UIElement> _pinned = [];

    /// <summary>Solta os cartões fixos (a senha gerada some da tela): chamado quando a pessoa vai escolher outra ajuda.</summary>
    public void ClearPinned()
    {
        foreach (var card in _pinned) chat.Children.Remove(card);
        _pinned.Clear();
    }

    /// <summary>Tudo o que já está na conversa fica mais apagado quando uma fala nova chega.</summary>
    private void DimPrevious()
    {
        foreach (var child in chat.Children.Cast<UIElement>().Where(c => !_pinned.Contains(c)))
        {
            // A fala do computador vem dentro de uma linha com o avatar; a bolha fica guardada no Tag da linha.
            var border = child as Border ?? (child as FrameworkElement)?.Tag as Border;
            if (border is not null) Motion.Dim(border.Child);
        }
    }

    /// <summary>Recuo das respostas e cartões, para alinharem com as bolhas do computador (largura do avatar + espaço).</summary>
    private const double Indent = AvatarSize + 8;
    private const double AvatarSize = 30;

    // Ícone de impressora da fonte de símbolos do Windows (Segoe MDL2 Assets).
    private const string PrinterGlyph = "\uE749";

    /// <summary>
    /// Quantas mensagens ficam visíveis ao mesmo tempo: as três anteriores e a atual. Quando chega a quinta, a mais
    /// antiga sai. Isto é um acompanhamento do que está acontecendo, não um histórico de conversa.
    /// </summary>
    public const int MaxVisibleMessages = 4;

    private void Append(FrameworkElement element)
    {
        chat.Children.Add(element);
        // As mensagens fixas (a senha gerada, que aparece uma vez só) não contam e não saem: só as outras vão sumindo.
        while (chat.Children.Cast<UIElement>().Where(c => !_pinned.Contains(c)).ToList() is { Count: > MaxVisibleMessages } removable)
            chat.Children.Remove(removable[0]);
        Motion.Enter(element);
        SmoothScroll.ToEnd(scroll);
    }

    /// <summary>A fala do computador entra na conversa ao lado do avatar; a do usuário entra sozinha, à direita.</summary>
    private void AppendBubble(Border bubble, bool fromComputer)
    {
        if (!fromComputer)
        {
            Append(bubble);
            return;
        }

        var line = new DockPanel { Margin = new Thickness(0, 0, 0, 8), HorizontalAlignment = HorizontalAlignment.Left, Tag = bubble };
        line.Children.Add(Avatar());
        line.Children.Add(bubble);
        Append(line);
    }

    private static Border Avatar() => new()
    {
        Width = AvatarSize,
        Height = AvatarSize,
        CornerRadius = new CornerRadius(AvatarSize / 2),
        Background = Theme.Primary,
        Margin = new Thickness(0, 0, 8, 0),
        VerticalAlignment = VerticalAlignment.Top,
        Child = new TextBlock
        {
            Text = PrinterGlyph,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 14,
            Foreground = Theme.OnPrimary,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        }
    };

    // O canto do lado de quem fala fica mais fechado, como a "ponta" de um balão de conversa.
    private static Border BubbleShell(bool fromComputer) => new()
    {
        Background = fromComputer ? Theme.Glass : Theme.Primary,
        BorderBrush = Theme.GlassBorder,
        BorderThickness = new Thickness(fromComputer ? 1 : 0),
        CornerRadius = fromComputer ? new CornerRadius(4, 14, 14, 14) : new CornerRadius(14, 4, 14, 14),
        Padding = new Thickness(14, 9, 14, 9),
        Margin = new Thickness(0, 0, 0, fromComputer ? 0 : 8),
        MaxWidth = 420,
        HorizontalAlignment = fromComputer ? HorizontalAlignment.Left : HorizontalAlignment.Right
    };
}
