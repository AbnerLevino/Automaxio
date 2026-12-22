using AutomationPlatform.Diagnostics.Printing.Identification;

namespace AutomationPlatform.Tests;

public class UsbIdentityTableTests
{
    private const string OneDevice = """
        { "version": 1, "devices": [
          { "vid": "04B8", "pid": "0202", "manufacturer": "Epson", "model": "TM-T20", "catalogId": "epson-tm-t20", "evidence": "coletado em atendimento, 2026-12-22" }
        ] }
        """;

    [Fact]
    public void A_tabela_embutida_comeca_vazia()
    {
        var table = UsbIdentityTable.Default;

        Assert.Equal(1, table.Version);
        Assert.Empty(table.Devices);
    }

    [Fact]
    public void Linha_valida_carrega_e_e_encontrada_sem_distinguir_caixa_ou_espaco()
    {
        var table = UsbIdentityTable.Parse(OneDevice);

        var found = table.Find("04b8", " 0202 ");

        Assert.NotNull(found);
        Assert.Equal("Epson", found.Manufacturer);
        Assert.Equal("TM-T20", found.Model);
        Assert.Equal("epson-tm-t20", found.CatalogId);
    }

    [Fact]
    public void Vid_pid_desconhecido_devolve_nulo_em_vez_de_lancar() =>
        Assert.Null(UsbIdentityTable.Parse(OneDevice).Find("FFFF", "FFFF"));

    [Fact]
    public void CatalogId_e_opcional()
    {
        var table = UsbIdentityTable.Parse(OneDevice.Replace("\"catalogId\": \"epson-tm-t20\", ", ""));

        Assert.Null(table.Find("04B8", "0202")!.CatalogId);
    }

    [Fact]
    public void Tabela_vazia_e_aceita()
    {
        Assert.Empty(UsbIdentityTable.Parse("""{ "version": 1, "devices": [] }""").Devices);
        Assert.Empty(UsbIdentityTable.Parse("""{ "version": 1 }""").Devices);
    }

    [Theory]
    [InlineData("4B8")]    // menos de 4 dígitos
    [InlineData("04B80")]  // mais de 4 dígitos
    [InlineData("ZZZZ")]   // não hexadecimal
    public void Vid_invalido_falha_ao_carregar(string invalidVid) =>
        Assert.Throws<InvalidDataException>(() => UsbIdentityTable.Parse(OneDevice.Replace("\"04B8\"", $"\"{invalidVid}\"")));

    [Fact]
    public void Pid_ausente_falha_ao_carregar() =>
        Assert.Throws<InvalidDataException>(() => UsbIdentityTable.Parse(OneDevice.Replace("\"pid\": \"0202\", ", "")));

    [Theory]
    [InlineData("\"Epson\"", "\"\"")]
    [InlineData("\"TM-T20\"", "\"  \"")]
    public void Campo_obrigatorio_vazio_falha_ao_carregar(string original, string blank) =>
        Assert.Throws<InvalidDataException>(() => UsbIdentityTable.Parse(OneDevice.Replace(original, blank)));

    [Fact]
    public void Evidence_ausente_falha_ao_carregar() =>
        Assert.Throws<InvalidDataException>(() =>
            UsbIdentityTable.Parse(OneDevice.Replace(", \"evidence\": \"coletado em atendimento, 2026-12-22\"", "")));

    [Fact]
    public void Vid_pid_repetido_falha_mesmo_com_caixa_diferente()
    {
        const string twoDevicesSameId = """
            { "version": 1, "devices": [
              { "vid": "04B8", "pid": "0202", "manufacturer": "Epson", "model": "TM-T20", "evidence": "a" },
              { "vid": "04b8", "pid": "0202", "manufacturer": "Epson", "model": "TM-T20 (outro)", "evidence": "b" }
            ] }
            """;

        Assert.Throws<InvalidDataException>(() => UsbIdentityTable.Parse(twoDevicesSameId));
    }

    [Fact]
    public void Json_quebrado_ou_sem_versao_falha()
    {
        Assert.Throws<InvalidDataException>(() => UsbIdentityTable.Parse("{ nao e json"));
        Assert.Throws<InvalidDataException>(() => UsbIdentityTable.Parse(OneDevice.Replace("\"version\": 1", "\"version\": 0")));
    }
}
