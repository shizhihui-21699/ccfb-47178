using System.Text.Json.Serialization;

namespace RelaySetting.Engine;

/// <summary>反时限曲线类型（IEC 60255 标准反时限 + 定时限）。</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CurveKind
{
    /// <summary>标准反时限 SI：t = TMS * 0.14 / ((I/Ip)^0.02 - 1)</summary>
    StandardInverse,
    /// <summary>非常反时限 VI：t = TMS * 13.5 / ((I/Ip)^1 - 1)</summary>
    VeryInverse,
    /// <summary>极度反时限 EI：t = TMS * 80 / ((I/Ip)^2 - 1)</summary>
    ExtremelyInverse,
    /// <summary>长时反时限 LTI：t = TMS * 120 / ((I/Ip)^1 - 1)</summary>
    LongTimeInverse,
    /// <summary>定时限：t = TMS（TMS 直接作为秒数）</summary>
    DefiniteTime
}

/// <summary>运行方式：最大方式（系统等值阻抗最小）/ 最小方式（阻抗最大）。</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OperatingMode { Max, Min }

/// <summary>母线/节点。坐标仅用于前端单线图布局。</summary>
public class BusNode
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>标称电压 kV（110 / 35 / 10 / 0.4）。</summary>
    public double VoltageKv { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>母线绘制方向：h 水平母排 / v 垂直母排。</summary>
    public string BusDir { get; set; } = "h";
    /// <summary>是否为系统电源节点（画电源符号）。</summary>
    public bool IsSource { get; set; }
    /// <summary>挂接在该母线上的中性点接地装置 Id（可为 null）。</summary>
    public string? NeutralDeviceId { get; set; }
}

/// <summary>线路支路（参数为单位长度值 × 长度）。</summary>
public class LineBranch
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string FromNodeId { get; set; } = "";
    public string ToNodeId { get; set; } = "";
    /// <summary>线路型式：电缆 / 架空绝缘 / 架空。</summary>
    public string LineType { get; set; } = "电缆";
    public double LengthKm { get; set; }
    /// <summary>正序电阻 Ω/km。</summary>
    public double R1PerKm { get; set; }
    /// <summary>正序电抗 Ω/km。</summary>
    public double X1PerKm { get; set; }
    /// <summary>零序电阻 Ω/km。</summary>
    public double R0PerKm { get; set; }
    /// <summary>零序电抗 Ω/km。</summary>
    public double X0PerKm { get; set; }
    /// <summary>热稳定短时耐受电流 kA（与 ThermalTimeS 对应）。</summary>
    public double ThermalIka { get; set; }
    /// <summary>热稳定试验时间 s。</summary>
    public double ThermalTimeS { get; set; }
}

/// <summary>变压器支路。阻抗以铭牌参数给出，引擎统一折算到基准容量。</summary>
public class TransformerBranch
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>高压侧节点。</summary>
    public string FromNodeId { get; set; } = "";
    /// <summary>低压侧节点。</summary>
    public string ToNodeId { get; set; } = "";
    /// <summary>额定容量 MVA。</summary>
    public double SnMva { get; set; }
    /// <summary>短路电压百分比 Uk%。</summary>
    public double UkPercent { get; set; }
    /// <summary>接线组别，如 YNd11、Dyn11。</summary>
    public string VectorGroup { get; set; } = "Dyn11";
    /// <summary>零序阻抗/正序阻抗比值（零序通路用）。</summary>
    public double Z0OverZ1 { get; set; } = 1.0;
    /// <summary>热稳定短时耐受电流 kA。</summary>
    public double ThermalIka { get; set; }
    public double ThermalTimeS { get; set; }
    /// <summary>额定空载/负载损耗（展示用，kW）。</summary>
    public double LossKw { get; set; }
}

/// <summary>中性点接地装置（小电阻接地 + 接地变等值）。</summary>
public class NeutralDevice
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string NodeId { get; set; } = "";
    /// <summary>接地电阻 Ω（中性点电阻）。</summary>
    public double ResistanceOhm { get; set; }
    /// <summary>接地变（或 ZN 接地变压器）零序等值阻抗 Ω，折算到所在电压侧。</summary>
    public double GroundingTransformerZ0Ohm { get; set; } = 2.0;
}

