using System.Numerics;

namespace RelaySetting.Engine;

/// <summary>单个节点的短路电流计算结果（kA）。</summary>
public class NodeFaults
{
    public string NodeId { get; set; } = "";
    public string NodeName { get; set; } = "";
    public double VoltageKv { get; set; }
    /// <summary>最大运行方式三相短路电流（周期分量有效值）kA。</summary>
    public double I3phMaxKa { get; set; }
    /// <summary>最小运行方式三相短路电流 kA。</summary>
    public double I3phMinKa { get; set; }
    /// <summary>最小运行方式两相短路电流 kA（灵敏系数校核用）= √3/2·I3min。</summary>
    public double I2phMinKa { get; set; }
    /// <summary>最大运行方式单相接地故障电流（故障相）kA。</summary>
    public double I1phMaxKa { get; set; }
    /// <summary>最小运行方式单相接地故障电流 kA。</summary>
    public double I1phMinKa { get; set; }
    /// <summary>最大方式正序阻抗和（标幺，100MVA 基准）。</summary>
    public double Z1MaxPu { get; set; }
    /// <summary>单相接地回路阻抗模 |Z1+Z2+Z0|（最大方式）标幺。</summary>
    public double ZgMaxPu { get; set; }
}

/// <summary>辐射状网络拓扑树（以系统电源节点为根）。</summary>
public class RadialTree
{
    public string RootId { get; init; } = "";
    public Dictionary<string, List<EdgeRef>> Adj { get; } = new();
    /// <summary>nodeId -> (父节点, 连接边)。</summary>
    public Dictionary<string, (string Parent, EdgeRef Edge)> Parent { get; } = new();
    public HashSet<string> NodeIds { get; } = new();

    public IEnumerable<EdgeRef> Edges => Adj.Values.SelectMany(l => l);
}

public record EdgeRef
{
    public string Id { get; init; } = "";
    public string Kind { get; init; } = ""; // "line" | "transformer"
    public LineBranch? Line { get; init; }
    public TransformerBranch? Transformer { get; init; }
    public string OtherNodeId { get; init; } = "";
}

/// <summary>
/// 对称分量法短路计算。
/// 全部阻抗折算到 S_base=100MVA、各电压级平均额定电压 Uav 基准的标幺值；
/// 辐射网无需节点导纳求解，对每个故障点沿电源通路累加序阻抗即可。
/// 零序通路按接线组别规则在接地装置 / Dyn(YN) / YNd(delta) 边界终止
/// （辐射状配电网整定计算的通行简化）。
/// </summary>
public static class FaultCalculator
{
    public const double SBaseMva = 100.0;

    /// <summary>标称电压 -> 平均额定电压 Uav（kV）。0.4kV 低压级取 0.4。</summary>
    public static double UavKv(double nominalKv) => nominalKv <= 0.5 ? nominalKv : nominalKv * 1.05;

    /// <summary>该电压级的基准电流 kA：Ib = Sbase/(√3·Uav)。</summary>
    public static double BaseCurrentKa(double nominalKv)
        => SBaseMva / (Math.Sqrt(3.0) * UavKv(nominalKv));

