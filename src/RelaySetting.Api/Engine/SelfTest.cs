using System.Text;

namespace RelaySetting.Engine;

/// <summary>命令行自检：dotnet run -- --selftest。打印短路电流/整定/配合报告并做不变量断言。</summary>
public static class SelfTest
{
    public static int Run()
    {
        var sb = new StringBuilder();
        void W(string s = "") { Console.WriteLine(s); sb.AppendLine(s); }

        var net = SeedNetwork.Build();
        var res = SettingEngine.Calculate(net, autoSet: true);

        W("================ 短路电流计算结果（对称分量法，100MVA 基准） ================");
        W($"{"节点",-14}{"电压kV",-8}{"I3max",-9}{"I3min",-9}{"I2min",-9}{"I1max",-9}{"I1min",-9}");
        foreach (var f in res.Faults)
            W($"{f.NodeName,-14}{f.VoltageKv,-8:0.##}{f.I3phMaxKa,-9:0.000}{f.I3phMinKa,-9:0.000}" +
              $"{f.I2phMinKa,-9:0.000}{f.I1phMaxKa,-9:0.000}{f.I1phMinKa,-9:0.000}");

        W();
        W("================ 自动整定结果 ================");
        W($"{"继电器",-26}{"级别",-12}{"负荷A",-8}{"Ip min",-8}{"Ip max",-8}{"动作电流A",-9}{"曲线",-18}{"TMS",-7}{"灵敏系数",-8}{"热稳允许s",-10}{"切除s",-8}");
        foreach (var rr in res.RelayResults)
        {
            var r = net.Relays.First(x => x.Id == rr.RelayId);
            W($"{rr.Name,-26}{rr.Level,-12}{rr.LoadCurrentA,-8:0}{rr.PickupMinA,-8:0}{rr.PickupMaxA,-8:0}" +
              $"{rr.PickupA,-9:0}{CurveMath.Constants(r.Curve).Label.Split(' ')[0],-18}{r.Tms,-7:0.00}" +
              $"{rr.Sensitivity,-8:0.00}{(double.IsInfinity(rr.ThermalAllowS) ? "∞" : rr.ThermalAllowS.ToString("0.00")),-10}" +
              $"{rr.ClearTimeAtMaxFaultS,-8:0.00}");
        }

        W();
        W("================ 配合对校核（Δt=" + net.Options.CoordinationIntervalS + "s） ================");
        W($"{"配合对",-34}{"配合点",-16}{"Icoop上A",-9}{"t下s",-7}{"t上s",-7}{"裕度s",-7}{"结论"}");
        foreach (var p in res.Pairs)
            W($"{p.UpstreamName} → {p.DownstreamName,-10}{p.PointName,-16}{p.ICoopUpA,-9:0}" +
              $"{p.TDownS,-7:0.00}{p.TUpS,-7:0.00}{p.MarginS,-7:0.00}{(p.Pass ? "OK" : "FAIL: " + string.Join("; ", p.Reasons))}");

        W();
        W("================ 问题/提示 ================");
        foreach (var i in res.Issues)
            W($"[{i.Severity.ToUpper()}] {i.Title}\n    {i.Detail}\n    建议: {i.Suggestion}");

        // ---------------- 不变量断言 ----------------
        var failures = new List<string>();
        void Check(bool cond, string name, string detail)
        {
            W((cond ? "PASS " : "FAIL ") + name + " — " + detail);
            if (!cond) failures.Add(name);
        }
        var byNode = res.Faults.ToDictionary(f => f.NodeId);

        Check(byNode["N2"].I3phMaxKa is > 14 and < 18, "10kV母线三相最大电流量级",
            $"N2 I3max={byNode["N2"].I3phMaxKa:0.00} kA（预期 ~15.6）");
        Check(byNode["N2"].I3phMinKa < byNode["N2"].I3phMaxKa, "最大/最小方式单调",
            $"max={byNode["N2"].I3phMaxKa:0.00} > min={byNode["N2"].I3phMinKa:0.00}");
        Check(byNode["N5"].I3phMaxKa is > 18 and < 28, "T2低压侧三相电流量级",
            $"N5 I3max={byNode["N5"].I3phMaxKa:0.00} kA（预期 ~22-24）");
        Check(byNode["N2"].I1phMaxKa is > 0.3 and < 1.0, "小电阻接地单相电流量级",
            $"N2 I1max={byNode["N2"].I1phMaxKa:0.000} kA（12Ω 接地预期 ~0.4-0.6）");
        Check(byNode["N5"].I1phMaxKa > 5, "低压侧单相接地电流",
            $"N5 I1max={byNode["N5"].I1phMaxKa:0.00} kA（Dyn 本地零序通路，预期 >5kA）");
        Check(byNode["N2"].I1phMaxKa < byNode["N2"].I3phMaxKa * 0.1, "接地电阻主导零序",
            $"I1/I3={byNode["N2"].I1phMaxKa / byNode["N2"].I3phMaxKa:0.000}");

        // 链 A/B/C 时间配合应全部通过
        var normalPairs = res.Pairs.Where(p => p.ChainId is "CH-A" or "CH-B" or "CH-C").ToList();
        Check(normalPairs.All(p => p.Pass), "A/B/C 链全部时间配合通过",
            $"通过 {normalPairs.Count(p => p.Pass)}/{normalPairs.Count}");

        // 设计的难点链 D：R13（F3 小截面电缆馈线）必须触发热稳定/不可行问题并被明确点名
        var r13Issues = res.Issues.Where(i => i.RelayId == "R13" && i.Severity == "error").ToList();
        Check(r13Issues.Count >= 1, "F3 难点级 R13 报告阻断问题",
            string.Join(" | ", r13Issues.Select(i => i.Code + ":" + i.Title)));
        Check(res.Issues.Any(i => i.Code == "THERMAL" && i.RelayId == "R13"), "R13 热稳定冲突被识别",
            "应出现 THERMAL/R13");
        Check(res.Issues.Any(i => i.Code == "COORD_INFEASIBLE" && i.RelayId == "R13"), "R13 配合无解被识别",
            "应出现 COORD_INFEASIBLE/R13");
        var dPair = res.Pairs.FirstOrDefault(p => p.UpstreamId == "R13" && p.DownstreamId == "R14");
        Check(dPair is { Blocked: true }, "R13→R14 配合对标记约束冲突",
            dPair == null ? "未找到该配合对" : $"Blocked={dPair.Blocked}；{string.Join(" / ", dPair.BlockReasons)}");
        Check(res.Issues.Count(i => i.Severity == "error" && i.RelayId != "R13") == 0,
            "除 R13 难点链外无其它阻断错误",
            string.Join(" | ", res.Issues.Where(i => i.Severity == "error" && i.RelayId != "R13")
                .Select(i => i.Code + "/" + i.RelayId)));

        // 所有自动整定动作电流均为正且灵敏系数达标（R13 本身灵敏系数仍应很高）
        Check(res.RelayResults.All(r => r.PickupA > 0), "动作电流全部选出",
            string.Join(",", res.RelayResults.Select(r => $"{r.RelayId}={r.PickupA:0}")));
        Check(res.RelayResults.All(r => r.SensitivityOk), "全部继电器灵敏系数满足",
            $"最小灵敏系数={res.RelayResults.Min(r => r.Sensitivity):0.00}");

        W();
        if (failures.Count == 0)
        {
            W("SELFTEST OK：全部断言通过。");
            return 0;
        }
        W($"SELFTEST FAILED：{failures.Count} 项断言失败：{string.Join(", ", failures)}");
        return 1;
    }
}
