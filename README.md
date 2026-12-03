# 继电保护整定计算平台（辐射状配电网）

供电设计院继电保护整定计算演示系统：**C# / ASP.NET Core 后端 + 原生 JavaScript/SVG 前端单线图**，
无任何前端框架与第三方运行时依赖。网络数据为虚构示例，可在页面上直接录入/修改变压器、线路电缆、
负荷、接地装置与各级过流保护参数并重新计算。

## 快速启动

要求：.NET SDK（开发机已验证 .NET 11 SDK；net11.0 目标框架）。

```bash
cd RelaySetting.Web
./run.sh            # 等价于 dotnet run
# 或：dotnet run --project RelaySetting.Web.csproj
```

启动后浏览器打开：**http://127.0.0.1:5180**

- 首次打开自动载入「正常示例」并完成一次整定计算；
- 右上角「载入冲突示例」（或访问 `http://127.0.0.1:5180/#conflict`）可查看配合失败的识别效果；
- 标签页深链：`#sc` 短路电流、`#relay` 保护整定、`#coord` 配合校验、`#tcc` 时间-电流曲线、`#formula` 公式。

仅构建：`dotnet build RelaySetting.Web/RelaySetting.Web.csproj`（当前 0 警告 0 错误）。

## 需求覆盖

| 需求 | 实现 |
|---|---|
| 对称分量法算各点三相 / 单相接地 max、min 短路电流 | `Engine/ShortCircuitEngine.cs`：S_B=100MVA 标幺；正/负序沿辐射树串联；零序按接线组别建模（YNd 接地 Y 侧经零序漏抗接零参考、Δ 侧外部零序开路；Dyn 同理；接地变 + 3Rₙ 对地通路），节点导纳矩阵复高斯消元求各点 Z0Σ；max/min 由系统短路容量 2500/800 MVA 与电压系数 1.05/0.95 组合 |
| 为每级过流保护选定动作电流 | `CalculationService`：Ip = K_rel·I_L,max（K=1.25，负荷功率按 CT 侧电压折算），并取变压器额定电流下限；同时给出电流速断建议值与灵敏系数 K_sen=I_k,min(支路末端)/Ip（要求 ≥1.3） |
| 选定反时限曲线时间倍数 TMS | 内置 IEC 四种曲线 SI/VI/EI/LTI（`CurveMath.cs`）；自最末端向电源逐对求解 TMS，在「下级出口最大短路电流 ~ 保护范围内最小短路电流」的对数扫描上取满足 `t上 ≥ t下 + CTI + 设计裕度` 的最大值 |
| 级差配合（下级出口短路，上级慢一个级差） | 自动派生 8 个配合对（按支路拓扑父子关系），CTI 默认 0.30s；逐对输出配合点两侧电流/时间、最劣扫描裕度、所需/实际 TMS |
| 不得超过设备热稳定允许时间 | 每支路热稳定常数 I_th²·t_th（断路器/变压器铭牌）或电缆绝热公式 (K·A)²（铜 XLPE K=143）；逐扫描点计算 I²t 利用率，>100% 判失败并给出允许时间 vs 动作时间 |
| 配合不上指出是哪一级 | 配合卡片红色原因 + 顶部问题清单 + 单线图继电器/断路器红色标记；每条 Issue 带 `relayId/pairId`，点击可直达该保护参数面板；失败卡片给出责任级别与处置建议 |
| 设计员录入参数、原生 JS 画单线图 | `wwwroot/js/diagram.js` 自动辐射树布局 + SVG 符号（电源/母排/双圆变压器/线路/断路器 R 编号/接地/负荷）；点击任意元件在右侧面板编辑；表格行也可定位元件 |
| 网络数据虚构 | `Engine/SampleNetwork.cs`：110kV 系统→31.5MVA YNd 主变→10.5kV 单母（接地变+10Ω 小电阻）→化工线（五级链 R0→R1→R2→R3→R4）、办公线、仓储线共 9 台保护、10 母线、9 支路、4 负荷 |

## 两个内置场景

