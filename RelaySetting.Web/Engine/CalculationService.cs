using System.Globalization;

namespace RelaySetting.Engine;

/// <summary>
/// 整定计算服务：
/// 1) 对称分量法求各母线三相/单相接地 max/min 短路电流；
/// 2) 按负荷与可靠系数自动整定各级过流动作电流 Ip 与速断值，并校验灵敏系数；
/// 3) 沿辐射树从末端向电源方向逐对求解反时限 TMS，保证 t上 ≥ t下 + CTI；
/// 4) 校验设备热稳定 I²t；配合失败时明确指出是哪一级、缺什么。
/// </summary>
public sealed class CalculationService
{
    private readonly ShortCircuitEngine _sc = new();

    public CalcReport Run(Network net)
    {
        var opt = net.Options;
        var sc = _sc.Calculate(net);

        var busById = net.Buses.ToDictionary(b => b.Id);
        var branchById = net.Branches.ToDictionary(b => b.Id);

        // 母线 -> 以其为 Child 的支路（即馈入该母线的上游支路）
        var incoming = new Dictionary<string, Branch>();
        foreach (var b in net.Branches)
            incoming.TryAdd(b.ChildBusId, b);

        // 母线 -> 以其为 Parent 的下游支路
        var outgoing = net.Branches.GroupBy(b => b.ParentBusId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // ---------- 1) 短路电流表 ----------
        var busDtos = net.Buses.Select(b =>
        {
            var mx = sc.Max[b.Id];
            var mn = sc.Min[b.Id];
            return new BusScDto
            {
                Id = b.Id,
                Name = b.Name,
                VoltageKv = b.VoltageKv,
                I3MaxKa = Round(mx.I3Ka, 3),
                I3MinKa = Round(mn.I3Ka, 3),
                I1MaxKa = Round(mx.ISlgKa, 3),
                I1MinKa = Round(mn.ISlgKa, 3),
                Z1Pu = Round(mx.Z1.Magnitude, 4),
                Z0PuMax = Round(mx.Z0.Magnitude, 4),
                Z1OhmMax = Round(mx.Z1Ohm, 4),
                Z0OhmMax = Round(mx.Z0Ohm, 4),
            };
        }).ToList();

        // ---------- 2) 各级动作电流 / 灵敏度 / 速断 ----------
        var ipA = new Dictionary<string, double>();
        var ipAuto = new Dictionary<string, bool>();
        var loadRun = new Dictionary<string, double>();
        var relayDtos = new List<RelayResultDto>();

        foreach (var r in net.Relays.Where(r => r.Enabled))
        {
            var br = branchById[r.BranchId];
            var loc = LocationBus(r, net);
            double ib = sc.IBaseA(loc.VoltageKv);

            // 下游子树所有负荷功率折算到本 CT 电压侧求电流
            var subtree = SubtreeBusIds(br, outgoing);
            double iLoad = 0;
            foreach (var ld in net.Loads.Where(l => subtree.Contains(l.BusId)))
            {
                iLoad += ld.Pkw / (Math.Sqrt(3.0) * loc.VoltageKv * Math.Max(0.2, ld.Cosphi));
            }
            loadRun[r.Id] = iLoad;

            double ip;
            bool auto;
            if (r.IpOverrideA is { } ov and > 0)
            {
                ip = ov; auto = false;
            }
            else
            {
                ip = Math.Max(opt.PickupMargin * iLoad, r.PickupFloorA);
                auto = true;
            }
            ipA[r.Id] = ip;
            ipAuto[r.Id] = auto;

            // 灵敏度：被保护支路末端（Child 母线）最小三相短路电流 / Ip
            var endBus = busById[br.ChildBusId];
            double iMinEndPu = sc.Min[endBus.Id].I3Pu;
            double ipPu = ip / ib;
            double ksen = ipPu > 1e-9 ? iMinEndPu / ipPu : 0;
            double sensKaAtRelay = iMinEndPu * ib / 1000.0;
            bool sensOk = ksen >= opt.SensitivityRequired;

            // 电流速断：躲过末端最大三相短路（折算到 CT 侧）
            double iMaxEndPu = sc.Max[endBus.Id].I3Pu;
            double instA = opt.PickupMargin * iMaxEndPu * ib;

            relayDtos.Add(new RelayResultDto
            {
                Id = r.Id,
                Name = r.Name,
                LevelTag = r.LevelTag,
                BranchId = br.Id,
                BranchName = br.Name,
                LocationBusId = loc.Id,
                LocationBusName = loc.Name,
                VoltageKv = loc.VoltageKv,
                CtPrimaryA = r.CtPrimaryA,
                CtSecondaryA = r.CtSecondaryA,
                CtRatio = r.CtPrimaryA / Math.Max(0.01, r.CtSecondaryA),
                CurveType = CurveMath.Normalize(r.CurveType),
                CurveName = CurveMath.DisplayName(r.CurveType),
                IpA = Round(ip, 1),
                IpAuto = auto,
                LoadRunA = Round(iLoad, 1),
                PickupFloorA = r.PickupFloorA,
                SensitivityKsen = Round(ksen, 2),
                SensitivityOk = sensOk,
                SensitivityCurrentKa = Round(sensKaAtRelay, 3),
                InstantA = Round(instA, 0),
                InstantDelayS = 0.0,
                Status = sensOk ? "ok" : "fail",
                Note = sensOk
                    ? $"灵敏系数 {ksen:F2} ≥ {opt.SensitivityRequired:F1}"
                    : $"灵敏系数 {ksen:F2} < {opt.SensitivityRequired:F1}，末端最小短路电流不足，需降低 Ip 或调整运行方式",
            });
        }

        // ---------- 3) 派生配合对：下级继电器所在支路的上游支路继电器 = 上级 ----------
        var pairs = new List<Pair>();
        foreach (var d in net.Relays.Where(r => r.Enabled))
        {
            var dBr = branchById[d.BranchId];
            if (incoming.TryGetValue(dBr.ParentBusId, out var upBr))
            {
                var u = net.Relays.FirstOrDefault(x => x.Enabled && x.BranchId == upBr.Id);
                if (u != null && u.Id != d.Id)
                {
                    var coordBus = LocationBus(d, net);
                    pairs.Add(new Pair(u, d, coordBus.Id));
                }
            }
        }

        // ---------- 4) 自末端向电源求解各级 TMS ----------
        var tms = new Dictionary<string, double>();
        var tmsAutoFlag = new Dictionary<string, bool>();
        double SolveTms(Relay r)
        {
            if (r.TmsOverride is { } to)
            {
                tms[r.Id] = to;
                tmsAutoFlag[r.Id] = false;
                return to;
            }
            if (tms.TryGetValue(r.Id, out var cached)) return cached;

            var downstream = pairs.Where(p => p.U.Id == r.Id).ToList();
            if (downstream.Count == 0)
            {
                double leaf = Clamp(opt.LeafTms, opt.TmsMin, opt.TmsMax);
                tms[r.Id] = leaf;
                tmsAutoFlag[r.Id] = true;
                return leaf;
            }

            double req = opt.TmsMin;
            foreach (var p in downstream)
            {
                double tmsD = SolveTms(p.D);
                var reqInfo = ComputeTmsRequirement(p, tmsD, net, sc, ipA, outgoing, opt);
                req = Math.Max(req, reqInfo.RequiredTms);
            }
            double v = Clamp(req, opt.TmsMin, opt.TmsMax);
            tms[r.Id] = v;
            tmsAutoFlag[r.Id] = true;
            return v;
        }
        foreach (var r in net.Relays.Where(r => r.Enabled)) SolveTms(r);

        // 回填继电器 TMS
        foreach (var dto in relayDtos)
        {
            dto.Tms = Round(tms[dto.Id], 3);
            dto.TmsAuto = tmsAutoFlag[dto.Id];
        }

        // ---------- 5) 逐对校核（级差 + 热稳定） ----------
        var checkDtos = new List<CoordCheckDto>();
        var issues = new List<IssueDto>();
        var relayStatus = relayDtos.ToDictionary(d => d.Id, d => d.Status);
        var relayByIdDto = relayDtos.ToDictionary(d => d.Id);

        int pairSeq = 0;
        foreach (var p in pairs)
        {
            pairSeq++;
            var uDto = relayByIdDto[p.U.Id];
            var dDto = relayByIdDto[p.D.Id];
            var uLoc = LocationBus(p.U, net);
            var dLoc = LocationBus(p.D, net);
            double ibU = sc.IBaseA(uLoc.VoltageKv);
            double ibD = sc.IBaseA(dLoc.VoltageKv);
            double ipPuU = ipA[p.U.Id] / ibU;
            double ipPuD = ipA[p.D.Id] / ibD;
            double tmsU = tms[p.U.Id];
            double tmsD = tms[p.D.Id];
            double cti = p.D.CtiOverrideS ?? opt.CtiS;
            var coordSc = sc.Max[p.CoordBusId];
            double iHi = coordSc.I3Pu;

            // 扫描电流（标幺，对数均匀）：
            // 上限=下级出口（配合点）最大三相短路；下限=下级保护范围内最小运行方式
            // 下的最小短路电流（且不低于下级动作电流 1.02 倍），不扫描不存在的近整定电流工况。
            double iLo = ScanLowBound(p.D, branchById[p.D.BranchId], outgoing, sc, ipPuD);
            var samples = BuildScan(iLo, iHi, opt.CurveScanPoints);

            double minMargin = double.PositiveInfinity;
            double worstIpu = 0, worstTU = 0, worstTD = 0;
            double utilU = 0, utilD = 0;
            double tAllowUAtHi = double.PositiveInfinity, tAllowDAtHi = double.PositiveInfinity;

            foreach (var ipu in samples)
            {
                double rU = ipu / ipPuU;
                double rD = ipu / ipPuD;
                double iUKa = ipu * ibU / 1000.0;
                double iDKa = ipu * ibD / 1000.0;

                double tU = CurveMath.Time(uDto.CurveType, tmsU, iUKa * 1000.0, ipA[p.U.Id]);
                double tD = CurveMath.Time(dDto.CurveType, tmsD, iDKa * 1000.0, ipA[p.D.Id]);

                // 热稳定 I²t 利用率（仅当保护在该电流下动作）
                var brU = branchById[p.U.BranchId];
                var brD = branchById[p.D.BranchId];
                double kU = ThermalConst(brU);
                double kD = ThermalConst(brD);
                if (double.IsFinite(tU) && kU > 0)
                {
                    utilU = Math.Max(utilU, iUKa * iUKa * tU / kU);
                }
                if (double.IsFinite(tD) && kD > 0)
                {
                    utilD = Math.Max(utilD, iDKa * iDKa * tD / kD);
                }

                if (double.IsFinite(tU) && double.IsFinite(tD))
                {
                    double margin = tU - tD;
                    if (margin < minMargin)
                    {
                        minMargin = margin;
                        worstIpu = ipu; worstTU = tU; worstTD = tD;
                    }
                }
            }

            // 配合点（下级出口最大三相短路）精确值
            double rUHi = iHi / ipPuU, rDHi = iHi / ipPuD;
            double iUHiKa = iHi * ibU / 1000.0;
            double iDHiKa = iHi * ibD / 1000.0;
            double tUHi = CurveMath.Time(uDto.CurveType, tmsU, iUHiKa * 1000, ipA[p.U.Id]);
            double tDHi = CurveMath.Time(dDto.CurveType, tmsD, iDHiKa * 1000, ipA[p.D.Id]);
            double marginCoord = (double.IsFinite(tUHi) && double.IsFinite(tDHi)) ? tUHi - tDHi : double.NaN;

            var brU2 = branchById[p.U.BranchId];
            var brD2 = branchById[p.D.BranchId];
            double kConstU = ThermalConst(brU2), kConstD = ThermalConst(brD2);
            if (kConstU > 0) tAllowUAtHi = kConstU / (iUHiKa * iUHiKa);
            if (kConstD > 0) tAllowDAtHi = kConstD / (iDHiKa * iDHiKa);

            var reqInfo = ComputeTmsRequirement(p, tmsD, net, sc, ipA, outgoing, opt);
            double tmsDeficit = Math.Max(0, reqInfo.RequiredTms - tmsU);
            bool clamped = reqInfo.RequiredTms > opt.TmsMax + 1e-6;

            var check = new CoordCheckDto
            {
                Id = $"P{pairSeq:D2}",
                UpstreamId = p.U.Id,
                UpstreamName = p.U.Name,
                UpstreamLevelTag = p.U.LevelTag,
                DownstreamId = p.D.Id,
                DownstreamName = p.D.Name,
                DownstreamLevelTag = p.D.LevelTag,
                CoordBusId = p.CoordBusId,
                CoordBusName = busById[p.CoordBusId].Name,
                CtiS = cti,
                TmsRequired = Round(reqInfo.RequiredTms, 3),
                TmsUsed = Round(tmsU, 3),
                TmsClamped = clamped,
                CoordUp = new CoordPointDto
                {
                    CurrentKa = Round(iUHiKa, 2),
                    TimeS = Round(tUHi, 3),
                    Ratio = Round(rUHi, 1),
                },
                CoordDown = new CoordPointDto
                {
                    CurrentKa = Round(iDHiKa, 2),
                    TimeS = Round(tDHi, 3),
                    Ratio = Round(rDHi, 1),
                },
                MarginAtCoordS = Round(marginCoord, 3),
                MinMarginS = Round(double.IsInfinity(minMargin) ? double.NaN : minMargin, 3),
                WorstCurrentKaUp = Round(worstIpu * ibU / 1000, 2),
                WorstCurrentKaDown = Round(worstIpu * ibD / 1000, 2),
                WorstTUpS = Round(worstTU, 3),
                WorstTDownS = Round(worstTD, 3),
                ThermalUpAllowS = Round(tAllowUAtHi, 2),
                ThermalDownAllowS = Round(tAllowDAtHi, 2),
                ThermalUpUtilMax = Round(utilU, 2),
                ThermalDownUtilMax = Round(utilD, 2),
            };

            // ---- 判定与原因 ----
            bool fail = false;
            if (!double.IsNaN(check.MinMarginS) && check.MinMarginS < cti - 1e-6)
            {
                fail = true;
                check.Reasons.Add(
                    $"配合级差不足：全电流范围最劣裕度 {check.MinMarginS:F2}s < 要求 CTI {cti:F2}s" +
                    $"（工况 I上={check.WorstCurrentKaUp:F1}kA / I下={check.WorstCurrentKaDown:F1}kA，" +
                    $"t上={check.WorstTUpS:F2}s，t下={check.WorstTDownS:F2}s）");
            }
            if (tmsDeficit > 1e-3)
            {
                fail = true;
                check.Reasons.Add(
                    $"上级【{p.U.Name}】满足配合所需 TMS≥{reqInfo.RequiredTms:F2}，" +
                    $"超过继电器整定上限 {opt.TmsMax:F2}（实际采用 {tmsU:F2}，已钳位），曲线无法再放慢");
                check.ResponsibleLevel = p.U.Id;
            }
            if (utilU > 1.0 + 1e-6)
            {
                fail = true;
                check.Reasons.Add(
                    $"上级设备【{brU2.Name}】热稳定越限：最大 I²t 利用率 {utilU * 100:F0}%，" +
                    $"配合点 {iUHiKa:F1}kA 下允许切除时间 {tAllowUAtHi:F2}s，上级动作时间 {tUHi:F2}s 超限");
                check.ResponsibleLevel = p.U.Id;
            }
            if (utilD > 1.0 + 1e-6)
            {
                fail = true;
                check.Reasons.Add(
                    $"下级设备【{brD2.Name}】热稳定越限：最大 I²t 利用率 {utilD * 100:F0}%，" +
                    $"配合点 {iDHiKa:F1}kA 下允许切除时间 {tAllowDAtHi:F2}s，下级动作时间 {tDHi:F2}s 超限");
                if (check.ResponsibleLevel == null) check.ResponsibleLevel = p.D.Id;
            }

            if (!fail)
            {
                check.Verdict = "OK";
                if (check.MinMarginS < cti + 0.02)
                    check.Warnings.Add($"配合裕度 {check.MinMarginS:F2}s 接近级差下限 {cti:F2}s");
                if (utilU > 0.8) check.Warnings.Add($"上级设备热稳定利用率已达 {utilU * 100:F0}%");
                if (utilD > 0.8) check.Warnings.Add($"下级设备热稳定利用率已达 {utilD * 100:F0}%");
            }
            else
            {
                check.Verdict = "FAIL";
                relayStatus[p.U.Id] = "fail";
                relayStatus[p.D.Id] = "fail";
                issues.Add(new IssueDto
                {
                    Severity = "error",
                    Code = "COORDINATION_FAIL",
                    PairId = check.Id,
                    RelayId = check.ResponsibleLevel,
                    Message = $"配合失败：{p.U.Name}（上级） ↔ {p.D.Name}（下级），配合点 {check.CoordBusName}。" +
                              string.Join("；", check.Reasons),
                });
            }
            checkDtos.Add(check);
        }

        // 灵敏度问题入 issues
        foreach (var dto in relayDtos)
        {
            if (!dto.SensitivityOk)
            {
                relayStatus[dto.Id] = "fail";
                issues.Add(new IssueDto
                {
                    Severity = "error",
                    Code = "SENSITIVITY_FAIL",
                    RelayId = dto.Id,
                    Message = $"【{dto.Name}】灵敏系数 {dto.SensitivityKsen:F2} 低于要求 {opt.SensitivityRequired:F1}：" +
                              $"支路末端最小短路电流 {dto.SensitivityCurrentKa:F2}kA，动作电流 {dto.IpA:F0}A 偏高",
                });
            }
            else if (dto.SensitivityKsen < opt.SensitivityRequired * 1.15)
            {
                if (relayStatus[dto.Id] == "ok") relayStatus[dto.Id] = "warn";
                issues.Add(new IssueDto
                {
                    Severity = "warning",
                    Code = "SENSITIVITY_MARGIN",
                    RelayId = dto.Id,
                    Message = $"【{dto.Name}】灵敏系数 {dto.SensitivityKsen:F2} 裕度偏小",
                });
            }
            dto.Status = relayStatus[dto.Id];
        }

        // ---------- 6) TCC 曲线采样 ----------
        var curveDtos = net.Relays.Where(r => r.Enabled).Select(r =>
        {
            var dto = relayByIdDto[r.Id];
            double ip = ipA[r.Id];
            var pts = new List<CurvePointDto>();
            int n = 56;
            double rMin = 1.03, rMax = 120;
            for (int k = 0; k < n; k++)
            {
                double ratio = Math.Pow(10, Math.Log10(rMin) + (Math.Log10(rMax) - Math.Log10(rMin)) * k / (n - 1));
                double iA = ip * ratio;
                double t = CurveMath.Time(dto.CurveType, dto.Tms, iA, ip);
                if (double.IsFinite(t) && t > 0.005 && t <= 30)
                    pts.Add(new CurvePointDto { IKa = Round(iA / 1000, 3), TS = Round(t, 4) });
            }
            return new CurveDto
            {
                RelayId = r.Id,
                Name = r.Name,
                LevelTag = r.LevelTag,
                CurveType = dto.CurveType,
                CurveName = dto.CurveName,
                Tms = dto.Tms,
                TmsAuto = dto.TmsAuto,
                IpA = dto.IpA,
                CtPrimaryA = r.CtPrimaryA,
                Points = pts,
            };
        }).ToList();

        // ---------- 7) 汇总与公式说明 ----------
        int failPairs = checkDtos.Count(c => c.Verdict == "FAIL");
        int sensFail = relayDtos.Count(r => !r.SensitivityOk);
        bool overall = failPairs == 0 && sensFail == 0;
        string headline = overall
            ? $"全部 {pairs.Count} 个配合级差均满足（CTI≥{opt.CtiS:F2}s），{relayDtos.Count} 级保护整定与热稳定校核通过"
            : $"发现 {failPairs} 处配合失败、{sensFail} 处灵敏度不足，详见红色条目与单线图标注";

        var report = new CalcReport
        {
            NetworkName = net.Name,
            Scenario = net.Scenario,
            BaseMva = opt.BaseMva,
            Buses = busDtos,
            Relays = relayDtos.OrderBy(r => r.LevelTag).ToList(),
            Checks = checkDtos,
            Issues = issues,
            Curves = curveDtos,
            Summary = new SummaryDto
            {
                BusCount = net.Buses.Count,
                BranchCount = net.Branches.Count,
                RelayCount = relayDtos.Count,
                PairCount = pairs.Count,
                PassCount = checkDtos.Count - failPairs,
                FailCount = failPairs,
                SensitivityFailCount = sensFail,
                OverallOk = overall,
                Headline = headline,
            },
            FormulaNotes = new List<string>
            {
                "三相短路：I₃ = c·U_av / (√3·Z₁Σ)，标幺值 I₃* = c / Z₁*（S_B=100MVA，U_av=110/10.5/0.4kV）。",
                "单相接地（对称分量）：I₁=I₂= c·E/(Z₁Σ+Z₂Σ+Z₀Σ)，接地故障电流 I₁g = 3I₁；Z₀ 由零序网络（线路零序阻抗、YNd/Dyn 变压器零序漏抗、接地变与 3R_n）节点导纳求解。",
                "最大/最小方式：电源短路容量取 S_sc,max=2500MVA 与 S_sc,min=800MVA，电压系数 c_max=1.05、c_min=0.95。",
                "动作电流：I_op = K_rel·I_L,max（K_rel=1.25），并取变压器额定电流下限；灵敏系数 K_sen = I_k,min(支路末端)/I_op ≥ 1.3。",
                "反时限曲线（IEC）：SI t=TMS·0.14/(r^0.02−1)；VI t=TMS·13.5/(r−1)；EI t=TMS·80/(r²−1)；LTI t=TMS·120/(r−1)，r=I/I_op。",
                "级差配合：下级出口最大短路电流下 t_上 ≥ t_下 + Δt（Δt=CTI=0.30s）；TMS 由末端向电源逐对求解并在全电流范围扫描取最劣点。",
                "热稳定：I_k²·t ≤ I_th²·t_th（电缆按 I²t=(K·A)²，铜芯 XLPE K=143）；保护切除时间不得超过设备允许时间。",
            },
        };
        return report;
    }

    // ---------- 辅助 ----------

    private static Bus LocationBus(Relay r, Network net)
    {
        if (!string.IsNullOrEmpty(r.LocationBusId) && net.Buses.Any(b => b.Id == r.LocationBusId))
            return net.Buses.First(b => b.Id == r.LocationBusId);
        var br = net.Branches.First(b => b.Id == r.BranchId);
        var id = r.CtSide.Equals("Child", StringComparison.OrdinalIgnoreCase) ? br.ChildBusId : br.ParentBusId;
        return net.Buses.First(b => b.Id == id);
    }

    private static HashSet<string> SubtreeBusIds(Branch root, Dictionary<string, List<Branch>> outgoing)
    {
        var set = new HashSet<string> { root.ChildBusId };
        var queue = new Queue<string>();
        queue.Enqueue(root.ChildBusId);
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            if (outgoing.TryGetValue(cur, out var list))
            {
                foreach (var b in list)
                {
                    if (set.Add(b.ChildBusId)) queue.Enqueue(b.ChildBusId);
                }
            }
        }
        return set;
    }

