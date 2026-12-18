namespace AutomationPlatform.Server.Api.Analysis;

/// <summary>O período logo antes do escolhido, com o mesmo número de dias, e quantos atendimentos teve.</summary>
public sealed record PreviousPeriod(DateOnly From, DateOnly To, int Total, int Resolved);

public static class PeriodMath
{
    /// <summary>
    /// O recorte de mesmo tamanho que termina um dia antes do início de <paramref name="from"/>.
    /// Ex.: 10 a 23 (14 dias) → 26 a 9 do mês anterior (14 dias). Sem as duas datas não há com o que comparar.
    /// </summary>
    public static (DateOnly From, DateOnly To)? Previous(DateOnly? from, DateOnly? to)
    {
        if (from is not { } start || to is not { } end || end < start) return null;
        var days = end.DayNumber - start.DayNumber + 1;
        var previousEnd = start.AddDays(-1);
        return (previousEnd.AddDays(-(days - 1)), previousEnd);
    }
}
