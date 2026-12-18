using AutomationPlatform.Diagnostics.Printing.Sharing;

namespace AutomationPlatform.Tests;

public class CatalogDocTests
{
    private static string RepoFile(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AutomationPlatform.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine([dir.FullName, .. parts]);
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n");

    [Fact]
    public void O_documento_do_catalogo_esta_em_dia_com_o_json()
    {
        var path = RepoFile("docs", "CATALOGO-COMPARTILHAMENTO.md");
        var expected = CatalogDoc.Render(KnowledgeTable.Default);

        // Para regerar depois de mudar o JSON: AUTOMAXION_UPDATE_DOCS=1 dotnet test Tests --filter CatalogDocTests
        if (Environment.GetEnvironmentVariable("AUTOMAXION_UPDATE_DOCS") == "1") File.WriteAllText(path, expected);

        Assert.True(File.Exists(path), "docs/CATALOGO-COMPARTILHAMENTO.md não existe: rode com AUTOMAXION_UPDATE_DOCS=1.");
        Assert.Equal(expected, Normalize(File.ReadAllText(path)));
    }

    [Fact]
    public void O_documento_lista_todos_os_comandos_e_todos_os_erros_com_risco()
    {
        var table = KnowledgeTable.Default;
        var text = CatalogDoc.Render(table);

        Assert.All(table.Steps.Keys, id => Assert.Contains($"### `{id}`", text));
        Assert.All(table.Errors, e => Assert.Contains($"`0x{e.Code:X8}`", text));
        Assert.Contains("risco **alto**", text);       // as correções aparecem com o risco, mesmo as de risco alto
        Assert.Contains("só documentado", text);       // e as que a automação ainda não executa
    }

    [Fact]
    public void O_documento_nao_traz_senha_fixa_nem_conta_de_administrador()
    {
        var text = CatalogDoc.Render(KnowledgeTable.Default);

        Assert.DoesNotContain("/pass:123", text);                   // o passo a passo manual usava senha 123: aqui a senha é sempre gerada
        Assert.DoesNotContain("net user suporte", text);
        Assert.DoesNotContain("Administradores", text);
        Assert.Contains("<senha-gerada>", text);
    }
}
