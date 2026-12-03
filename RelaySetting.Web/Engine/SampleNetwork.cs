namespace RelaySetting.Engine;

/// <summary>
/// 虚构的示例配电网（数据均为演示用，不对应真实工程）：
/// 110kV 系统 → 31.5MVA YNd 主变 → 10.5kV 母线（接地变+10Ω 小电阻）
/// → 三条辐射馈线：化工线（深链：开关站→1.6MVA Dyn 配变→0.4kV 主进→风机馈线，五级保护）、
///   办公线（800kVA）、仓储线（500kVA）。
/// scenario=conflict 时把风机回路 R4 误设为标准反时限 TMS=0.9（原应为 VI 快速曲线），
/// 迫使上级 R3 放慢到超出 1.6MVA 配变热稳定允许时间，P04 一对配合失败并明确指出 R3/R4 级。
/// </summary>
public static class SampleNetwork
{
    public static Network Create(string? scenario)
    {
        var net = BuildNormal();
        if (string.Equals(scenario, "conflict", StringComparison.OrdinalIgnoreCase))
        {
            net.Scenario = "conflict";
            net.Name = "某供电设计院·10kV 辐射状配电网示例（配合冲突演示）";
            var r4 = net.Relays.First(r => r.Id == "R4");
            r4.CurveType = "SI";            // 风机馈线本应使用非常反时限 VI
            r4.TmsOverride = 0.90;          // 时间倍数过大、切除过慢
            r4.Note = "冲突演示：R4 被误设为 SI / TMS=0.90";
        }
        else
        {
            net.Scenario = "normal";
        }
        return net;
    }

