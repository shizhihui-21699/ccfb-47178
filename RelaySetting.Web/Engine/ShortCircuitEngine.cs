using System.Numerics;

namespace RelaySetting.Engine;

/// <summary>一个母线在某一运行方式下的短路计算结果（标幺值基准 S_B=100MVA）。</summary>
public sealed class BusSc
{
    public required string BusId { get; init; }
    public Complex Z1 { get; init; }
    public Complex Z2 { get; init; }
    public Complex Z0 { get; init; }

    /// <summary>三相短路电流标幺值（已乘电压系数 c，即 c/|Z1|）。</summary>
    public double I3Pu { get; init; }
    /// <summary>单相接地故障电流（3I0=3I1）标幺值（已乘 c）。</summary>
    public double ISlgPu { get; init; }

    public double I3Ka { get; init; }
    public double ISlgKa { get; init; }

    /// <summary>折算到本母线电压级的正序阻抗欧姆值。</summary>
    public double Z1Ohm { get; init; }
    public double Z0Ohm { get; init; }
}

public sealed class ScResult
{
    public required Dictionary<string, BusSc> Max { get; init; }
    public required Dictionary<string, BusSc> Min { get; init; }
    public double BaseMva { get; init; } = 100;

    public double IBaseA(double voltageKv) =>
        BaseMva * 1e6 / (Math.Sqrt(3.0) * voltageKv * 1e3);

    public static double ZBaseOhm(double voltageKv, double baseMva = 100) =>
        voltageKv * voltageKv / baseMva;
}

/// <summary>
/// 对称分量法短路计算。
/// 正序/负序网络为辐射树串联阻抗求和；零序网络按变压器接线组别构造
/// （YNd/Dyn 的三角形侧对外部零序网络开路、接地星形侧经零序漏抗接零参考，
/// 接地变+中性点电阻构成零序对地通路），用节点导纳矩阵求解各点 Z0Σ。
/// </summary>
public sealed class ShortCircuitEngine
{
    public ScResult Calculate(Network net)
    {
        var max = BuildMode(net, maximum: true);
        var min = BuildMode(net, maximum: false);
        return new ScResult { Max = max, Min = min };
    }

    private static Dictionary<string, BusSc> BuildMode(Network net, bool maximum)
    {
        var opt = net.Options;
        double sb = opt.BaseMva;
        double c = maximum ? opt.CMax : opt.CMin;
        double ssc = maximum
            ? (net.Source?.SscMaxMva ?? 2000)
            : (net.Source?.SscMinMva ?? 600);

        var bus = net.Buses.ToDictionary(b => b.Id);
        var branchById = net.Branches.ToDictionary(b => b.Id);
        var incoming = new Dictionary<string, Branch>();   // ChildBusId -> branch
        foreach (var b in net.Branches)
        {
            if (!incoming.ContainsKey(b.ChildBusId)) incoming[b.ChildBusId] = b;
        }

        // 电源阻抗（标幺）
        var zs1 = new Complex(sb / ssc, 0);
        var zs2 = zs1 * (net.Source?.Z2Ratio ?? 1.0);
        var zs0Shunt = zs1 * (net.Source?.Z0Ratio ?? 1.0);

        // ---- 各母线正/负序串联阻抗（沿根→本母线路径累加） ----
        var z1Path = new Dictionary<string, Complex>();
        var z2Path = new Dictionary<string, Complex>();
        foreach (var b in net.Buses)
        {
            var z1 = zs1;
            var z2 = zs2;
            string? cur = b.Id;
            var guard = 0;
            while (cur != null && incoming.TryGetValue(cur, out var br) && guard++ < 64)
            {
                z1 += PositiveImpedancePu(br, bus[br.ParentBusId].VoltageKv, sb);
                z2 += NegativeImpedancePu(br, bus[br.ParentBusId].VoltageKv, sb);
                cur = br.ParentBusId;
            }
            z1Path[b.Id] = z1;
            z2Path[b.Id] = z2;
        }

        // ---- 零序节点导纳矩阵（地/零参考为 REF，不列入矩阵） ----
        var ids = net.Buses.Select(b => b.Id).ToList();
        var idx = ids.Select((id, i) => (id, i)).ToDictionary(t => t.id, t => t.i);
        int n = ids.Count;
        var y = new Complex[n, n];

        void AddAdmittance(string a, string? bBus, Complex z)
        {
            if (z.Magnitude < 1e-15) return;
            var ya = Complex.One / z;
            int ia = idx[a];
            if (bBus == null)
            {
                // 母线 -> 零参考
                y[ia, ia] += ya;
            }
            else
            {
                int ib = idx[bBus];
                y[ia, ia] += ya;
                y[ib, ib] += ya;
                y[ia, ib] -= ya;
                y[ib, ia] -= ya;
            }
        }

        // 电源系统零序对地通路（110kV 有效接地）
        if (net.Source != null && idx.ContainsKey(net.Source.BusId))
            AddAdmittance(net.Source.BusId, null, zs0Shunt);

        foreach (var br in net.Branches)
        {
            double uParent = bus[br.ParentBusId].VoltageKv;
            var z1t = PositiveImpedancePu(br, uParent, sb);
            string grp = (br.VectorGroup ?? "").ToUpperInvariant().Replace(" ", "");

            if (br.Kind.Equals("Transformer", StringComparison.OrdinalIgnoreCase))
            {
                var z0t = z1t * Math.Max(0.2, br.Z0Ratio);
                bool hvGroundedY = grp.StartsWith("YN") || grp.Contains("YND") || grp.Contains("YNY");
                bool lvGroundedY = grp.Contains("YN") || grp.Contains("DYN") || grp.EndsWith("YN0");

                if (grp is "YNyn0" or "YNYN0" or "YN/Yn" )
                {
                    // 两侧均接地星形：零序可串联穿过变压器
                    AddAdmittance(br.ParentBusId, br.ChildBusId, z0t);
                }
                else if (grp.Contains("DYN"))
                {
                    // Dyn：低压接地星形侧（Child）经零序漏抗接零参考，高压三角形侧外部零序开路
                    AddAdmittance(br.ChildBusId, null, z0t);
                }
                else if (grp.Contains("YND") || grp.StartsWith("YN"))
                {
                    // YNd：高压接地星形侧（Parent）经零序漏抗接零参考，低压三角形侧外部零序开路
                    AddAdmittance(br.ParentBusId, null, z0t);
                }
                else
                {
                    // 未知组别按低压接地、高压三角处理
                    AddAdmittance(br.ChildBusId, null, z0t);
                }
            }
            else
            {
                // 线路/电缆：零序串联
                var z0ohm = new Complex(br.R0OhmPerKm * br.LengthKm, br.X0OhmPerKm * br.LengthKm);
                var z0pu = z0ohm / new Complex(ScResult.ZBaseOhm(uParent, sb), 0);
                AddAdmittance(br.ParentBusId, br.ChildBusId, z0pu);
            }
        }

        // 接地变压器 / 中性点电阻等对地零序通路
        foreach (var sh in net.Shunts)
        {
            if (!idx.ContainsKey(sh.BusId)) continue;
            double u = bus[sh.BusId].VoltageKv;
            double z0OhmTotal = sh.Z0Ohm + 3.0 * sh.NeutralResistorOhm; // 中性点电阻按 3Rn
            var zpu = new Complex(z0OhmTotal / ScResult.ZBaseOhm(u, sb), 0);
            if (zpu.Magnitude > 1e-9) AddAdmittance(sh.BusId, null, zpu);
        }

        // 逐母线注入单位电流求 Z0Σ = V_F
        var z0Eq = new Dictionary<string, Complex>();
        for (int f = 0; f < n; f++)
        {
            var rhs = new Complex[n];
            rhs[f] = Complex.One;
            var x = SolveLinear(y, rhs);
            z0Eq[ids[f]] = x != null ? x[f] : new Complex(1e6, 0); // 零序开路（不接地系统）
        }

        // ---- 汇总各母线四种电流 ----
        var result = new Dictionary<string, BusSc>();
        foreach (var b in net.Buses)
        {
            var z1 = z1Path[b.Id];
            var z2 = z2Path[b.Id];
            var z0 = z0Eq[b.Id];

            double i3Pu = c / z1.Magnitude;
            double zSum0 = (z1 + z2 + z0).Magnitude;
            double iSlgPu = 3.0 * c / zSum0;

            double ib = sb * 1e6 / (Math.Sqrt(3.0) * b.VoltageKv * 1e3);
            double zb = ScResult.ZBaseOhm(b.VoltageKv, sb);

            result[b.Id] = new BusSc
            {
                BusId = b.Id,
                Z1 = z1,
                Z2 = z2,
                Z0 = z0,
                I3Pu = i3Pu,
                ISlgPu = iSlgPu,
                I3Ka = i3Pu * ib / 1000.0,
                ISlgKa = iSlgPu * ib / 1000.0,
                Z1Ohm = z1.Magnitude * zb,
                Z0Ohm = z0.Magnitude * zb,
            };
        }
        return result;
    }

