namespace RelaySetting.Engine;

public class CalcReport
{
    public string NetworkName { get; set; } = "";
    public string Scenario { get; set; } = "normal";
    public double BaseMva { get; set; } = 100;
    public List<BusScDto> Buses { get; set; } = new();
    public List<RelayResultDto> Relays { get; set; } = new();
    public List<CoordCheckDto> Checks { get; set; } = new();
    public List<IssueDto> Issues { get; set; } = new();
    public List<CurveDto> Curves { get; set; } = new();
    public SummaryDto Summary { get; set; } = new();
    public List<string> FormulaNotes { get; set; } = new();
}

public class BusScDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public double VoltageKv { get; set; }
    /// <summary>三相短路最大电流 kA（最大运行方式）。</summary>
    public double I3MaxKa { get; set; }
    /// <summary>三相短路最小电流 kA（最小运行方式）。</summary>
    public double I3MinKa { get; set; }
    /// <summary>单相接地短路最大电流 kA。</summary>
    public double I1MaxKa { get; set; }
    /// <summary>单相接地短路最小电流 kA。</summary>
    public double I1MinKa { get; set; }
    public double Z1Pu { get; set; }
    public double Z0PuMax { get; set; }
    public double Z1OhmMax { get; set; }
    public double Z0OhmMax { get; set; }
}

public class RelayResultDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string LevelTag { get; set; } = "";
    public string BranchId { get; set; } = "";
    public string BranchName { get; set; } = "";
    public string LocationBusId { get; set; } = "";
    public string LocationBusName { get; set; } = "";
    public double VoltageKv { get; set; }

    public double CtPrimaryA { get; set; }
    public double CtSecondaryA { get; set; }
    public double CtRatio { get; set; }

    public string CurveType { get; set; } = "SI";
    public string CurveName { get; set; } = "";
    public double Tms { get; set; }
    public bool TmsAuto { get; set; }
    public double IpA { get; set; }
    public bool IpAuto { get; set; }

    /// <summary>计算所得最大负荷电流（CT 一次侧）A。</summary>
    public double LoadRunA { get; set; }
    public double PickupFloorA { get; set; }

    /// <summary>灵敏系数（支路末端最小三相短路电流 / 动作电流）。</summary>
    public double SensitivityKsen { get; set; }
    public bool SensitivityOk { get; set; }
    /// <summary>支路末端最小短路电流（折算到本 CT 侧）kA。</summary>
    public double SensitivityCurrentKa { get; set; }

    /// <summary>电流速断建议动作电流 A（按末端最大三相短路×可靠系数）。</summary>
    public double InstantA { get; set; }
    public double InstantDelayS { get; set; }

    /// <summary>状态：ok | warn | fail。</summary>
    public string Status { get; set; } = "ok";
    public string Note { get; set; } = "";
}

public class CoordPointDto
{
    /// <summary>该继电器 CT 一次侧故障电流 kA。</summary>
    public double CurrentKa { get; set; }
    /// <summary>该继电器在此电流下的动作时间 s。</summary>
    public double TimeS { get; set; }
    /// <summary>电流/动作电流倍数。</summary>
    public double Ratio { get; set; }
}

public class CoordCheckDto
{
    public string Id { get; set; } = "";
    public string UpstreamId { get; set; } = "";
    public string UpstreamName { get; set; } = "";
    public string UpstreamLevelTag { get; set; } = "";
    public string DownstreamId { get; set; } = "";
    public string DownstreamName { get; set; } = "";
    public string DownstreamLevelTag { get; set; } = "";

    public string CoordBusId { get; set; } = "";
    public string CoordBusName { get; set; } = "";
    public double CtiS { get; set; }

    /// <summary>OK | FAIL</summary>
    public string Verdict { get; set; } = "OK";
    public List<string> Reasons { get; set; } = new();
    public List<string> Warnings { get; set; } = new();

    /// <summary>本配合对要求上级的 TMS（扫描最大值，未钳位）。</summary>
    public double TmsRequired { get; set; }
    /// <summary>上级实际采用 TMS。</summary>
    public double TmsUsed { get; set; }
    public bool TmsClamped { get; set; }

    /// <summary>配合点（下级出口最大三相短路）处：上级/下级电流与动作时间。</summary>
    public CoordPointDto CoordUp { get; set; } = new();
    public CoordPointDto CoordDown { get; set; } = new();
    /// <summary>配合点实际时间裕度 t上-t下 s。</summary>
    public double MarginAtCoordS { get; set; }

    /// <summary>全电流扫描中的最小时间裕度 s 及其工况。</summary>
    public double MinMarginS { get; set; }
    public double WorstCurrentKaUp { get; set; }
    public double WorstCurrentKaDown { get; set; }
    public double WorstTUpS { get; set; }
    public double WorstTDownS { get; set; }

    /// <summary>上级设备热稳定：配合电流下允许时间 s / 扫描内最大 I²t 利用率。</summary>
    public double ThermalUpAllowS { get; set; }
    public double ThermalUpUtilMax { get; set; }
    public double ThermalDownAllowS { get; set; }
    public double ThermalDownUtilMax { get; set; }

    /// <summary>失败时应调整的关键级别（上级继电器名）。</summary>
    public string? ResponsibleLevel { get; set; }
}

public class IssueDto
{
    /// <summary>error | warning | info</summary>
    public string Severity { get; set; } = "info";
    public string Code { get; set; } = "";
    public string Message { get; set; } = "";
    public string? RelayId { get; set; }
    public string? PairId { get; set; }
}

public class CurvePointDto
{
    public double IKa { get; set; }
    public double TS { get; set; }
}

public class CurveDto
{
    public string RelayId { get; set; } = "";
    public string Name { get; set; } = "";
    public string LevelTag { get; set; } = "";
    public string CurveType { get; set; } = "SI";
    public string CurveName { get; set; } = "";
    public double Tms { get; set; }
    public bool TmsAuto { get; set; } = true;
    public double IpA { get; set; }
    public double CtPrimaryA { get; set; }
    public List<CurvePointDto> Points { get; set; } = new();
}

public class SummaryDto
{
    public int BusCount { get; set; }
    public int BranchCount { get; set; }
    public int RelayCount { get; set; }
    public int PairCount { get; set; }
    public int PassCount { get; set; }
    public int FailCount { get; set; }
    public int SensitivityFailCount { get; set; }
    public bool OverallOk { get; set; }
    public string Headline { get; set; } = "";
}
