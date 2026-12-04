namespace RelaySetting.Engine;

/// <summary>
/// 虚构的示例辐射状配电网（仅用于演示与校核，参数为工程典型量级的虚构数据）：
/// 110kV 系统 → 31.5MVA 主变 YNd11 → 10kV I 段母线（12Ω 小电阻接地）
///   ├─ F1 电缆首段 → 柱上分段 → T2 800kVA → 0.4kV 1#车间（主干链 A）
///   │                     └─ 分支电缆 → T3 500kVA → 0.4kV 2#车间（分支链 B）
///   ├─ F2 架空线 3.2km → 分段 → T4 1000kVA → 0.4kV 3#车间（链 C）
///   └─ F3 3×35 小截面电缆 2.2km → T5 1600kVA → 0.4kV 4#车间（链 D：
///      小截面电缆热稳定偏紧 + 大变压器，刻意形成“级差要求 vs 热稳定”冲突）
/// </summary>
public static class SeedNetwork
{
    public static Network Build()
    {
        var net = new Network
        {
            Name = "某工业园 110/10kV 辐射状配电网（虚构示例）",
            Source = new SourceEquivalent
            {
                Name = "系统 110kV 等值电源",
                NodeId = "SRC",
                VoltageKv = 110,
                SscMaxMva = 6000,
                SscMinMva = 2500,
                Z0OverZ1 = 1.0,
                Z2OverZ1 = 1.0
            },
            Options = new CalcOptions
            {
                CoordinationIntervalS = 0.30,
                LoadFactor = 1.30,
                SensitivityFactor = 1.5,
                BreakerTimeS = 0.08,
                ThermalMargin = 1.0,
                AllowCurveSwitch = true
            }
        };

        // ---------------- 节点（母线） ----------------
        net.Nodes.AddRange(new[]
        {
            new BusNode { Id = "SRC",  Name = "系统电源 110kV",      VoltageKv = 110, X = 70,  Y = 110, BusDir = "h", IsSource = true },
            new BusNode { Id = "N1",   Name = "110kV 变电站母线",    VoltageKv = 110, X = 260, Y = 110, BusDir = "v" },
            new BusNode { Id = "N2",   Name = "10kV I 段母线",       VoltageKv = 10,  X = 700, Y = 110, BusDir = "h", NeutralDeviceId = "ND1" },
            new BusNode { Id = "N3",   Name = "F1 柱上分段点 B1",    VoltageKv = 10,  X = 1080,Y = 110, BusDir = "v" },
            new BusNode { Id = "N4",   Name = "T2 高压侧（1#变）",   VoltageKv = 10,  X = 1080,Y = 300, BusDir = "h" },
            new BusNode { Id = "N5",   Name = "0.4kV 1#母线",        VoltageKv = 0.4, X = 1080,Y = 480, BusDir = "h" },
            new BusNode { Id = "N6",   Name = "1#车间低压母线",      VoltageKv = 0.4, X = 1080,Y = 640, BusDir = "h" },
            new BusNode { Id = "N7",   Name = "T3 高压侧（2#变）",   VoltageKv = 10,  X = 1260,Y = 280, BusDir = "h" },
            new BusNode { Id = "N8",   Name = "0.4kV 2#母线",        VoltageKv = 0.4, X = 1260,Y = 460, BusDir = "h" },
            new BusNode { Id = "N9",   Name = "2#车间低压母线",      VoltageKv = 0.4, X = 1260,Y = 640, BusDir = "h" },
            new BusNode { Id = "N10",  Name = "F2 柱上分段点 B2",    VoltageKv = 10,  X = 640, Y = 330, BusDir = "v" },
            new BusNode { Id = "N11",  Name = "T4 高压侧（3#变）",   VoltageKv = 10,  X = 430, Y = 330, BusDir = "h" },
            new BusNode { Id = "N12",  Name = "0.4kV 3#母线",        VoltageKv = 0.4, X = 430, Y = 510, BusDir = "h" },
            new BusNode { Id = "N13",  Name = "3#车间低压母线",      VoltageKv = 0.4, X = 430, Y = 690, BusDir = "h" },
            new BusNode { Id = "N14",  Name = "T5 高压侧（4#变）",   VoltageKv = 10,  X = 900, Y = 720, BusDir = "h" },
            new BusNode { Id = "N15",  Name = "0.4kV 4#母线",        VoltageKv = 0.4, X = 900, Y = 900, BusDir = "h" },
            new BusNode { Id = "N16",  Name = "4#车间低压母线",      VoltageKv = 0.4, X = 900, Y = 1070,BusDir = "h" }
        });

        // ---------------- 线路 ----------------
        net.Lines.AddRange(new[]
        {
            new LineBranch
            {
                Id = "L0", Name = "110kV 进线 LGJ-400 ×0.8km", FromNodeId = "SRC", ToNodeId = "N1",
                LineType = "架空", LengthKm = 0.8,
                R1PerKm = 0.074, X1PerKm = 0.405, R0PerKm = 0.27, X0PerKm = 1.15,
                ThermalIka = 31.5, ThermalTimeS = 2.0
            },
            new LineBranch
            {
                Id = "L1", Name = "F1 首段电缆 YJV22-3×300 ×0.9km", FromNodeId = "N2", ToNodeId = "N3",
                LineType = "电缆", LengthKm = 0.9,
                R1PerKm = 0.060, X1PerKm = 0.075, R0PerKm = 0.11, X0PerKm = 0.18,
                ThermalIka = 30.0, ThermalTimeS = 2.0
            },
            new LineBranch
            {
                Id = "L2", Name = "F1 干线架空绝缘 JKLYJ-240 ×1.4km", FromNodeId = "N3", ToNodeId = "N4",
                LineType = "架空绝缘", LengthKm = 1.4,
                R1PerKm = 0.125, X1PerKm = 0.100, R0PerKm = 0.35, X0PerKm = 0.90,
                ThermalIka = 16.0, ThermalTimeS = 2.0
            },
            new LineBranch
            {
                Id = "L4", Name = "1#变低压电缆 YJV-4×185 ×0.06km", FromNodeId = "N5", ToNodeId = "N6",
                LineType = "电缆", LengthKm = 0.06,
                R1PerKm = 0.099, X1PerKm = 0.075, R0PerKm = 0.15, X0PerKm = 0.10,
                ThermalIka = 20.0, ThermalTimeS = 2.0
            },
            new LineBranch
            {
                Id = "L3", Name = "F1 分支电缆 YJV22-3×70 ×0.6km", FromNodeId = "N3", ToNodeId = "N7",
                LineType = "电缆", LengthKm = 0.6,
                R1PerKm = 0.268, X1PerKm = 0.078, R0PerKm = 0.45, X0PerKm = 0.16,
                ThermalIka = 10.0, ThermalTimeS = 1.2
            },
            new LineBranch
            {
                Id = "L5", Name = "2#变低压电缆 YJV-4×120 ×0.08km", FromNodeId = "N8", ToNodeId = "N9",
                LineType = "电缆", LengthKm = 0.08,
                R1PerKm = 0.153, X1PerKm = 0.080, R0PerKm = 0.22, X0PerKm = 0.11,
                ThermalIka = 16.0, ThermalTimeS = 2.0
            },
            new LineBranch
            {
                Id = "L7", Name = "F2 架空干线 LGJ-185 ×3.2km", FromNodeId = "N2", ToNodeId = "N10",
                LineType = "架空", LengthKm = 3.2,
                R1PerKm = 0.170, X1PerKm = 0.400, R0PerKm = 0.30, X0PerKm = 1.10,
                ThermalIka = 12.5, ThermalTimeS = 2.0
            },
            new LineBranch
            {
                Id = "L8", Name = "F2 支线 LGJ-95 ×1.1km", FromNodeId = "N10", ToNodeId = "N11",
                LineType = "架空", LengthKm = 1.1,
                R1PerKm = 0.330, X1PerKm = 0.420, R0PerKm = 0.45, X0PerKm = 1.20,
                ThermalIka = 9.0, ThermalTimeS = 2.0
            },
            new LineBranch
            {
                Id = "L6", Name = "3#变低压电缆 YJV-4×240 ×0.05km", FromNodeId = "N12", ToNodeId = "N13",
                LineType = "电缆", LengthKm = 0.05,
                R1PerKm = 0.075, X1PerKm = 0.070, R0PerKm = 0.12, X0PerKm = 0.09,
                ThermalIka = 25.0, ThermalTimeS = 2.0
            },
            new LineBranch
            {
                Id = "L9", Name = "F3 电缆 YJV22-3×35 ×2.2km（老旧小截面）", FromNodeId = "N2", ToNodeId = "N14",
                LineType = "电缆", LengthKm = 2.2,
                R1PerKm = 0.550, X1PerKm = 0.082, R0PerKm = 0.90, X0PerKm = 0.18,
                ThermalIka = 6.0, ThermalTimeS = 1.0
            },
            new LineBranch
            {
                Id = "L10", Name = "4#变低压母线槽 2000A ×0.12km", FromNodeId = "N15", ToNodeId = "N16",
                LineType = "母线槽", LengthKm = 0.12,
                R1PerKm = 0.020, X1PerKm = 0.050, R0PerKm = 0.03, X0PerKm = 0.06,
                ThermalIka = 40.0, ThermalTimeS = 2.0
            }
        });

        // ---------------- 变压器 ----------------
        net.Transformers.AddRange(new[]
        {
            new TransformerBranch
            {
                Id = "T1", Name = "1#主变 SZ11-31500/110 31.5MVA Uk10.5% YNd11",
                FromNodeId = "N1", ToNodeId = "N2", SnMva = 31.5, UkPercent = 10.5,
                VectorGroup = "YNd11", Z0OverZ1 = 1.0, ThermalIka = 25.0, ThermalTimeS = 2.0, LossKw = 148
            },
            new TransformerBranch
            {
                Id = "T2", Name = "2#配变 S13-800/10 800kVA Uk4.5% Dyn11",
                FromNodeId = "N4", ToNodeId = "N5", SnMva = 0.8, UkPercent = 4.5,
                VectorGroup = "Dyn11", Z0OverZ1 = 1.0, ThermalIka = 16.0, ThermalTimeS = 2.0, LossKw = 7.5
            },
            new TransformerBranch
            {
                Id = "T3", Name = "3#配变 S13-500/10 500kVA Uk4.5% Dyn11",
                FromNodeId = "N7", ToNodeId = "N8", SnMva = 0.5, UkPercent = 4.5,
                VectorGroup = "Dyn11", Z0OverZ1 = 1.0, ThermalIka = 10.0, ThermalTimeS = 2.0, LossKw = 5.2
            },
            new TransformerBranch
            {
                Id = "T4", Name = "4#配变 S13-1000/10 1000kVA Uk4.5% Dyn11",
                FromNodeId = "N11", ToNodeId = "N12", SnMva = 1.0, UkPercent = 4.5,
                VectorGroup = "Dyn11", Z0OverZ1 = 1.0, ThermalIka = 20.0, ThermalTimeS = 2.0, LossKw = 10.3
            },
            new TransformerBranch
            {
                Id = "T5", Name = "5#配变 S13-1600/10 1600kVA Uk6.0% Dyn11",
                FromNodeId = "N14", ToNodeId = "N15", SnMva = 1.6, UkPercent = 6.0,
                VectorGroup = "Dyn11", Z0OverZ1 = 1.0, ThermalIka = 25.0, ThermalTimeS = 2.0, LossKw = 16.5
            }
        });

        // ---------------- 中性点接地装置 ----------------
        net.NeutralDevices.Add(new NeutralDevice
        {
            Id = "ND1", Name = "10kV 小电阻接地装置（接地变+12Ω）", NodeId = "N2",
            ResistanceOhm = 12.0, GroundingTransformerZ0Ohm = 3.0
        });

        // ---------------- 负荷 ----------------
        net.Loads.AddRange(new[]
        {
            new LoadItem { Id = "LD1", Name = "1#车间 机加工负荷",   NodeId = "N6",  PowerKva = 700,  DemandFactor = 0.85, MotorGroup = true },
            new LoadItem { Id = "LD2", Name = "2#车间 装配负荷",     NodeId = "N9",  PowerKva = 400,  DemandFactor = 0.80, MotorGroup = false },
            new LoadItem { Id = "LD3", Name = "3#车间 水泵风机负荷", NodeId = "N13", PowerKva = 900,  DemandFactor = 0.90, MotorGroup = true },
            new LoadItem { Id = "LD4", Name = "4#车间 注塑电机负荷", NodeId = "N16", PowerKva = 1400, DemandFactor = 0.90, MotorGroup = true }
        });

        // ---------------- 保护继电器（初始定值留空，由自动整定写入） ----------------
        RelayDevice R(string id, string name, string node, string branch, string level, double ct, double tmsMax = 1.0)
            => new()
            {
                Id = id, Name = name, NodeId = node, ProtectedBranchId = branch, Level = level,
                CtPrimaryA = ct, CtSecondaryA = 5, PickupA = 0, Tms = 0,
                Curve = CurveKind.StandardInverse, TmsMax = tmsMax, TmsStep = 0.01, Auto = true
            };

        net.Relays.AddRange(new[]
        {
            R("R01", "501 主变10kV侧过流保护", "N2", "T1",  "主变后备",   2000, tmsMax: 2.0),
            R("R02", "QF1 F1馈线出口保护",      "N2", "L1",  "10kV馈线",   200),
            R("R03", "QF2 F1柱上分段保护",      "N3", "L2",  "干线分段",   300),
            R("R04", "FU1 T2配变高压保护",      "N4", "T2",  "配变高压侧", 75),
            R("R05", "QF4 1#变低压总开关",      "N5", "L4",  "0.4kV总开关", 1500),
            R("R06", "QF5 F1分支开关保护",      "N3", "L3",  "分支线",     100),
            R("R07", "FU2 T3配变高压保护",      "N7", "T3",  "配变高压侧", 50),
            R("R08", "QF6 2#变低压总开关",      "N8", "L5",  "0.4kV总开关", 800),
            R("R09", "QF7 F2馈线出口保护",      "N2", "L7",  "10kV馈线",   300),
            R("R10", "QF8 F2柱上分段保护",      "N10", "L8", "干线分段",   200),
            R("R11", "FU3 T4配变高压保护",      "N11", "T4",  "配变高压侧", 100),
            R("R12", "QF9 3#变低压总开关",      "N12", "L6",  "0.4kV总开关", 1200),
            R("R13", "QF10 F3馈线出口保护",     "N2", "L9",  "10kV馈线",   200),
            R("R14", "FU4 T5配变高压保护",      "N14", "T5",  "配变高压侧", 150),
            R("R15", "QF11 4#变低压总开关",     "N15", "L10", "0.4kV总开关", 2500)
        });

        // ---------------- 配合链（上游 → 下游） ----------------
        net.Chains.AddRange(new[]
        {
            new CoordinationChain { Id = "CH-A", Name = "F1 主干链（T2 / 1#车间）", RelayIds = new() { "R01", "R02", "R03", "R04", "R05" } },
            new CoordinationChain { Id = "CH-B", Name = "F1 分支链（T3 / 2#车间）", RelayIds = new() { "R02", "R06", "R07", "R08" } },
            new CoordinationChain { Id = "CH-C", Name = "F2 馈线链（T4 / 3#车间）", RelayIds = new() { "R01", "R09", "R10", "R11", "R12" } },
            new CoordinationChain { Id = "CH-D", Name = "F3 馈线链（T5 / 4#车间·难点）", RelayIds = new() { "R01", "R13", "R14", "R15" } }
        });

        return net;
    }
}