    private static Network BuildNormal()
    {
        var net = new Network
        {
            Name = "某供电设计院·城东 10kV 辐射状配电网（虚构示例）",
            Description = "110/10.5kV 变电站一台 31.5MVA 主变，10kV 单母线经接地变小电阻接地；" +
                          "三条辐射馈线，化工线带五级过流保护配合链。所有参数为虚构演示数据。",
            Source = new Source
            {
                BusId = "B110",
                SscMaxMva = 2500,
                SscMinMva = 800,
                Z2Ratio = 1.0,
                Z0Ratio = 1.2,
            },
            Options = new CalcOptions
            {
                BaseMva = 100,
                CMax = 1.05,
                CMin = 0.95,
                CtiS = 0.30,
                LeafTms = 0.10,
                TmsMin = 0.05,
                TmsMax = 1.20,
                PickupMargin = 1.25,
                SensitivityRequired = 1.30,
            },
        };

        // ---------------- 母线 ----------------
        net.Buses.AddRange(new[]
        {
            new Bus { Id = "B110",  Name = "110kV 变电站母线",        VoltageKv = 110 },
            new Bus { Id = "B10",   Name = "10kV Ⅰ段母线",           VoltageKv = 10.5 },
            new Bus { Id = "BS1",   Name = "化工开关站 10kV 母线",    VoltageKv = 10.5 },
            new Bus { Id = "BT2",   Name = "化工 1#配变 10kV 侧",     VoltageKv = 10.5 },
            new Bus { Id = "B04",   Name = "化工车间 0.4kV 母线",     VoltageKv = 0.4 },
            new Bus { Id = "BL4",   Name = "风机回路配电箱 0.4kV",    VoltageKv = 0.4 },
            new Bus { Id = "BT3",   Name = "办公配变 10kV 侧",        VoltageKv = 10.5 },
            new Bus { Id = "B042",  Name = "办公楼 0.4kV 母线",        VoltageKv = 0.4 },
            new Bus { Id = "BT4",   Name = "仓储配变 10kV 侧",        VoltageKv = 10.5 },
            new Bus { Id = "B043",  Name = "仓库 0.4kV 母线",         VoltageKv = 0.4 },
        });

        // ---------------- 支路（变压器 + 线路/电缆） ----------------
        net.Branches.AddRange(new[]
        {
            new Branch
            {
                Id = "T1", Name = "1#主变 SZ11-31500/110", Kind = "Transformer",
                ParentBusId = "B110", ChildBusId = "B10",
                SnMva = 31.5, UkPercent = 10.5, UhKv = 110, UlKv = 10.5,
                VectorGroup = "YNd11", Z0Ratio = 0.9,
                ThermalIka = 18, ThermalS = 2.0, RatedCurrentA = 1732,
            },
            new Branch
            {
                Id = "L1", Name = "化工线 YJV22-3×300 电缆", Kind = "Cable",
                ParentBusId = "B10", ChildBusId = "BS1",
                LengthKm = 2.5,
                R1OhmPerKm = 0.0601, X1OhmPerKm = 0.083,
                R0OhmPerKm = 0.25, X0OhmPerKm = 0.30,
                RatedCurrentA = 430, ThermalK = 143, ConductorAreaMm2 = 300,
            },
            new Branch
            {
                Id = "L2", Name = "化工车间进线 YJV22-3×120", Kind = "Cable",
                ParentBusId = "BS1", ChildBusId = "BT2",
                LengthKm = 0.8,
                R1OhmPerKm = 0.153, X1OhmPerKm = 0.087,
                R0OhmPerKm = 0.50, X0OhmPerKm = 0.35,
                RatedCurrentA = 260, ThermalK = 143, ConductorAreaMm2 = 120,
            },
            new Branch
            {
                Id = "T2", Name = "化工车间 1#配变 SCB14-1600/10", Kind = "Transformer",
                ParentBusId = "BT2", ChildBusId = "B04",
                SnMva = 1.6, UkPercent = 6.0, UhKv = 10.5, UlKv = 0.4,
                VectorGroup = "Dyn11", Z0Ratio = 1.0,
                ThermalIka = 30, ThermalS = 2.0, RatedCurrentA = 2309,
            },
            new Branch
            {
                Id = "L3", Name = "风机回路 YJV-4×95", Kind = "Cable",
                ParentBusId = "B04", ChildBusId = "BL4",
                LengthKm = 0.15,
                R1OhmPerKm = 0.193, X1OhmPerKm = 0.080,
                R0OhmPerKm = 0.25, X0OhmPerKm = 0.10,
                RatedCurrentA = 250, ThermalK = 143, ConductorAreaMm2 = 95,
            },
            new Branch
            {
                Id = "L4", Name = "办公线 YJV22-3×185 电缆", Kind = "Cable",
                ParentBusId = "B10", ChildBusId = "BT3",
                LengthKm = 1.2,
                R1OhmPerKm = 0.100, X1OhmPerKm = 0.080,
                R0OhmPerKm = 0.30, X0OhmPerKm = 0.30,
                RatedCurrentA = 370, ThermalK = 143, ConductorAreaMm2 = 185,
            },
            new Branch
            {
                Id = "T3", Name = "办公楼配变 SCB14-800/10", Kind = "Transformer",
                ParentBusId = "BT3", ChildBusId = "B042",
                SnMva = 0.8, UkPercent = 4.5, UhKv = 10.5, UlKv = 0.4,
                VectorGroup = "Dyn11", Z0Ratio = 1.0,
                ThermalIka = 25, ThermalS = 2.0, RatedCurrentA = 1155,
            },
            new Branch
            {
                Id = "L5", Name = "仓储线 YJV22-3×70 电缆", Kind = "Cable",
                ParentBusId = "B10", ChildBusId = "BT4",
                LengthKm = 2.0,
                R1OhmPerKm = 0.268, X1OhmPerKm = 0.085,
                R0OhmPerKm = 0.55, X0OhmPerKm = 0.35,
                RatedCurrentA = 210, ThermalK = 143, ConductorAreaMm2 = 70,
            },
            new Branch
            {
                Id = "T4", Name = "仓库配变 SCB14-500/10", Kind = "Transformer",
                ParentBusId = "BT4", ChildBusId = "B043",
                SnMva = 0.5, UkPercent = 4.0, UhKv = 10.5, UlKv = 0.4,
                VectorGroup = "Dyn11", Z0Ratio = 1.0,
                ThermalIka = 20, ThermalS = 2.0, RatedCurrentA = 722,
            },
        });

        // ---------------- 零序对地通路 ----------------
        net.Shunts.Add(new Shunt
        {
            Id = "G1",
            Name = "10kV 接地变(630kVA)+中性点小电阻 10Ω",
            BusId = "B10",
            Kind = "GroundingTransformer",
            Z0Ohm = 2.0,
            NeutralResistorOhm = 10.0,
        });

        // ---------------- 负荷 ----------------
        net.Loads.AddRange(new[]
        {
            new Load { Id = "LD1", Name = "化工车间工艺负荷", BusId = "B04",  Pkw = 1200, Cosphi = 0.85, HasMotor = true },
            new Load { Id = "LD2", Name = "风机/水泵回路",     BusId = "BL4", Pkw = 200,  Cosphi = 0.80, HasMotor = true },
            new Load { Id = "LD3", Name = "办公楼照明空调",   BusId = "B042",Pkw = 450,  Cosphi = 0.85 },
            new Load { Id = "LD4", Name = "仓库动力照明",     BusId = "B043",Pkw = 260,  Cosphi = 0.80 },
        });

        // ---------------- 保护继电器（每级过流） ----------------
        net.Relays.AddRange(new[]
        {
            new Relay
            {
                Id = "R0", Name = "1#主变 10kV 侧过流保护", LevelTag = "Ⅰ级·主变后备",
                BranchId = "T1", CtSide = "Child", LocationBusId = "B10",
                CtPrimaryA = 2000, CtSecondaryA = 5,
                CurveType = "SI", PickupFloorA = 2000,
            },
            new Relay
            {
                Id = "R1", Name = "化工线出线过流保护", LevelTag = "Ⅱ级·10kV 馈线",
                BranchId = "L1", CtSide = "Parent", LocationBusId = "B10",
                CtPrimaryA = 600, CtSecondaryA = 5, CurveType = "SI",
            },
            new Relay
            {
                Id = "R2", Name = "化工进线(1#配变高压)过流", LevelTag = "Ⅲ级·开关站馈线",
                BranchId = "L2", CtSide = "Parent", LocationBusId = "BS1",
                CtPrimaryA = 150, CtSecondaryA = 5, CurveType = "SI",
            },
            new Relay
            {
                Id = "R3", Name = "化工车间 0.4kV 主进过流", LevelTag = "Ⅳ级·低压主开关",
                BranchId = "T2", CtSide = "Child", LocationBusId = "B04",
                CtPrimaryA = 2500, CtSecondaryA = 5, CurveType = "SI",
            },
            new Relay
            {
                Id = "R4", Name = "风机回路 0.4kV 馈线过流", LevelTag = "Ⅴ级·低压馈线",
                BranchId = "L3", CtSide = "Parent", LocationBusId = "B04",
                CtPrimaryA = 400, CtSecondaryA = 5, CurveType = "VI",
            },
            new Relay
            {
                Id = "R5", Name = "办公线出线过流保护", LevelTag = "Ⅱ级·10kV 馈线",
                BranchId = "L4", CtSide = "Parent", LocationBusId = "B10",
                CtPrimaryA = 100, CtSecondaryA = 5, CurveType = "SI",
            },
            new Relay
            {
                Id = "R6", Name = "办公楼 0.4kV 主进过流", LevelTag = "Ⅲ级·低压主开关",
                BranchId = "T3", CtSide = "Child", LocationBusId = "B042",
                CtPrimaryA = 1600, CtSecondaryA = 5, CurveType = "SI",
            },
            new Relay
            {
                Id = "R7", Name = "仓储线出线过流保护", LevelTag = "Ⅱ级·10kV 馈线",
                BranchId = "L5", CtSide = "Parent", LocationBusId = "B10",
                CtPrimaryA = 150, CtSecondaryA = 5, CurveType = "SI",
            },
            new Relay
            {
                Id = "R8", Name = "仓库 0.4kV 主进过流", LevelTag = "Ⅲ级·低压主开关",
                BranchId = "T4", CtSide = "Child", LocationBusId = "B043",
                CtPrimaryA = 1000, CtSecondaryA = 5, CurveType = "SI",
            },
        });

        return net;
    }
}
