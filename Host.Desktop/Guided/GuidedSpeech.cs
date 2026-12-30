using AutomationPlatform.Contracts;
using AutomationPlatform.Diagnostics.Printing;

namespace AutomationPlatform.Host.Desktop.Guided;

/// <summary>O que o computador "fala" para cada evento, e os textos dos botões. Só texto: dá para testar.</summary>
public static class GuidedSpeech
{
    /// <summary>
    /// A linha que a tela mostra para um evento; null = o evento só atualiza o quadro, sem linha. A linguagem é a de
    /// quem não é técnico: as observações técnicas das verificações (<see cref="TechnicalNote"/>) não aparecem aqui.
    /// </summary>
    public static string? For(GuidedEvent e) => e switch
    {
        Narration n => n.Message,
        StepStarted s => StepText(s.Key, s.Label),
        // O comando com o "Ver mais" é falado e desenhado pela própria tela (ShowExplanationAsync), numa bolha só.
        CauseFound c => CauseWording.Plain(c.Code, c.PrinterName, c.Description),
        NoCauseFound n => n.Message,
        ActionFinished a => ActionText(a.Record),
        _ => null
    };

    private static string StepText(string key, string label) => key switch
    {
        "spooler" => "Verificando se o serviço de impressão do computador está funcionando.",
        "state" => "Vendo como estão as impressoras.",
        "queue" => "Procurando documentos travados esperando para imprimir.",
        "device" => "Conferindo se o computador reconhece a impressora.",
        "default" => "Conferindo qual impressora o computador usa como principal.",
        "port" => "Conferindo a ligação das impressoras com o computador.",
        _ => $"Verificando: {label}."
    };

    /// <summary>O resultado de uma ação em palavras simples. Uma ação recusada pelo usuário não gera linha.</summary>
    private static string? ActionText(ActionRecord r) => r.Status switch
    {
        ActionStatus.Resolved => $"Pronto! {Cap(r.VerificationDetail ?? r.Summary)}",
        ActionStatus.NotResolved => $"Não deu certo: {r.VerificationDetail ?? r.Summary}",
        ActionStatus.Inconclusive => Cap(r.VerificationDetail ?? r.Summary),
        ActionStatus.PreconditionFailed => $"Não foi preciso mudar nada: {r.PreconditionDetail ?? r.Summary}",
        ActionStatus.ExecutionFailed => $"Não consegui fazer isso: {r.ExecutionDetail ?? "o Windows não permitiu."}",
        ActionStatus.ElevationDenied => "Para continuar é preciso a aprovação de um administrador. Nada foi alterado.",
        _ => null
    };

    private static string Cap(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>O texto da pergunta de confirmação, com os avisos de administrador e de perda de dados quando couber.</summary>
    /// <param name="alreadyAdministrator">O programa já roda como administrador (exe "sempre administrador"): nenhum aviso do
    /// Windows vai aparecer, então dizer que "pode aparecer" seria falso.</param>
    public static string ConfirmText(ConfirmationPrompt prompt, bool alreadyAdministrator = false)
    {
        var text = prompt.Text;
        if (prompt.WarnsDataLoss)
            text += "\n\n• Atenção: isso pode apagar trabalhos de impressão que ainda não saíram.";
        if (prompt.MayNeedAdministrator && !alreadyAdministrator)
            text += (prompt.WarnsDataLoss ? "\n" : "\n\n")
                + "• Pode aparecer um aviso do Windows pedindo a aprovação de um administrador; se não for aprovado, nada será alterado.";
        return text;
    }

    public const string Yes = "Sim, pode fazer";
    public const string InstallDriver = "Instalar o driver";
    public const string NotNow = "Agora não";
    public const string Cancel = "Cancelar";
    public const string Done = "Já fiz";
    public const string CouldNot = "Não consegui";
    public const string Worked = "Sim";
    public const string StillBroken = "Não";
    public const string CannotTest = "Não consegui verificar";
    // Os botões do cartão "Voltou a imprimir?" do quadro de verificação.
    public const string PrintedFine = "Sim, saiu certo";
    public const string NotYet = "Ainda não";
    public const string PrintTestPage = "Imprimir uma página de teste";
    public const string CopySummary = "Copiar resumo para o suporte";
    public const string Copied = "Resumo copiado";
    public const string CouldNotCopy = "Não consegui copiar";
    public const string Continue = "Continuar";
    public const string SelectAll = "Marcar todas";
    public const string CopyData = "Copiar dados";
    public const string SeeMore = "Ver mais ▾";
    public const string SeeLess = "Ver menos ▴";
    public const string WhatItDoes = "O que faz";
    public const string WhyNow = "Por que agora";
    public const string WhatItLowers = "O que reduz";
    public const string HowToUndo = "Como desfazer";
    public const string Equivalent = "Comando equivalente (só para você entender; o programa não o executa como texto)";

    // Enquanto o relatório não for enviado a lugar nenhum, o texto não pode dizer que foi: só diz o que é verdade.
    public const string FeedbackTitle = "Como foi o atendimento?";
    public const string FeedbackInfo = "Sua avaliação e o resultado deste atendimento ficam registrados no relatório.";
    public const string FeedbackComment = "Comentário (opcional)";
    public const string Finish = "Concluir atendimento";
    public const string Closed = "Atendimento encerrado. Obrigado!";

    // O cartão "Sua impressora está no Windows".
    public const string PrinterInWindows = "Sua impressora está no Windows";
    public const string PrinterName = "Nome";
    public const string MakeDefault = "Usar como padrão";
    public const string AlreadyDefault = "Já é a impressora padrão.";
    public const string WindowsManagesDefault = "O Windows está escolhendo a impressora padrão sozinho e pode trocá-la depois.";
    public const string RenameNeedsAdministrator = "Mudar o nome vai pedir a aprovação de um administrador.";
    public const string SaveChanges = "Salvar alterações";
    public static string PrintTestPageOn(string printer) => $"Imprimir página de teste em \"{printer}\"";
    // Os botões da tela 4 (impressora pronta).
    public const string PrintTestLabel = "Imprimir etiqueta de teste";
    public const string SkipTest = "Pular o teste";
}

/// <summary>A regra do botão "Salvar alterações": só fica ativo se algo mudou em relação ao que o Windows mostrou. Pura, para testar sem janela.</summary>
public static class PrinterCardForm
{
    public static bool HasChanges(InstalledPrinterCard card, string? typedName, bool makeDefault) =>
        !string.Equals((typedName ?? "").Trim(), card.Name, StringComparison.Ordinal) || (makeDefault && !card.IsDefault);
}
