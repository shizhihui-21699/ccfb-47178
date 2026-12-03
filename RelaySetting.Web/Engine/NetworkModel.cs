namespace RelaySetting.Engine;

/// <summary>
/// 辐射状配电网模型。所有阻抗由设计员按铭牌/参数录入，
/// 计算引擎统一折算到 S_B = 100 MVA、各电压级平均额定电压 (110/10.5/0.4 kV) 的标幺值。
/// </summary>
public class Network
{
    public string Name { get; set; } = "某供电设计院·10kV 辐射状配电网示例";
    public string Description { get; set; } = "";

    public Source? Source { get; set; }

    public List<Bus> Buses { get; set; } = new();
    public List<Branch> Branches { get; set; } = new();
    public List<Load> Loads { get; set; } = new();
    public List<Shunt> Shunts { get; set; } = new();
    public List<Relay> Relays { get; set; } = new();

    public CalcOptions Options { get; set; } = new();

    /// <summary>场景标识：normal=整定通过的示例；conflict=故意制造配合冲突的演示。</summary>
    public string Scenario { get; set; } = "normal";
}

public class CalcOptions
{
    /// <summary>基准容量 MVA。</summary>
    public double BaseMva { get; set; } = 100;

    /// <summary>最大运行方式电压系数（GB/T 15544，高压侧取 1.05）。</summary>
    public double CMax { get; set; } = 1.05;

    /// <summary>最小运行方式电压系数。</summary>
    public double CMin { get; set; } = 0.95;

    /// <summary>级差配合时间 CTI (s)，微机保护一般取 0.30~0.40。</summary>
    public double CtiS { get; set; } = 0.30;

    /// <summary>自动整定在 CTI 之外额外预留的设计裕度 s（求解 TMS 时采用 t上≥t下+CTI+裕度）。</summary>
    public double CtiDesignMarginS { get; set; } = 0.05;

    /// <summary>最末端（下游）保护自动整定 TMS 的缺省值。</summary>
    public double LeafTms { get; set; } = 0.10;

    /// <summary>反时限 TMS 允许范围。</summary>
    public double TmsMin { get; set; } = 0.05;
    public double TmsMax { get; set; } = 1.20;

    /// <summary>动作电流可靠系数。</summary>
    public double PickupMargin { get; set; } = 1.25;

    /// <summary>灵敏系数要求（远末端最小短路电流 / 动作电流）。</summary>
    public double SensitivityRequired { get; set; } = 1.30;

    /// <summary>配合校核电流扫描点数。</summary>
    public int CurveScanPoints { get; set; } = 40;
}

/// <summary>系统等值电源（110kV 母线处）。</summary>
public class Source
{
    public string BusId { get; set; } = "";

    /// <summary>最大运行方式下系统短路容量 MVA（对应最小系统阻抗）。</summary>
    public double SscMaxMva { get; set; } = 2500;

    /// <summary>最小运行方式下系统短路容量 MVA（对应最大系统阻抗）。</summary>
    public double SscMinMva { get; set; } = 800;

    /// <summary>Z2/Z1（系统负序阻抗≈正序）。</summary>
    public double Z2Ratio { get; set; } = 1.0;

    /// <summary>Z0/Z1（110kV 有效接地系统零序阻抗比）。</summary>
    public double Z0Ratio { get; set; } = 1.2;
}

public class Bus
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>该电压级基准/平均额定电压 kV：110 / 10.5 / 0.4。</summary>
    public double VoltageKv { get; set; } = 10.5;

    /// <summary>图上坐标（前端布局后回填也可，引擎不依赖）。</summary>
    public double X { get; set; }
    public double Y { get; set; }
}

