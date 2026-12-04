namespace RelaySetting.Engine;

/// <summary>
/// IEC 60255 反时限曲线时间计算。
/// t = TMS * A / ((I/Ip)^alpha - 1)；定时限 t = TMS（秒）。
/// 前端 curves.js 使用完全相同的常数与公式绘制配合曲线。
/// </summary>
public static class CurveMath
{
    public sealed record CurveConstants(double A, double Alpha, string Label);

    public static CurveConstants Constants(CurveKind kind) => kind switch
    {
        CurveKind.StandardInverse => new(0.14, 0.02, "标准反时限 SI (IEC)"),
        CurveKind.VeryInverse => new(13.5, 1.0, "非常反时限 VI (IEC)"),
        CurveKind.ExtremelyInverse => new(80.0, 2.0, "极度反时限 EI (IEC)"),
        CurveKind.LongTimeInverse => new(120.0, 1.0, "长时反时限 LTI (IEC)"),
        CurveKind.DefiniteTime => new(1.0, 0.0, "定时限 DT"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary>继电器在电流 I（与 PickupA 同一电压侧的一次安培值）下的动作时间 s。</summary>
    public static double TripSeconds(CurveKind kind, double tms, double currentA, double pickupA)
    {
        if (pickupA <= 0) return double.PositiveInfinity;
        if (kind == CurveKind.DefiniteTime) return Math.Max(0, tms);
        var c = Constants(kind);
        double r = currentA / pickupA;
        if (r <= 1.000001) return double.PositiveInfinity; // 未启动
        double denom = Math.Pow(r, c.Alpha) - 1.0;
        if (denom <= 1e-12) return double.PositiveInfinity;
        return tms * c.A / denom;
    }

    /// <summary>
    /// 反解：要求在 currentA 处动作时间为 targetSeconds 时所需的 TMS。
    /// 定时限直接返回 targetSeconds。
    /// </summary>
    public static double RequiredTms(CurveKind kind, double targetSeconds, double currentA, double pickupA)
    {
        if (kind == CurveKind.DefiniteTime) return targetSeconds;
        var c = Constants(kind);
        double r = currentA / pickupA;
        if (r <= 1.000001) return double.PositiveInfinity;
        double denom = Math.Pow(r, c.Alpha) - 1.0;
        return targetSeconds * denom / c.A;
    }

    /// <summary>把 TMS 向上取整到步长（并限制在 [min, max] 由调用方处理）。</summary>
    public static double RoundUpToStep(double value, double step)
    {
        if (step <= 0) return Math.Round(value, 4);
        return Math.Ceiling(value / step - 1e-9) * step;
    }

    /// <summary>曲线在给定时间下对应的启动电流倍数（绘图/反解用）。</summary>
    public static double CurrentMultipleForTime(CurveKind kind, double tms, double seconds)
    {
        if (kind == CurveKind.DefiniteTime) return double.NaN;
        var c = Constants(kind);
        double denom = tms * c.A / seconds;
        return Math.Pow(1.0 + denom, 1.0 / c.Alpha);
    }
}
