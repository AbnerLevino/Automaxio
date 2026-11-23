namespace AutomationPlatform.Server.Api;

/// <summary>Configuração do servidor (seção "Painel" do appsettings).</summary>
public sealed class PainelOptions
{
    /// <summary>Onde fica o arquivo do banco SQLite, relativo à pasta do servidor.</summary>
    public string DatabasePath { get; set; } = "App_Data/painel.db";

    public int HttpPort { get; set; } = 5180;
    public int HttpsPort { get; set; } = 7180;

    /// <summary>false (padrão) = só esta máquina acessa. true = máquinas da rede local também (só HTTPS, salvo a opção abaixo).</summary>
    public bool ListenOnNetwork { get; set; }

    /// <summary>
    /// Só para desenvolvimento: aceita HTTP sem criptografia vindo da rede. Fica avisado no log e no painel,
    /// no mesmo espírito do AUTOMAXION_DEV_ELEVATED. Nunca use fora de uma rede de teste sua.
    /// </summary>
    public bool AllowHttpOnNetwork { get; set; }

    /// <summary>Janela para considerar um chamado "repetido" (mesma impressora, mesma máquina).</summary>
    public int RepeatWindowDays { get; set; } = 30;
}
