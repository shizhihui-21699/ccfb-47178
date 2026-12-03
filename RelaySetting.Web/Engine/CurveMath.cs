namespace RelaySetting.Engine;

/// <summary>
/// IEC 60255 / IEEE C37.112 反时限过流曲线。
/// t = TMS · f(I/Ip)，r = I/Ip ≤ 1 时保护不动作（返回 +∞）。
/// </summary>
public static class CurveMath
{
    public static readonly Dictionary<string, (double A, double B, double P)> Coeffs = new()
    {
        // 曲线类型 -> (常数 A, 底数/幂参数, 指数形式)
        // SI:  t = TMS * 0.14 / (r^0.02 - 1)
        // VI:  t = TMS * 13.5 / (r - 1)
        // EI:  t = TMS * 80  / (r^2 - 1)
        // LTI: t = TMS * 120 / (r - 1)
        ["SI"] = (0.14, 0.02, 0.0),   // P=0 表示 r^B
        ["VI"] = (13.5, 1.0, 1.0),    // P=1 表示 r^1
        ["EI"] = (80.0, 2.0, 1.0),
        ["LTI"] = (120.0, 1.0, 1.0),
    };

    public static double Factor(string curveType, double ratio)
    {
        if (ratio <= 1.000001) return double.PositiveInfinity;
        var key = Normalize(curveType);
        var (a, b, _) = Coeffs[key];
        double denom;
        if (key == "SI")
            denom = Math.Pow(ratio, b) - 1.0;          // r^0.02 - 1
        else
            denom = Math.Pow(ratio, b) - 1.0;          // VI/LTI: r^1-1；EI: r^2-1
        if (denom <= 1e-12) return double.PositiveInfinity;
        return a / denom;
    }

    /// <summary>动作时间 s。</summary>
    public static double Time(string curveType, double tms, double currentA, double pickupA)
    {
        if (pickupA <= 0) return double.PositiveInfinity;
        var f = Factor(curveType, currentA / pickupA);
        return double.IsPositiveInfinity(f) ? double.PositiveInfinity : tms * f;
    }

    public static string Normalize(string? curve)
    {
        var c = (curve ?? "SI").Trim().ToUpperInvariant();
        return c switch
        {
            "SI" or "NORMAL" or "STANDARD" or "标准" => "SI",
            "VI" or "VERY" or "非常" => "VI",
            "EI" or "EXTREMELY" or "极端" => "EI",
            "LTI" or "LONG" or "长时" => "LTI",
            _ => "SI",
        };
    }

    public static string DisplayName(string curve) => Normalize(curve) switch
    {
        "SI" => "标准反时限 SI",
        "VI" => "非常反时限 VI",
        "EI" => "极端反时限 EI",
        "LTI" => "长时反时限 LTI",
        _ => "标准反时限 SI",
    };
}