- **normal（正常示例）**：8 个配合对全部通过，自动 TMS 0.10~0.49，配合裕度 0.35s（CTI 0.30 + 0.05 设计裕度），
  热稳定利用率最高约 66%；典型短路电流：10kV 母线 I₃max≈15.47kA、单相接地≈0.58kA（小电阻接地限流），
  0.4kV 母线 I₃max≈34.6kA。
- **conflict（冲突演示）**：把风机回路 R4 误设为标准反时限 SI / TMS=0.90（原应为 VI 快速曲线、TMS=0.10 自动），
  导致上级 R3（0.4kV 主进）被迫放慢到 1.74s，超过 1600kVA 配变热稳定允许 1.50s（利用率 116%），
  R4 自身 95mm² 电缆 I²t 利用率 902%；**P03（R2↔R3）与 P04（R3↔R4）判失败，责任级别 R3/R4**，
  页面红色横幅与配合卡完整列出原因。在右侧面板把 R4 改回 VI 并清空手填 TMS 后重新计算即可恢复全通过。

## HTTP API

- `GET /api/health` → `{ ok, service, time }`
- `GET /api/sample?scenario=normal|conflict` → 完整 `Network` 模型（camelCase JSON）
- `POST /api/calculate`，请求体为 `Network`（页面编辑器提交的就是同一模型）→ `CalcReport`：
  `buses[]`（四种短路电流 + Z1/Z0 标幺与欧姆值）、`relays[]`（Ip/TMS/灵敏系数/速断/状态）、
  `checks[]`（配合对全过程量与判定原因）、`issues[]`、`curves[]`（TCC 采样点）、`summary`、`formulaNotes`。
- 静态站点由 `wwwroot/` 提供，非 API 路径回退 `index.html`。

## 目录结构

```
RelaySetting.Web/
├─ Program.cs                # ASP.NET Core 最小 API、静态文件、:5180
├─ RelaySetting.Web.csproj    # net11.0，无外部 NuGet 包
├─ run.sh
├─ Engine/
│  ├─ NetworkModel.cs        # Network/Bus/Branch/Load/Shunt/Relay/CalcOptions
│  ├─ ReportModels.cs        # CalcReport 等 DTO
│  ├─ ShortCircuitEngine.cs  # 对称分量 + 零序导纳矩阵
│  ├─ CurveMath.cs          # IEC IDMT 四种曲线
│  ├─ CalculationService.cs  # 整定、TMS 配合求解、热稳校核、报告组装
│  └─ SampleNetwork.cs       # 虚构示例（normal / conflict）
└─ wwwroot/
   ├─ index.html  css/app.css
   └─ js/api.js  diagram.js  tcc.js  app.js   # 原生 JS，无构建步骤
```

## 计算约定与简化说明

- 电压基准取平均额定电压 110 / 10.5 / 0.4 kV，基准容量 100 MVA；变压器阻抗按铭牌 Uk% 折算，
  线路阻抗按 Ω/km×长度折算；忽略变压器分接头与线路电阻对负序的差异（Z2≈Z1）。
- 单相接地按金属性故障、零序网络按上述接线组别与接地通路化简；未计及线路对地电容与消弧线圈并联补偿
  （示例采用小电阻接地方式）。
- 配合扫描为电流包络扫查（对数均匀 40 点，下限取保护范围内最小运行方式最小短路电流），
  适用于辐射状网络的逐级整定；未实现断路器瞬时/电流速断与反时限的时限级联之外的保护（如差动、零序保护定值）。
- 本系统为设计演示与整定校核工具，工程正式整定应结合实际设备保护装置手册、CT 饱和、
  电动机反馈与现场运行方式复核。

## 已执行的验证

- `dotnet build`：0 警告 0 错误；
- 两个场景经 API 计算并核对数值（normal 8/8 通过；conflict 准确报出 P03/P04 与 R3/R4 热稳越限）；
- Headless Chrome 加载页面：无未捕获异常、无 console error；DOM 校验 10 行短路电流、9 行整定、
  8 张配合卡、9 条 TCC 曲线；
- CDP 端到端：在单线图点选 R4 → 面板改曲线/TMS → 页内重新计算 → 正确出现 3 张失败卡 →
  重新载入正常示例恢复 8 张通过卡。