    private static List<double> BuildScan(double lo, double hi, int n)
    {
        var list = new List<double>();
        if (hi <= lo) { list.Add(hi > 0 ? hi : lo); return list; }
        double l0 = Math.Log10(lo), l1 = Math.Log10(hi);
        for (int k = 0; k < n; k++)
            list.Add(Math.Pow(10, l0 + (l1 - l0) * k / (n - 1)));
        return list;
    }

    /// <summary>扫描电流下限：下级保护范围内最小运行方式最小短路电流，且高于其动作电流。</summary>
    private static double ScanLowBound(
        Relay d, Branch dBranch, Dictionary<string, List<Branch>> outgoing,
        ScResult sc, double ipPuD)
    {
        var zone = SubtreeBusIds(dBranch, outgoing);
        double zoneMinPu = zone.Min(id => sc.Min[id].I3Pu);
        return Math.Max(ipPuD * 1.02, zoneMinPu);
    }

    /// <summary>计算某配合对满足 CTI(含设计裕度) 所需上级 TMS（全扫描取最大）及最劣工况。</summary>
    private static ReqInfo ComputeTmsRequirement(
        Pair p, double tmsD, Network net, ScResult sc,
        Dictionary<string, double> ipA,
        Dictionary<string, List<Branch>> outgoing, CalcOptions opt)
    {
        var uLoc = LocationBus(p.U, net);
        var dLoc = LocationBus(p.D, net);
        double ibU = sc.IBaseA(uLoc.VoltageKv);
        double ibD = sc.IBaseA(dLoc.VoltageKv);
        double ipPuU = ipA[p.U.Id] / ibU;
        double ipPuD = ipA[p.D.Id] / ibD;
        double iHi = sc.Max[p.CoordBusId].I3Pu;
        double cti = p.D.CtiOverrideS ?? opt.CtiS;
        double target = cti + opt.CtiDesignMarginS;   // 整定目标级差（含裕度）

        var dBranch = net.Branches.First(b => b.Id == p.D.BranchId);
        double iLo = ScanLowBound(p.D, dBranch, outgoing, sc, ipPuD);

        double best = opt.TmsMin;
        double bestIpu = 0;
        var samples = BuildScan(iLo, iHi, opt.CurveScanPoints);
        foreach (var ipu in samples)
        {
            double rU = ipu / ipPuU;
            double rD = ipu / ipPuD;
            if (rU <= 1.0001 || rD <= 1.0001) continue;
            double fD = CurveMath.Factor(p.D.CurveType, rD);
            double fU = CurveMath.Factor(p.U.CurveType, rU);
            if (double.IsInfinity(fD) || double.IsInfinity(fU) || fU <= 0) continue;
            double tD = tmsD * fD;
            double req = (tD + target) / fU;
            if (req > best) { best = req; bestIpu = ipu; }
        }
        return new ReqInfo(best, bestIpu);
    }

    /// <summary>热稳定常数 K_th = I_th²·t_th (kA²·s) 或 (K·A/1000)²。0=未建模。</summary>
    private static double ThermalConst(Branch b)
    {
        if (b.ThermalIka > 0)
            return b.ThermalIka * b.ThermalIka * Math.Max(0.1, b.ThermalS);
        if (b.ThermalK is { } k && b.ConductorAreaMm2 is { } a && a > 0)
        {
            double kA = k * a / 1000.0;
            return kA * kA;
        }
        return 0;
    }

    private static double Clamp(double v, double lo, double hi) => Math.Max(lo, Math.Min(hi, v));
    private static double Round(double v, int digits) =>
        double.IsNaN(v) || double.IsInfinity(v) ? 0 : Math.Round(v, digits);

    private sealed record Pair(Relay U, Relay D, string CoordBusId);
    private sealed record ReqInfo(double RequiredTms, double BindingIpu);
}
