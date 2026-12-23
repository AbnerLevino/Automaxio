namespace AutomationPlatform.Tests;

/// <summary>
/// Os testes que desenham com WPF de verdade rodam um de cada vez: o processo só pode ter UMA <c>Application</c>, e os recursos do
/// tema pertencem à thread que a criou. Em paralelo, um teste usaria o tema criado pela thread do outro (e falharia só às vezes).
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WpfCollection
{
    public const string Name = "WPF";
}