    public static RadialTree BuildTree(Network net)
    {
        var tree = new RadialTree { RootId = net.Source.NodeId };
        foreach (var n in net.Nodes) tree.NodeIds.Add(n.Id);
        void AddEdge(EdgeRef e, string a, string b)
        {
            if (!tree.Adj.TryGetValue(a, out var la)) { la = new(); tree.Adj[a] = la; }
            if (!tree.Adj.TryGetValue(b, out var lb)) { lb = new(); tree.Adj[b] = lb; }
            la.Add(e with { OtherNodeId = b });
            lb.Add(e with { OtherNodeId = a });
        }
        foreach (var l in net.Lines)
            AddEdge(new EdgeRef { Id = l.Id, Kind = "line", Line = l }, l.FromNodeId, l.ToNodeId);
        foreach (var t in net.Transformers)
            AddEdge(new EdgeRef { Id = t.Id, Kind = "transformer", Transformer = t }, t.FromNodeId, t.ToNodeId);

        // BFS 定父节点（辐射网无环）。
        var visited = new HashSet<string> { tree.RootId };
        var queue = new Queue<string>();
        queue.Enqueue(tree.RootId);
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            if (!tree.Adj.TryGetValue(cur, out var edges)) continue;
            foreach (var e in edges)
            {
                if (!visited.Add(e.OtherNodeId)) continue;
                tree.Parent[e.OtherNodeId] = (cur, e);
                queue.Enqueue(e.OtherNodeId);
            }
        }
        return tree;
    }

    public static double LineZ1Pu(LineBranch l, Network net)
    {
        double u = UavKv(NodeVoltage(net, l.FromNodeId, l.ToNodeId));
        double r = l.R1PerKm * l.LengthKm;
        double x = l.X1PerKm * l.LengthKm;
        return (r * r + x * x) <= 0 ? 0 : (r + Complex.ImaginaryOne * x).Magnitude * SBaseMva / (u * u);
    }

    public static Complex LineZ1ComplexPu(LineBranch l, Network net)
    {
        double u = UavKv(NodeVoltage(net, l.FromNodeId, l.ToNodeId));
        double r = l.R1PerKm * l.LengthKm;
        double x = l.X1PerKm * l.LengthKm;
        return new Complex(r, x) * SBaseMva / (u * u);
    }

    public static Complex LineZ0ComplexPu(LineBranch l, Network net)
    {
        double u = UavKv(NodeVoltage(net, l.FromNodeId, l.ToNodeId));
        double r = l.R0PerKm * l.LengthKm;
        double x = l.X0PerKm * l.LengthKm;
        return new Complex(r, x) * SBaseMva / (u * u);
    }

    public static double TransformerZ1Pu(TransformerBranch t)
        => t.UkPercent / 100.0 * SBaseMva / t.SnMva;

    public static Complex TransformerZ1ComplexPu(TransformerBranch t)
        => new(TransformerZ1Pu(t), 0);

    public static Complex TransformerZ0ComplexPu(TransformerBranch t)
        => new(TransformerZ1Pu(t) * Math.Max(0.1, t.Z0OverZ1), 0);

    public static double NodeVoltage(Network net, string idA, string idB)
    {
        var a = net.Nodes.FirstOrDefault(n => n.Id == idA);
        var b = net.Nodes.FirstOrDefault(n => n.Id == idB);
        // 线路两端应为同一电压级；取非零/较高者。
        double va = a?.VoltageKv ?? 0, vb = b?.VoltageKv ?? 0;
        return Math.Max(va, vb);
    }

    /// <summary>接地装置零序等值标幺：(Zgt0 + 3·Rn) · Sbase / Uav²。</summary>
    public static Complex NeutralZ0Pu(NeutralDevice nd, double nodeVoltageKv)
    {
        double u = UavKv(nodeVoltageKv);
        double zOhm = nd.GroundingTransformerZ0Ohm + 3.0 * nd.ResistanceOhm;
        return new Complex(zOhm * SBaseMva / (u * u), 0);
    }

    /// <summary>
    /// 变压器低压侧（ToNodeId 一侧）是否构成零序通路边界：
    /// 低压为 delta（如 YNd11）时零序在 delta 内环流；低压为接地 YN（如 Dyn11）时
    /// 零序在低压中性点本地闭合。两种情况零序均不穿越到高压侧。
    /// </summary>
    public static bool ZeroBlocksAtLv(TransformerBranch? t)
    {
        string group = t?.VectorGroup ?? "Dyn11";
        string g = group.Replace(" ", "");
        int lastYd = -1;
        for (int i = 0; i < g.Length; i++)
            if (g[i] is 'y' or 'Y' or 'd' or 'D') lastYd = i;
        if (lastYd < 0) return true; // 未知组别按阻断处理（保守）
        char lv = char.ToLowerInvariant(g[lastYd]);
        if (lv == 'd') return true;
        if (lv == 'y')
        {
            // Dyn11 / Yyn? 低压 y 后紧跟 n 表示中性点引出接地
            for (int i = lastYd + 1; i < g.Length; i++)
                if (g[i] is 'n' or 'N') return true;
            // 对配电变压器默认按接地 YN 处理
            return group.StartsWith("D", StringComparison.OrdinalIgnoreCase);
        }
        return true;
    }

    private sealed record PathImpedances(Complex Z1, Complex Z2, Complex Z0);

    private static PathImpedances Accumulate(Network net, RadialTree tree, string faultNodeId, OperatingMode mode)
    {
        var src = net.Source;
        double ssc = mode == OperatingMode.Max ? src.SscMaxMva : src.SscMinMva;
        var zs1 = new Complex(SBaseMva / Math.Max(1, ssc), 0);
        var zs2 = zs1 * src.Z2OverZ1;
        var zs0 = zs1 * src.Z0OverZ1;

        var neutralByNode = net.NeutralDevices.GroupBy(d => d.NodeId)
            .ToDictionary(g => g.Key, g => g.First());

        Complex z1 = Complex.Zero, z2 = Complex.Zero, z0 = Complex.Zero;
        // 零序通路是否仍在累加：遇到接地装置 / Dyn(YN) / YNd(delta) 边界后只停止 Z0 累加，
        // 正/负序通路必须继续完整走到电源（这是此前的关键 bug）。
        bool z0Active = true;

        // 故障节点自身母线上的接地装置
        if (neutralByNode.TryGetValue(faultNodeId, out var nd0))
        {
            var v0 = net.Nodes.First(n => n.Id == faultNodeId).VoltageKv;
            z0 += NeutralZ0Pu(nd0, v0);
            z0Active = false;
        }

        string cur = faultNodeId;
        int guard = 0;
        while (tree.Parent.TryGetValue(cur, out var step) && guard++ < 64)
        {
            var e = step.Edge;
            if (e.Line is { } line)
            {
                var zl1 = LineZ1ComplexPu(line, net);
                z1 += zl1;
                z2 += zl1; // 静止元件 Z2 ≈ Z1
                if (z0Active) z0 += LineZ0ComplexPu(line, net);
            }
            else if (e.Transformer is { } tr)
            {
                var zt1 = TransformerZ1ComplexPu(tr);
                z1 += zt1;
                z2 += zt1;
                if (z0Active)
                {
                    z0 += TransformerZ0ComplexPu(tr);
                    // 从低压侧向高压侧穿越：零序在变压器接线边界处终止
                    if (cur == tr.ToNodeId && ZeroBlocksAtLv(tr)) z0Active = false;
                }
            }

            cur = step.Parent;

            // 到达上游母线，若该母线有接地装置则接入并终止零序通路
            if (z0Active && neutralByNode.TryGetValue(cur, out var nd))
            {
                var v = net.Nodes.First(n => n.Id == cur).VoltageKv;
                z0 += NeutralZ0Pu(nd, v);
                z0Active = false;
            }
        }

        // 电源等值阻抗（正/负序始终接入；零序仅在通路未被边界截断时接入）
        z1 += zs1;
        z2 += zs2;
        if (z0Active) z0 += zs0;

        return new PathImpedances(z1, z2, z0);
    }

    /// <summary>计算网络全部节点在最大/最小方式下的短路电流。</summary>
    public static Dictionary<string, NodeFaults> Calculate(Network net)
    {
        var tree = BuildTree(net);
        var result = new Dictionary<string, NodeFaults>();
        foreach (var node in net.Nodes)
        {
            var max = Accumulate(net, tree, node.Id, OperatingMode.Max);
            var min = Accumulate(net, tree, node.Id, OperatingMode.Min);
            double ib = BaseCurrentKa(node.VoltageKv);

            double i3MaxPu = 1.0 / max.Z1.Magnitude;
            double i3MinPu = 1.0 / min.Z1.Magnitude;

            // 单相接地：I1=I2=I0=E/(Z1+Z2+Z0)，故障相电流 If=3·I1
            double zgMax = (max.Z1 + max.Z2 + max.Z0).Magnitude;
            double zgMin = (min.Z1 + min.Z2 + min.Z0).Magnitude;
            double i1MaxKa = 3.0 * (1.0 / zgMax) * ib;
            double i1MinKa = 3.0 * (1.0 / zgMin) * ib;

            result[node.Id] = new NodeFaults
            {
                NodeId = node.Id,
                NodeName = node.Name,
                VoltageKv = node.VoltageKv,
                I3phMaxKa = i3MaxPu * ib,
                I3phMinKa = i3MinPu * ib,
                I2phMinKa = i3MinPu * ib * Math.Sqrt(3.0) / 2.0,
                I1phMaxKa = i1MaxKa,
                I1phMinKa = i1MinKa,
                Z1MaxPu = max.Z1.Magnitude,
                ZgMaxPu = zgMax
            };
        }
        return result;
    }

    /// <summary>
    /// 把故障点 faultNodeId 的故障电流（kA，按故障点电压基准）折算为
    /// 继电器安装节点 relayNodeId 电压侧看到的一次电流 A。
    /// 径向网功率不变：I_relay = I_fault · U_fault / U_relay。
    /// </summary>
    public static double ReferCurrentToRelaySide(double faultCurrentKa, string faultNodeId, string relayNodeId, Network net)
    {
        double uf = UavKv(net.Nodes.First(n => n.Id == faultNodeId).VoltageKv);
        double ur = UavKv(net.Nodes.First(n => n.Id == relayNodeId).VoltageKv);
        return faultCurrentKa * 1000.0 * uf / ur;
    }
}