/// <summary>负荷。</summary>
public class LoadItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string NodeId { get; set; } = "";
    /// <summary>额定视在功率 kVA。</summary>
    public double PowerKva { get; set; }
    /// <summary>需要系数/同时系数 0~1。</summary>
    public double DemandFactor { get; set; } = 1.0;
    /// <summary>是否含电机群（自启动电流大，整定计入自启动系数）。</summary>
    public bool MotorGroup { get; set; }
}

/// <summary>过流保护（继电器/断路器保护装置）。</summary>
public class RelayDevice
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>安装母线节点。</summary>
    public string NodeId { get; set; } = "";
    /// <summary>主要保护的支路（线路或变压器）Id，用于热稳定校核。</summary>
    public string ProtectedBranchId { get; set; } = "";
    /// <summary>保护级别的中文标签。</summary>
    public string Level { get; set; } = "";
    /// <summary>电流互感器一次额定 A（展示/变比用）。</summary>
    public double CtPrimaryA { get; set; } = 600;
    public double CtSecondaryA { get; set; } = 5;
    /// <summary>动作电流（一次值 A）。0 表示由自动整定给出。</summary>
    public double PickupA { get; set; }
    /// <summary>反时限曲线。</summary>
    public CurveKind Curve { get; set; } = CurveKind.StandardInverse;
    /// <summary>时间倍数 TMS（定时限曲线时直接为秒）。0 表示自动。</summary>
    public double Tms { get; set; }
    /// <summary>继电器 TMS 整定上限（受装置量程限制）。</summary>
    public double TmsMax { get; set; } = 1.0;
    /// <summary>TMS 整定步长。</summary>
    public double TmsStep { get; set; } = 0.01;
    /// <summary>是否由自动整定写入（前端据此区分）。</summary>
    public bool Auto { get; set; } = true;
}

/// <summary>配合链：继电器按 电源→负荷 顺序排列，相邻构成配合对。</summary>
public class CoordinationChain
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>继电器 Id 序列（上游在前）。</summary>
    public List<string> RelayIds { get; set; } = new();
}

/// <summary>系统等值电源。</summary>
public class SourceEquivalent
{
    public string Name { get; set; } = "系统等值电源";
    public string NodeId { get; set; } = "";
    public double VoltageKv { get; set; } = 110;
    /// <summary>最大运行方式系统短路容量 MVA。</summary>
    public double SscMaxMva { get; set; } = 6000;
    /// <summary>最小运行方式系统短路容量 MVA。</summary>
    public double SscMinMva { get; set; } = 2500;
    /// <summary>系统零序/正序阻抗比 Z0s/Z1s。</summary>
    public double Z0OverZ1 { get; set; } = 1.0;
    /// <summary>系统负序/正序阻抗比（一般取 1）。</summary>
    public double Z2OverZ1 { get; set; } = 1.0;
}

/// <summary>整定计算全局选项。</summary>
public class CalcOptions
{
    /// <summary>上下级配合级差 s（微机保护一般 0.30s，电磁型 0.50s）。</summary>
    public double CoordinationIntervalS { get; set; } = 0.30;
    /// <summary>负荷可靠/自启动综合系数 K_rel·K_ss。</summary>
    public double LoadFactor { get; set; } = 1.30;
    /// <summary>灵敏系数要求 K_sen。</summary>
    public double SensitivityFactor { get; set; } = 1.5;
    /// <summary>断路器全分闸时间 s（继电器动作后）。</summary>
    public double BreakerTimeS { get; set; } = 0.08;
    /// <summary>热稳定校核裕度系数（要求 t_clear ≤ k·t_thermal）。</summary>
    public double ThermalMargin { get; set; } = 1.0;
    /// <summary>是否允许自动切换曲线族以满足配合。</summary>
    public bool AllowCurveSwitch { get; set; } = true;
}

/// <summary>完整网络模型。</summary>
public class Network
{
    public string Name { get; set; } = "示例辐射状配电网";
    public SourceEquivalent Source { get; set; } = new();
    public List<BusNode> Nodes { get; set; } = new();
    public List<LineBranch> Lines { get; set; } = new();
    public List<TransformerBranch> Transformers { get; set; } = new();
    public List<NeutralDevice> NeutralDevices { get; set; } = new();
    public List<LoadItem> Loads { get; set; } = new();
    public List<RelayDevice> Relays { get; set; } = new();
    public List<CoordinationChain> Chains { get; set; } = new();
    public CalcOptions Options { get; set; } = new();
}
