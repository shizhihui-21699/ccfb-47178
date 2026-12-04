namespace RelaySetting.Engine;

public class RelayResult
{
    public string RelayId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Level { get; set; } = "";
    public string NodeId { get; set; } = "";
    /// <summary>该继电器供电范围内的最大计算负荷电流 A（继电器电压侧）。</summary>
    public double LoadCurrentA { get; set; }
    /// <summary>按负荷可靠系数要求的最小动作电流 A。</summary>
    public double PickupMinA { get; set; }
    /// <summary>按保护区末端最小两相短路电流/灵敏系数得到的动作电流上限 A。</summary>
    public double PickupMaxA { get; set; }
    /// <summary>最终动作电流 A。</summary>
    public double PickupA { get; set; }
    public bool PickupAuto { get; set; }
    public CurveKind Curve { get; set; }
    public double Tms { get; set; }
    /// <summary>继电器安装处最大三相短路电流下的继电器动作时间 s。</summary>
    public double RelayTimeAtMaxFaultS { get; set; }
    /// <summary>加上断路器分闸时间后的总切除时间 s。</summary>
    public double ClearTimeAtMaxFaultS { get; set; }
    /// <summary>该电流下被保护设备热稳定允许时间 s（I²t 折算）。</summary>
    public double ThermalAllowS { get; set; }
    public bool ThermalOk { get; set; }
    /// <summary>保护区末端灵敏系数。</summary>
    public double Sensitivity { get; set; }
    public bool SensitivityOk { get; set; }
    public List<string> Notes { get; set; } = new();
}

public class PairResult
{
    public string Id { get; set; } = "";
    public string ChainId { get; set; } = "";
    public string ChainName { get; set; } = "";
    public int Order { get; set; }
    public string UpstreamId { get; set; } = "";
    public string UpstreamName { get; set; } = "";
    public string DownstreamId { get; set; } = "";
    public string DownstreamName { get; set; } = "";
    public string PointNodeId { get; set; } = "";
    public string PointName { get; set; } = "";
    /// <summary>配合点最大三相短路电流，折算到上级继电器侧 A。</summary>
    public double ICoopUpA { get; set; }
    /// <summary>配合点最大三相短路电流，折算到下级继电器侧 A。</summary>
    public double ICoopDownA { get; set; }
    public double TDownS { get; set; }
    public double TUpS { get; set; }
    /// <summary>满足级差所需的上级 TMS（按上级当前曲线/定值反解）。</summary>
    public double RequiredTmsUp { get; set; }
    public double MarginS { get; set; }
    public double RequiredIntervalS { get; set; }
    public bool Pass { get; set; }
    /// <summary>时间裕度虽满足，但上级继电器存在热稳定/配合无解等阻断问题（约束冲突）。</summary>
    public bool Blocked { get; set; }
    public List<string> BlockReasons { get; set; } = new();
    public List<string> Reasons { get; set; } = new();
}

public class CalcIssue
{
    public string Severity { get; set; } = "error"; // error | warning | info
    public string Code { get; set; } = "";
    public string? RelayId { get; set; }
    public string? RelayName { get; set; }
    public string? PairId { get; set; }
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public string? Suggestion { get; set; }
}

public class CalcResult
{
    public Network Network { get; set; } = new();
    public List<NodeFaults> Faults { get; set; } = new();
    public List<RelayResult> RelayResults { get; set; } = new();
    public List<PairResult> Pairs { get; set; } = new();
    public List<CalcIssue> Issues { get; set; } = new();
    public int PairTotal => Pairs.Count;
    public int PairPass => Pairs.Count(p => p.Pass);
    public int PairFail => Pairs.Count(p => !p.Pass);
}

