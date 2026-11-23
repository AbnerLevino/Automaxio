namespace AutomationPlatform.Tools.DemoSeeder;

/// <summary>
/// Relógio que começa no passado e anda alguns segundos a cada leitura, como se a pessoa lesse e respondesse na tela.
/// Assim a linha do tempo do relatório fica com a cara de um atendimento de verdade, e não com tudo no mesmo instante.
/// Os passos ficam bem abaixo de 1 minuto: a confirmação nunca "demora" a ponto de o pipeline reconferir a condição.
/// </summary>
public sealed class SteppingClock(DateTimeOffset start, int seed) : TimeProvider
{
    private readonly Random _random = new(seed);
    private readonly object _gate = new();
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate) return _now += TimeSpan.FromMilliseconds(_random.Next(1500, 7000));
    }

    /// <summary>Pula o tempo de uma vez (ex.: os 15 minutos sem resposta de um abandono).</summary>
    public void Advance(TimeSpan by)
    {
        lock (_gate) _now += by;
    }
}
