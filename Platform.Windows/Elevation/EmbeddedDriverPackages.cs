using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using AutomationPlatform.Diagnostics.Printing.Drivers;

namespace AutomationPlatform.Platform.Windows.Elevation;

/// <summary>
/// Os arquivos de pacote de driver que vieram DENTRO do exe (publicado com <c>-p:AutomaxionDrivers=&lt;pasta&gt;</c>). Uma porta
/// pequena, para os testes usarem arquivos em memória.
/// </summary>
public interface IEmbeddedPackageFiles
{
    /// <summary>Os arquivos do pacote da pasta <paramref name="folder"/>, com o caminho relativo a ela; vazio = não está embutido.</summary>
    IReadOnlyList<string> List(string folder);

    Stream Open(string folder, string relativePath);
}

/// <summary>Os recursos do exe com o nome <c>drivers/&lt;pasta do modelo&gt;/&lt;caminho relativo&gt;</c> (ver o csproj do Host.Desktop).</summary>
public sealed class ManifestPackageFiles(Assembly? assembly) : IEmbeddedPackageFiles
{
    public IReadOnlyList<string> List(string folder)
    {
        if (assembly is null) return [];
        var prefix = Prefix(folder);
        return assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal))
            .Select(n => n[prefix.Length..].Replace('/', Path.DirectorySeparatorChar))
            .ToList();
    }

    public Stream Open(string folder, string relativePath) =>
        assembly?.GetManifestResourceStream(Prefix(folder) + relativePath.Replace(Path.DirectorySeparatorChar, '/'))
        ?? throw new FileNotFoundException($"o arquivo '{relativePath}' não está embutido no exe.");

    private static string Prefix(string folder) => $"drivers/{folder}/";
}

/// <summary>Cria e apaga a pasta temporária onde o pacote embutido é extraído. Os testes usam uma pasta comum.</summary>
public interface IProtectedFolderFactory
{
    /// <summary>Cria uma pasta NOVA (nunca reaproveita uma que já existe) e devolve o caminho completo.</summary>
    string Create();

    void Delete(string path);
}

/// <summary>
/// A versão real: <c>%ProgramData%\Automaxion-driver-&lt;guid&gt;</c>, criada já com permissão só para Sistema e Administradores
/// e com a herança desligada (o <c>ProgramData</c> dá escrita a Usuários nas subpastas por herança). Se a pasta já existir, ou
/// se o dono não for Administradores/Sistema depois de criar, recusa: ninguém consegue preparar a pasta antes.
/// </summary>
public sealed class WindowsProtectedFolderFactory : IProtectedFolderFactory
{
    private static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier System = new(WellKnownSidType.LocalSystemSid, null);

    public string Create()
    {
        var parent = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var path = Path.Combine(parent, "Automaxion-driver-" + Guid.NewGuid().ToString("N"));
        if (Directory.Exists(path)) throw new InvalidDataException($"a pasta '{path}' já existia.");

        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var sid in new[] { System, Admins })
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        security.SetOwner(Admins);
        new DirectoryInfo(path).Create(security);

        var owner = new DirectoryInfo(path).GetAccessControl().GetOwner(typeof(SecurityIdentifier));
        if (owner != Admins && owner != System)
        {
            Delete(path);
            throw new InvalidDataException($"a pasta '{path}' não pertence aos administradores.");
        }
        return path;
    }

    public void Delete(string path) => Directory.Delete(path, recursive: true);
}

/// <summary>
/// Tira de dentro do exe só o pacote pedido, para uma pasta nova e protegida. O Windows só instala driver a partir de arquivos
/// no disco (o <c>pnputil</c> lê o .inf, confere o .cat e copia as DLLs), por isso a extração; quem confere a pasta e a
/// assinatura depois é o mesmo caminho da pasta <c>drivers\</c> ao lado do executor.
/// </summary>
public sealed class EmbeddedDriverPackageExtractor(IEmbeddedPackageFiles files, IProtectedFolderFactory folders)
{
    /// <summary>
    /// A pasta com <c>&lt;Folder&gt;\...</c> do pacote, apagada no <c>Dispose</c>; null = o pacote não está embutido.
    /// <para><see cref="InvalidDataException"/> = recusado (caminho fora da pasta, pasta que já existia); <see cref="IOException"/>
    /// = o disco falhou. Nos dois casos a pasta já foi apagada.</para>
    /// </summary>
    public ExtractedPackage? Extract(DriverPackage package)
    {
        var names = files.List(package.Folder);
        if (names.Count == 0) return null;

        var root = Path.GetFullPath(folders.Create());
        try
        {
            // O total de verdade, para a porcentagem da tela ser a dos bytes já gravados (não um palpite).
            long total = 0, written = 0, lastReported = 0;
            foreach (var name in names)
                using (var probe = files.Open(package.Folder, name)) total += probe.CanSeek ? probe.Length : 0;
            ElevatedActivity.Report(ActivityStage.Package, $"Tirando o pacote do driver de dentro do Automaxion ({total / (1024 * 1024)} MB)…");

            var packageRoot = Path.Combine(root, package.Folder) + Path.DirectorySeparatorChar;
            var buffer = new byte[1 << 20];
            foreach (var name in names)
            {
                if (!IsPlainRelative(name)) throw new InvalidDataException($"o arquivo embutido '{name}' tem um caminho que não é aceito.");
                var destination = Path.GetFullPath(Path.Combine(packageRoot, name));
                if (!destination.StartsWith(packageRoot, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"o arquivo embutido '{name}' sairia da pasta do pacote.");

                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                using var source = files.Open(package.Folder, name);
                using var target = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);   // nunca sobrescreve
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    target.Write(buffer, 0, read);
                    written += read;
                    if (total > 0 && written - lastReported >= (1 << 20))
                    {
                        lastReported = written;
                        ElevatedActivity.ReportFraction(ActivityStage.Package, (double)written / total);
                    }
                }
            }
            if (total > 0) ElevatedActivity.ReportFraction(ActivityStage.Package, 1);
            return new ExtractedPackage(root, folders);
        }
        catch
        {
            TryDelete(folders, root);
            throw;
        }
    }

    /// <summary>Só caminho relativo simples: sem raiz, sem unidade, sem "..", sem trecho vazio.</summary>
    private static bool IsPlainRelative(string path) =>
        path.Length > 0 && !Path.IsPathRooted(path) && !path.Contains(':')
        && path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).All(p => p.Length > 0 && p != "." && p != "..");

    internal static void TryDelete(IProtectedFolderFactory folders, string path)
    {
        try { folders.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>O pacote extraído. <see cref="Root"/> faz o papel da pasta <c>drivers\</c>; o <c>Dispose</c> apaga tudo.</summary>
public sealed class ExtractedPackage(string root, IProtectedFolderFactory folders) : IDisposable
{
    public string Root { get; } = root;

    /// <summary>Se apagar falhar, o resultado da ação não muda; a pasta continua protegida.</summary>
    public void Dispose() => EmbeddedDriverPackageExtractor.TryDelete(folders, Root);
}