/// <summary>
/// 过流保护整定：
/// 1) 动作电流按躲过最大负荷（含可靠/自启动系数）选取，并按保护区末端最小两相
///    短路电流校验灵敏系数；
/// 2) 反时限 TMS 自最末级向上逐级配合：t_up(I_coop) ≥ t_down(I_coop)+Δt；
/// 3) 每级校核被保护设备热稳定允许时间（I²t）；
/// 4) 配合失败时给出具体级别、数值与建议。
/// </summary>
public static class SettingEngine
{
    private static readonly CurveKind[] CurvePreference =
    {
        CurveKind.StandardInverse, CurveKind.VeryInverse,
        CurveKind.LongTimeInverse, CurveKind.ExtremelyInverse
    };

    public static double RoundPickupUp(double value)
    {
        double step = value <= 100 ? 5 : value <= 500 ? 10 : value <= 2000 ? 50 : 100;
        return Math.Ceiling(value / step - 1e-9) * step;
    }

    /// <summary>统计每个节点下游（辐射方向）的负荷视在功率之和 kVA。</summary>
    private static Dictionary<string, double> DownstreamLoadKva(Network net, RadialTree tree)
    {
        var loadAt = net.Loads.GroupBy(l => l.NodeId)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.PowerKva * l.DemandFactor * (l.MotorGroup ? 1.0 : 1.0)));
        var memo = new Dictionary<string, double>();
        double Dfs(string id)
        {
            if (memo.TryGetValue(id, out var v)) return v;
            double sum = loadAt.GetValueOrDefault(id);
            if (tree.Adj.TryGetValue(id, out var edges))
            {
                foreach (var e in edges)
                {
                    // 子节点 = parent 映射中父为 id 的节点
                    if (tree.Parent.TryGetValue(e.OtherNodeId, out var p) && p.Parent == id)
                        sum += Dfs(e.OtherNodeId);
                }
            }
            memo[id] = sum;
            return sum;
        }
        return net.Nodes.ToDictionary(n => n.Id, n => Dfs(n.Id));
    }

    /// <summary>
    /// 继电器的负荷供电范围：沿其主要保护支路朝负荷侧取端点，
    /// 再求该端点下游子树的负荷和。安装在枢纽母线上、保护支路指向电源侧的
    /// 主变后备（如 R01 在主变低压侧）则取继电器所在节点的下游子树。
    /// </summary>
    private static double RelayScopeLoadKva(Network net, RadialTree tree, Dictionary<string, double> subtreeLoad, RelayDevice r)
    {
        string? farEnd = null;
        var line = net.Lines.FirstOrDefault(l => l.Id == r.ProtectedBranchId);
        if (line != null)
            farEnd = line.FromNodeId == r.NodeId ? line.ToNodeId
                   : line.ToNodeId == r.NodeId ? line.FromNodeId : line.ToNodeId;
        var tr = net.Transformers.FirstOrDefault(t => t.Id == r.ProtectedBranchId);
        if (tr != null)
            farEnd = tr.FromNodeId == r.NodeId ? tr.ToNodeId
                   : tr.ToNodeId == r.NodeId ? tr.FromNodeId : tr.ToNodeId;

        string scope = r.NodeId;
        if (farEnd != null && tree.Parent.TryGetValue(farEnd, out var fp) && fp.Parent == r.NodeId)
            scope = farEnd; // 保护支路远端是继电器的子节点 → 负荷在远端下游
        return subtreeLoad.GetValueOrDefault(scope);
    }

    private static (string EndNodeId, double? ThermalIka, double? ThermalTs) ProtectedEndAndThermal(Network net, RelayDevice r)
    {
        var line = net.Lines.FirstOrDefault(l => l.Id == r.ProtectedBranchId);
        if (line != null)
        {
            string end = line.FromNodeId == r.NodeId ? line.ToNodeId
                : line.ToNodeId == r.NodeId ? line.FromNodeId : line.ToNodeId;
            return (end, line.ThermalIka, line.ThermalTimeS);
        }
        var tr = net.Transformers.FirstOrDefault(t => t.Id == r.ProtectedBranchId);
        if (tr != null)
        {
            string end = tr.FromNodeId == r.NodeId ? tr.ToNodeId
                : tr.ToNodeId == r.NodeId ? tr.FromNodeId : tr.ToNodeId;
            return (end, tr.ThermalIka, tr.ThermalTimeS);
        }
        return (r.NodeId, null, null);
    }

    public static CalcResult Calculate(Network net, bool autoSet)
    {
        var faultsDict = FaultCalculator.Calculate(net);
        var tree = FaultCalculator.BuildTree(net);
        var loadKva = DownstreamLoadKva(net, tree);
        var opt = net.Options;
        var issues = new List<CalcIssue>();
        var relayResults = new Dictionary<string, RelayResult>();

        // ---------- 1) 动作电流与基础校验 ----------
        foreach (var r in net.Relays)
        {
            var node = net.Nodes.First(n => n.Id == r.NodeId);
            double u = FaultCalculator.UavKv(node.VoltageKv);
            double scopeKva = RelayScopeLoadKva(net, tree, loadKva, r);
            double iLoad = scopeKva / (Math.Sqrt(3.0) * u); // A（继电器电压侧）

            double pickupMin = opt.LoadFactor * iLoad;
            var (endNode, thI, thT) = ProtectedEndAndThermal(net, r);
            double i2EndRef = FaultCalculator.ReferCurrentToRelaySide(
                faultsDict[endNode].I2phMinKa, endNode, r.NodeId, net);
            double pickupMax = i2EndRef / Math.Max(0.1, opt.SensitivityFactor);

            bool pickupAuto = autoSet || r.PickupA <= 0;
            double pickup;
            if (pickupAuto)
            {
                pickup = RoundPickupUp(pickupMin);
                r.PickupA = pickup;
                r.Auto = true;
            }
            else
            {
                pickup = r.PickupA;
            }

            double sensitivity = i2EndRef / Math.Max(1, pickup);
            bool senOk = sensitivity >= opt.SensitivityFactor - 1e-6;
            if (!senOk)
                issues.Add(new CalcIssue
                {
                    Severity = "error", Code = "PICKUP_SENSITIVITY", RelayId = r.Id, RelayName = r.Name,
                    Title = $"{r.Name} 动作电流不满足灵敏系数",
                    Detail = $"保护区末端最小两相短路电流折算到本侧 {i2EndRef:F0} A，" +
                             $"动作电流 {pickup:F0} A，灵敏系数 {sensitivity:F2} < 要求 {opt.SensitivityFactor:F1}。",
                    Suggestion = "降低动作电流定值，或改用更灵敏的保护/缩短保护范围，必要时校核 CT 变比。"
                });
            if (pickup < pickupMin - 1e-6 && !pickupAuto)
                issues.Add(new CalcIssue
                {
                    Severity = "warning", Code = "PICKUP_LOAD", RelayId = r.Id, RelayName = r.Name,
                    Title = $"{r.Name} 动作电流可能躲过不 过最大负荷",
                    Detail = $"计算最大负荷电流 {iLoad:F0} A，按系数 {opt.LoadFactor:F2} 需动作电流 ≥ {pickupMin:F0} A，" +
                             $"当前定值 {pickup:F0} A。",
                    Suggestion = "提高动作电流至 " + $"{RoundPickupUp(pickupMin):F0} A 及以上。"
                });

            relayResults[r.Id] = new RelayResult
            {
                RelayId = r.Id, Name = r.Name, Level = r.Level, NodeId = r.NodeId,
                LoadCurrentA = iLoad, PickupMinA = pickupMin, PickupMaxA = pickupMax,
                PickupA = pickup, PickupAuto = pickupAuto, Curve = r.Curve, Tms = r.Tms,
                Sensitivity = sensitivity, SensitivityOk = senOk
            };
        }

        // ---------- 2) 构造配合对 ----------
        var pairs = new List<PairResult>();
        int pairSeq = 0;
        foreach (var chain in net.Chains)
        {
            for (int i = 0; i + 1 < chain.RelayIds.Count; i++)
            {
                var up = net.Relays.FirstOrDefault(r => r.Id == chain.RelayIds[i]);
                var dn = net.Relays.FirstOrDefault(r => r.Id == chain.RelayIds[i + 1]);
                if (up == null || dn == null) continue;
                pairSeq++;
                pairs.Add(new PairResult
                {
                    Id = $"P{pairSeq:D2}", ChainId = chain.Id, ChainName = chain.Name, Order = i + 1,
                    UpstreamId = up.Id, UpstreamName = up.Name,
                    DownstreamId = dn.Id, DownstreamName = dn.Name,
                    PointNodeId = dn.NodeId,
                    PointName = net.Nodes.First(n => n.Id == dn.NodeId).Name,
                    RequiredIntervalS = opt.CoordinationIntervalS
                });
            }
        }

        // 每个继电器作为上级时的下游配合对
        var pairsByUp = pairs.GroupBy(p => p.UpstreamId).ToDictionary(g => g.Key, g => g.ToList());

        // 深度：沿链向下最多经过多少级
        int Depth(string relayId, HashSet<string>? stack = null)
        {
            stack ??= new HashSet<string>();
            if (!stack.Add(relayId)) return 0;
            int d = 0;
            if (pairsByUp.TryGetValue(relayId, out var ps))
                foreach (var p in ps)
                    d = Math.Max(d, 1 + Depth(p.DownstreamId, stack));
            stack.Remove(relayId);
            return d;
        }

        // ---------- 3) 自动 TMS：从最末级向上 ----------
        if (autoSet)
        {
            // 最末级（不作为任何配合对上级的继电器）给最小时间倍数起步
            var leafIds = net.Relays.Where(r => !pairsByUp.ContainsKey(r.Id)).Select(r => r.Id).ToHashSet();
            foreach (var id in leafIds)
            {
                var r = net.Relays.First(x => x.Id == id);
                if (r.Tms <= 0) r.Tms = Math.Max(r.TmsStep, 0.05);
                r.Tms = Math.Min(r.Tms, r.TmsMax);
                relayResults[id].Tms = r.Tms;
            }

            foreach (var r in net.Relays.OrderBy(r => Depth(r.Id))) // 最末级（深度 0）先整定，逐级向上
            {
                if (!pairsByUp.TryGetValue(r.Id, out var myPairs)) continue;

                double bestTms = 0;
                CurveKind? bestCurve = null;
                string? curveNote = null;
                bool feasible = true;

                // 先按继电器当前曲线求所有配合对要求的最大 TMS
                double ReqForCurve(CurveKind curve)
                {
                    double req = 0;
                    foreach (var p in myPairs)
                    {
                        var dn = net.Relays.First(x => x.Id == p.DownstreamId);
                        double iUp = FaultCalculator.ReferCurrentToRelaySide(
                            faultsDict[p.PointNodeId].I3phMaxKa, p.PointNodeId, r.NodeId, net);
                        double iDn = FaultCalculator.ReferCurrentToRelaySide(
                            faultsDict[p.PointNodeId].I3phMaxKa, p.PointNodeId, dn.NodeId, net);
                        double tDn = CurveMath.TripSeconds(dn.Curve, dn.Tms, iDn, dn.PickupA);
                        double target = tDn + opt.CoordinationIntervalS;
                        double reqOne = CurveMath.RequiredTms(curve, target, iUp, r.PickupA);
                        if (double.IsInfinity(reqOne) || double.IsNaN(reqOne))
                            return double.PositiveInfinity;
                        req = Math.Max(req, reqOne);
                    }
                    return req;
                }

                bool ThermalAcceptable(CurveKind curve, double tms)
                {
                    var (_, thI, thT) = ProtectedEndAndThermal(net, r);
                    if (thI == null || thT == null) return true;
                    double iOwn = faultsDict[r.NodeId].I3phMaxKa; // kA
                    double tAllow = (thI.Value * thI.Value * thT.Value) / (iOwn * iOwn);
                    double tRelay = CurveMath.TripSeconds(curve, tms, iOwn * 1000.0, r.PickupA);
                    double clear = tRelay + opt.BreakerTimeS;
                    return clear <= opt.ThermalMargin * tAllow;
                }

                // 候选曲线：当前曲线优先，其余按偏好
                var candidates = new List<CurveKind> { r.Curve };
                if (opt.AllowCurveSwitch)
                    candidates.AddRange(CurvePreference.Where(c => c != r.Curve));

                foreach (var c in candidates)
                {
                    double rawReq = ReqForCurve(c);
                    if (double.IsInfinity(rawReq)) continue;
                    double stepped = CurveMath.RoundUpToStep(rawReq, r.TmsStep);
                    if (stepped > r.TmsMax + 1e-9) continue; // 超出装置量程
                    if (!ThermalAcceptable(c, stepped)) continue;
                    // 选择所需 TMS 最小的可行方案（优先当前曲线的次序由 candidates 顺序保证：
                    // 仅当当前曲线不可行才会走到其它曲线）
                    bestTms = stepped; bestCurve = c;
                    if (c != r.Curve) curveNote = $"原曲线 {CurveMath.Constants(r.Curve).Label} 无法同时满足级差/热稳定，自动改用 {CurveMath.Constants(c).Label}。";
                    break;
                }

                if (bestCurve == null)
                {
                    // 无可行曲线：用当前曲线 + TmsMax 兜底，交由校核环节报失败
                    feasible = false;
                    bestCurve = r.Curve;
                    bestTms = r.TmsMax;
                    double rawReq0 = ReqForCurve(r.Curve);
                    string diag;
                    if (double.IsInfinity(rawReq0) || double.IsNaN(rawReq0))
                    {
                        diag = "配合电流低于该级动作电流（反时限曲线不启动），无法形成时间配合。";
                    }
                    else
                    {
                        double steppedReq = CurveMath.RoundUpToStep(rawReq0, r.TmsStep);
                        bool rangeOk = steppedReq <= r.TmsMax + 1e-9;
                        double tmsForThermal = Math.Min(steppedReq, r.TmsMax);
                        bool thermalOk = ThermalAcceptable(r.Curve, tmsForThermal);
                        var bits = new List<string>
                        {
                            $"按当前曲线 {CurveMath.Constants(r.Curve).Label} 满足级差需 TMS≈{rawReq0:F2}" +
                            (rangeOk ? $"（取整 {steppedReq:F2}，量程上限 {r.TmsMax:F2}）" : $"，超出量程上限 {r.TmsMax:F2}")
                        };
                        if (!thermalOk)
                        {
                            var (_, thI, thT) = ProtectedEndAndThermal(net, r);
                            double iOwn = faultsDict[r.NodeId].I3phMaxKa;
                            double tAllow = thI != null && thT != null
                                ? thI.Value * thI.Value * thT.Value / (iOwn * iOwn) : double.NaN;
                            double tRelay = CurveMath.TripSeconds(r.Curve, tmsForThermal, iOwn * 1000.0, r.PickupA);
                            bits.Add($"该 TMS 下本级在安装处最大短路 {iOwn:F2}kA 时切除时间 ≈{tRelay + opt.BreakerTimeS:F2}s，" +
                                     $"超过设备热稳定允许 {tAllow:F2}s");
                        }
                        if (rangeOk && thermalOk)
                            bits.Add("其它曲线族同样未通过量程/热稳定筛选");
                        diag = string.Join("；", bits) + "。";
                    }
                    issues.Add(new CalcIssue
                    {
                        Severity = "error", Code = "COORD_INFEASIBLE", RelayId = r.Id, RelayName = r.Name,
                        Title = $"「{r.Name}」与下级保护无法配合（{string.Join("、", myPairs.Select(p => p.DownstreamName))} 方向）",
                        Detail = diag,
                        Suggestion = "可：① 提高该级动作电流（减小电流倍数、放慢曲线）；② 换用更合适的反时限曲线；" +
                                     "③ 增大该级 CT/调整负荷定值；④ 在下级增设分段/差动保护缩短配合链；" +
                                     "⑤ 复核线路/设备热稳定参数或更换热稳定更高的导体。"
                    });
                }

                r.Curve = bestCurve!.Value;
                r.Tms = Math.Round(bestTms, 4);
                r.Auto = true;
                var rr = relayResults[r.Id];
                rr.Curve = r.Curve; rr.Tms = r.Tms;
                if (curveNote != null) rr.Notes.Add(curveNote);
                if (!feasible) rr.Notes.Add("自动整定无可行解，已按 TMS 上限兜底，详见配合失败项。");
            }
        }
        else
        {
            // 手动校核：TMS/曲线保持输入；零值兜底为 0.05 仅用于计算展示
            foreach (var r in net.Relays)
            {
                if (r.Tms <= 0) r.Tms = Math.Max(r.TmsStep, 0.05);
                relayResults[r.Id].Curve = r.Curve;
                relayResults[r.Id].Tms = r.Tms;
            }
        }

        // ---------- 4) 逐对校核 + 热稳定 ----------
        foreach (var p in pairs)
        {
            var up = net.Relays.First(x => x.Id == p.UpstreamId);
            var dn = net.Relays.First(x => x.Id == p.DownstreamId);
            double iUp = FaultCalculator.ReferCurrentToRelaySide(
                faultsDict[p.PointNodeId].I3phMaxKa, p.PointNodeId, up.NodeId, net);
            double iDn = FaultCalculator.ReferCurrentToRelaySide(
                faultsDict[p.PointNodeId].I3phMaxKa, p.PointNodeId, dn.NodeId, net);
            p.ICoopUpA = iUp; p.ICoopDownA = iDn;

            p.TDownS = CurveMath.TripSeconds(dn.Curve, dn.Tms, iDn, dn.PickupA);
            p.TUpS = CurveMath.TripSeconds(up.Curve, up.Tms, iUp, up.PickupA);
            p.RequiredTmsUp = CurveMath.RequiredTms(
                up.Curve, p.TDownS + opt.CoordinationIntervalS, iUp, up.PickupA);

            p.MarginS = p.TUpS - p.TDownS;
            var reasons = new List<string>();
            bool pass = true;

            if (double.IsInfinity(p.TUpS))
            {
                pass = false;
                reasons.Add($"上级 {up.Name} 在配合电流 {iUp:F0} A 下未启动（动作电流 {up.PickupA:F0} A）。");
            }
            else if (double.IsInfinity(p.TDownS))
            {
                pass = false;
                reasons.Add($"下级 {dn.Name} 在配合电流下未启动，配合基准不成立。");
            }
            else if (p.MarginS + 1e-6 < opt.CoordinationIntervalS)
            {
                pass = false;
                reasons.Add($"实际时间差 {p.MarginS:F2} s < 配合级差 {opt.CoordinationIntervalS:F2} s" +
                             $"（上级 t={p.TUpS:F2}s，下级 t={p.TDownS:F2}s）。");
            }

            if (up.Tms > up.TmsMax + 1e-9)
                reasons.Add($"上级 TMS={up.Tms:F2} 超出装置上限 {up.TmsMax:F2}。");

            p.Pass = pass && reasons.Count == 0;
            p.Reasons = reasons;

            if (!p.Pass && !issues.Any(i => i.PairId == p.Id))
            {
                issues.Add(new CalcIssue
                {
                    Severity = "error", Code = "COORD_TIME", PairId = p.Id,
                    RelayId = up.Id, RelayName = up.Name,
                    Title = $"配合失败：{up.Name} ←  {dn.Name}（{p.ChainName} 第 {p.Order} 级）",
                    Detail = $"配合点 {p.PointName} 最大三相电流 {faultsDict[p.PointNodeId].I3phMaxKa:F2} kA；" +
                             string.Join(" ", reasons),
                    Suggestion = "增大上级 TMS 或改用更慢的曲线族、提高上级动作电流；若受热稳定限制则需缩短配合链或更换设备。"
                });
            }
        }

        // ---------- 5) 每级热稳定校核 ----------
        foreach (var r in net.Relays)
        {
            var rr = relayResults[r.Id];
            double iOwnKa = faultsDict[r.NodeId].I3phMaxKa;
            double tRelay = CurveMath.TripSeconds(r.Curve, r.Tms, iOwnKa * 1000.0, r.PickupA);
            double clear = double.IsInfinity(tRelay) ? double.PositiveInfinity : tRelay + opt.BreakerTimeS;
            rr.RelayTimeAtMaxFaultS = double.IsInfinity(tRelay) ? 9999 : tRelay;
            rr.ClearTimeAtMaxFaultS = double.IsInfinity(clear) ? 9999 : clear;

            var (_, thI, thT) = ProtectedEndAndThermal(net, r);
            if (thI is > 0 && thT is > 0)
            {
                double i2t = thI.Value * thI.Value * thT.Value;
                double tAllow = i2t / (iOwnKa * iOwnKa);
                rr.ThermalAllowS = tAllow;
                rr.ThermalOk = clear <= opt.ThermalMargin * tAllow;
                if (!rr.ThermalOk)
                {
                    issues.Add(new CalcIssue
                    {
                        Severity = "error", Code = "THERMAL", RelayId = r.Id, RelayName = r.Name,
                        Title = $"{r.Name} 切除时间超出设备热稳定允许时间",
                        Detail = $"安装处最大三相短路 {iOwnKa:F2} kA；被保护设备热稳定 I²t={i2t:F1} kA²·s" +
                                 $"（{thI:F1} kA/{thT:F1}s），允许切除时间 {tAllow:F2} s；" +
                                 $"按当前定值继电器 {tRelay:F2}s + 断路器 {opt.BreakerTimeS:F2}s = {clear:F2}s。",
                        Suggestion = "减小该级 TMS/改用更快曲线、降低动作电流使曲线提前进入 inverse 段，" +
                                     "或在上一级增设快速保护；更换热稳定更高的线路/设备。"
                    });
                }
            }
            else
            {
                rr.ThermalAllowS = double.PositiveInfinity;
                rr.ThermalOk = true;
            }
        }

        // 信息类汇总
        foreach (var rr in relayResults.Values)
        {
            if (rr.Notes.Count > 0)
                issues.Add(new CalcIssue
                {
                    Severity = "info", Code = "AUTO_NOTE", RelayId = rr.RelayId, RelayName = rr.Name,
                    Title = $"{rr.Name} 自动整定说明",
                    Detail = string.Join("；", rr.Notes)
                });
        }

        // 标注配合对的“约束冲突”状态：时间裕度合格但上级继电器仍有阻断性错误
        foreach (var p in pairs)
        {
            var blocks = issues
                .Where(i => i.Severity == "error" && (i.RelayId == p.UpstreamId || i.PairId == p.Id))
                .ToList();
            if (blocks.Count > 0)
            {
                p.Blocked = true;
                p.BlockReasons = blocks.Select(b => b.Title).Distinct().ToList();
            }
        }

        return new CalcResult
        {
            Network = net,
            Faults = faultsDict.Values.OrderBy(f => f.NodeId).ToList(),
            RelayResults = net.Relays.Select(r => relayResults[r.Id]).ToList(),
            Pairs = pairs,
            Issues = issues.OrderByDescending(i => i.Severity == "error").ToList()
        };
    }
}