    /// <summary>正序阻抗标幺值。</summary>
    private static Complex PositiveImpedancePu(Branch br, double voltageKv, double sb)
    {
        if (br.Kind.Equals("Transformer", StringComparison.OrdinalIgnoreCase))
        {
            double uk = br.UkPercent / 100.0;
            double z = uk * sb / Math.Max(0.01, br.SnMva);
            return new Complex(z, 0);
        }
        var zOhm = new Complex(
            br.R1OhmPerKm * br.LengthKm,
            br.X1OhmPerKm * br.LengthKm);
        return zOhm / new Complex(ScResult.ZBaseOhm(voltageKv, sb), 0);
    }

    /// <summary>负序阻抗：线路/变压器与正序相同；电源按 Z2Ratio。</summary>
    private static Complex NegativeImpedancePu(Branch br, double voltageKv, double sb)
        => PositiveImpedancePu(br, voltageKv, sb);

    /// <summary>复系数高斯消元（列主元）；奇异返回 null。</summary>
    private static Complex[]? SolveLinear(Complex[,] a, Complex[] b)
    {
        int n = b.Length;
        var m = new Complex[n, n + 1];
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < n; j++) m[i, j] = a[i, j];
            m[i, n] = b[i];
        }

        for (int col = 0; col < n; col++)
        {
            int pivot = col;
            double best = m[col, col].Magnitude;
            for (int r = col + 1; r < n; r++)
            {
                double mag = m[r, col].Magnitude;
                if (mag > best) { best = mag; pivot = r; }
            }
            if (best < 1e-11) return null;
            if (pivot != col)
            {
                for (int j = 0; j <= n; j++)
                    (m[col, j], m[pivot, j]) = (m[pivot, j], m[col, j]);
            }

            var piv = m[col, col];
            for (int r = col + 1; r < n; r++)
            {
                var factor = m[r, col] / piv;
                if (factor.Magnitude < 1e-15) continue;
                for (int j = col; j <= n; j++)
                    m[r, j] -= factor * m[col, j];
            }
        }

        var x = new Complex[n];
        for (int i = n - 1; i >= 0; i--)
        {
            var sum = m[i, n];
            for (int j = i + 1; j < n; j++) sum -= m[i, j] * x[j];
            x[i] = sum / m[i, i];
        }
        return x;
    }
}