/// <summary>
/// 支路：线路/电缆（Kind=Line|Cable，单位长度阻抗）或变压器（Kind=Transformer）。
/// 拓扑为辐射树：ParentBusId → ChildBusId。
/// </summary>
public class Branch
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>Line | Cable | Transformer</summary>
    public string Kind { get; set; } = "Line";

    public string ParentBusId { get; set; } = "";
    public string ChildBusId { get; set; } = "";

    // ---- 线路 / 电缆参数 ----
    public double LengthKm { get; set; }
    /// <summary>正序电阻 Ω/km</summary>
    public double R1OhmPerKm { get; set; }
    /// <summary>正序电抗 Ω/km</summary>
    public double X1OhmPerKm { get; set; }
    /// <summary>零序电阻 Ω/km</summary>
    public double R0OhmPerKm { get; set; }
    /// <summary>零序电抗 Ω/km</summary>
    public double X0OhmPerKm { get; set; }

    /// <summary>线路/电缆长期允许载流量 A（展示与整定下限参考）。</summary>
    public double RatedCurrentA { get; set; }

    // ---- 变压器参数 ----
    /// <summary>额定容量 MVA</summary>
    public double SnMva { get; set; }
    /// <summary>短路电压百分比 Uk%</summary>
    public double UkPercent { get; set; }
    /// <summary>高压侧额定电压 kV（与 ParentBus.VoltageKv 一致）</summary>
    public double UhKv { get; set; }
    /// <summary>低压侧额定电压 kV（与 ChildBus.VoltageKv 一致）</summary>
    public double UlKv { get; set; }
    /// <summary>接线组别：YNd11 | Dyn11 | YNyn0</summary>
    public string VectorGroup { get; set; } = "YNd11";
    /// <summary>零序阻抗/正序阻抗（变压器零序短路阻抗比，约 0.8~1.0）。</summary>
    public double Z0Ratio { get; set; } = 1.0;

    // ---- 热稳定参数 I²t = const ----
    /// <summary>设备短时耐受电流 kA（如断路器/变压器铭牌）。0 表示改用电缆绝热公式。</summary>
    public double ThermalIka { get; set; }
    /// <summary>短时耐受时间 s。</summary>
    public double ThermalS { get; set; } = 3.0;
    /// <summary>电缆热稳定系数 K（铜芯 XLPE≈143）。</summary>
    public double? ThermalK { get; set; }
    /// <summary>导体截面 mm²。</summary>
    public double? ConductorAreaMm2 { get; set; }
}

/// <summary>负荷（挂在某母线上）。</summary>
public class Load
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string BusId { get; set; } = "";
    /// <summary>有功功率 kW</summary>
    public double Pkw { get; set; }
    /// <summary>功率因数</summary>
    public double Cosphi { get; set; } = 0.85;
    /// <summary>是否含电动机（用于自启动裕度提示）。</summary>
    public bool HasMotor { get; set; }
}

/// <summary>
/// 对地零序通路（挂在母线上）：接地变压器 + 中性点电阻等。
/// 零序网络中中性点电阻按 3Rn 计入。
/// </summary>
public class Shunt
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string BusId { get; set; } = "";

    /// <summary>接地装置本身零序阻抗 Ω（母线电压级）。</summary>
    public double Z0Ohm { get; set; }

    /// <summary>中性点接地电阻 Ω（零序回路按 3 倍计入）。</summary>
    public double NeutralResistorOhm { get; set; }

    /// <summary>类型：GroundingTransformer | SolidGround | ArcSuppression</summary>
    public string Kind { get; set; } = "GroundingTransformer";
}

/// <summary>
/// 一级过流保护（装在某支路首端/末端断路器处）。
/// TmsOverride/IpOverride 为 null 时由引擎自动整定；否则按设计员手定值校核。
/// </summary>
public class Relay
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>被保护支路。</summary>
    public string BranchId { get; set; } = "";

    /// <summary>CT 安装位置母线；为空时按 CtSide 取支路端点。</summary>
    public string? LocationBusId { get; set; }

    /// <summary>CT 在支路的哪一侧：Parent=首端(电源侧)；Child=末端(负荷侧，如变压器低压总开关)。</summary>
    public string CtSide { get; set; } = "Parent";

    /// <summary>CT 一次额定电流 A。</summary>
    public double CtPrimaryA { get; set; } = 600;
    /// <summary>CT 二次额定电流 A（5 或 1）。</summary>
    public double CtSecondaryA { get; set; } = 5;

    /// <summary>反时限曲线：SI=标准反时限 | VI=非常反 | EI=极端反 | LTI=长时反。</summary>
    public string CurveType { get; set; } = "SI";

    /// <summary>手动时间倍数；null=自动配合整定。</summary>
    public double? TmsOverride { get; set; }

    /// <summary>手动动作电流(一次值 A)；null=按负荷自动整定。</summary>
    public double? IpOverrideA { get; set; }

    /// <summary>动作电流下限 A（如变压器额定电流，按 CT 侧）。</summary>
    public double PickupFloorA { get; set; }

    /// <summary>本对对级差覆盖（秒）；null 用全局 Options.CtiS。</summary>
    public double? CtiOverrideS { get; set; }

    public bool Enabled { get; set; } = true;

    /// <summary>级别标签，如 “Ⅰ级·110kV主变10kV侧”。</summary>
    public string LevelTag { get; set; } = "";

    /// <summary>设计员备注（冲突演示等）。</summary>
    public string Note { get; set; } = "";
}
