/* app.js — 页面状态、API 交互、表格/表单/标签页 */
(function () {
  'use strict';
  const $ = s => document.querySelector(s);
  const $$ = s => Array.from(document.querySelectorAll(s));

  const state = {
    network: null,
    result: null,
    selected: null,          // {kind:'relay'|'line'|'transformer'|'node'|'load', id}
    tab: 'faults',
    coordChain: 'ALL',
    chartChain: 'CH-A',
    focusChain: null,
    seq: 0,
    debounce: null
  };

  const CURVE_OPTIONS = [
    ['StandardInverse', '标准反时限 SI (IEC)'],
    ['VeryInverse', '非常反时限 VI (IEC)'],
    ['ExtremelyInverse', '极度反时限 EI (IEC)'],
    ['LongTimeInverse', '长时反时限 LTI (IEC)'],
    ['DefiniteTime', '定时限 DT']
  ];
  const LINE_TYPES = ['电缆', '架空', '架空绝缘', '母线槽'];
  const VECTOR_GROUPS = ['YNd11', 'Dyn11', 'Yyn0', 'YNyn0'];

  // ---------------- API ----------------
  async function fetchSeed() {
    const r = await fetch('/api/seed');
    if (!r.ok) throw new Error('载入示例网络失败');
    return r.json();
  }

  async function runCalc(autoSet) {
    const seq = ++state.seq;
    setStatus('busy', autoSet ? '正在自动整定…' : '正在校核…');
    try {
      const body = { autoSet };
      if (state.network) body.network = state.network;
      const r = await fetch('/api/calculate', {
        method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body)
      });
      if (!r.ok) throw new Error('计算服务返回 ' + r.status);
      const data = await r.json();
      if (seq !== state.seq) return;
      state.result = data;
      state.network = data.network;
      renderAll({ refreshProps: autoSet });
      const errs = data.issues.filter(i => i.severity === 'error').length;
      setStatus(errs ? 'err' : 'ok', errs ? `计算完成：${errs} 项阻断问题` : '计算完成：全部配合校核通过');
    } catch (e) {
      if (seq === state.seq) setStatus('err', '计算失败：' + e.message);
    }
  }

  function scheduleVerify() {
    clearTimeout(state.debounce);
    setStatus('busy', '参数已修改，待校核…');
    state.debounce = setTimeout(() => runCalc(false), 380);
  }

  // ---------------- 状态条 / KPI ----------------
  function setStatus(kind, msg) {
    const el = $('#calcStatus');
    el.className = 'calc-status ' + kind;
    el.innerHTML = `<span class="dot"></span>${msg}`;
  }

  function renderKpi() {
    const n = state.network, res = state.result;
    if (!n || !res) return;
    $('#kpiNodes').textContent = n.nodes.length;
    $('#kpiRelays').textContent = n.relays.length;
    $('#kpiPairs').textContent = res.pairs.length;
    $('#kpiPass').textContent = res.pairs.filter(p => p.pass).length;
    const blockedRelays = new Set(res.issues.filter(i => i.severity === 'error' && i.relayId).map(i => i.relayId));
    $('#kpiBlocked').textContent = blockedRelays.size;
    $('#kpiIssues').textContent = res.issues.length;
  }

  // ---------------- 总渲染 ----------------
  function renderAll(opts) {
    renderKpi();
    Diagram.render(state.network, state.result, {
      selected: state.selected,
      chainId: state.focusChain
    });
    renderIssues();
    renderFaults();
    renderCoord();
    renderCurves();
    if (opts && opts.refreshProps && state.tab === 'props') renderProps();
    syncIntervalInput();
  }

  function syncIntervalInput() {
    if (state.network && document.activeElement !== $('#intervalInput'))
      $('#intervalInput').value = state.network.options.coordinationIntervalS;
  }

  // ---------------- 问题条 ----------------
  function renderIssues() {
    const strip = $('#issueStrip');
    const issues = state.result ? state.result.issues : [];
    const shown = issues.slice(0, 6);
    strip.innerHTML = shown.map(i => `
      <div class="issue-card ${i.severity}">
        <h4><span class="tag">${i.severity === 'error' ? '阻断' : i.severity === 'warning' ? '警告' : '说明'}</span>${escapeHtml(i.title)}</h4>
        <p>${escapeHtml(i.detail || '')}</p>
        ${i.suggestion ? `<p class="sugg">建议：${escapeHtml(i.suggestion)}</p>` : ''}
      </div>`).join('') + (issues.length > 6 ? `<div class="section-note" style="margin:0">其余 ${issues.length - 6} 条见「整定配合」页。</div>` : '');
  }

  // ---------------- 短路电流表 ----------------
  function renderFaults() {
    const panel = $('#panelFaults');
    const res = state.result;
    if (!res) { panel.innerHTML = '<div class="empty-hint">计算中…</div>'; return; }
    const rows = res.faults.map(f => `
      <tr data-node="${f.nodeId}">
        <td>${escapeHtml(f.nodeName)}<div class="cell-sub">${f.nodeId} · ${f.voltageKv} kV</div></td>
        <td class="num">${f.i3phMaxKa.toFixed(2)}</td>
        <td class="num">${f.i3phMinKa.toFixed(2)}</td>
        <td class="num">${f.i2phMinKa.toFixed(2)}</td>
        <td class="num">${f.i1phMaxKa.toFixed(3)}</td>
        <td class="num">${f.i1phMinKa.toFixed(3)}</td>
      </tr>`).join('');
    panel.innerHTML = `
      <div class="section-note">
        <b>方法：</b>对称分量法，S<sub>base</sub>=100 MVA、U<sub>av</sub> 平均额定电压标幺；
        三相 I<sub>3</sub>=E/Z<sub>1</sub>，两相 I<sub>2</sub>=√3/2·I<sub>3min</sub>（最小方式），
        单相接地 I<sub>1</sub>=3E/|Z<sub>1</sub>+Z<sub>2</sub>+Z<sub>0</sub>|。
        最大/最小方式分别取系统短路容量 6000 / 2500 MVA；10 kV 母线经 12 Ω 小电阻接地。单位 kA。
      </div>
      <div class="table-scroll">
      <table class="data">
        <thead><tr>
          <th>故障点（母线）</th><th class="num">I₃ 最大</th><th class="num">I₃ 最小</th>
          <th class="num">I₂ 最小</th><th class="num">I₁ 最大</th><th class="num">I₁ 最小</th>
        </tr></thead>
        <tbody>${rows}</tbody>
      </table></div>
      <p class="cell-sub" style="margin-top:8px">注：10 kV 馈线单相接地电流受接地电阻主导（约 0.42–0.46 kA）；
      0.4 kV 侧经 Dyn11 配变形成本地零序通路，单相接地电流为数十 kA。</p>`;
    panel.querySelectorAll('tr[data-node]').forEach(tr =>
      tr.addEventListener('click', () => selectObject('node', tr.dataset.node, true)));
  }

  // ---------------- 整定配合页 ----------------
  function pairBadge(p) {
    if (p.blocked) return '<span class="badge bad">约束冲突</span>';
    if (!p.pass) return '<span class="badge bad">级差不足</span>';
    return '<span class="badge ok">配合合格</span>';
  }

  function renderCoord() {
    const panel = $('#panelCoord');
    const n = state.network, res = state.result;
    if (!n || !res) { panel.innerHTML = '<div class="empty-hint">计算中…</div>'; return; }
    const chips = [`<button class="chip ${state.coordChain === 'ALL' ? 'active' : ''}" data-chain="ALL">全部链路</button>`]
      .concat(n.chains.map(c => `<button class="chip ${state.coordChain === c.id ? 'active' : ''}" data-chain="${c.id}">${escapeHtml(c.name)}</button>`)).join('');

    const chains = state.coordChain === 'ALL' ? n.chains : n.chains.filter(c => c.id === state.coordChain);
    const blocks = chains.map(c => {
      const ps = res.pairs.filter(p => p.chainId === c.id);
      const body = ps.map(p => `
        <div class="pair-row-block ${p.blocked || !p.pass ? 'blocked' : ''}" data-pair="${p.id}">
          <button class="pair-head" type="button" data-pairhead="${p.id}">
            <span class="pair-title">${escapeHtml(p.upstreamName)}</span>
            <span class="pair-arrow">→</span>
            <span class="pair-title">${escapeHtml(p.downstreamName)}</span>
            ${pairBadge(p)}
            <button class="mini-btn" type="button" data-chart="${c.id}" data-pair="${p.id}">查看曲线</button>
          </button>
          <div class="pair-grid">
            <div class="pg-item"><span>配合点</span><b>${escapeHtml(p.pointName)}</b></div>
            <div class="pg-item"><span>配合电流(上级侧)</span><b>${p.iCoopUpA.toFixed(0)} A</b></div>
            <div class="pg-item"><span>下级动作 t<sub>下</sub></span><b>${fmtT(p.tDownS)} s</b></div>
            <div class="pg-item"><span>上级动作 t<sub>上</sub></span><b>${fmtT(p.tUpS)} s</b></div>
            <div class="pg-item"><span>时间裕度 Δt′</span><b style="color:${p.marginS >= p.requiredIntervalS ? 'var(--ok)' : 'var(--bad)'}">${p.marginS >= 0 ? '+' : ''}${p.marginS.toFixed(2)} s</b></div>
            <div class="pg-item"><span>要求级差</span><b>${p.requiredIntervalS.toFixed(2)} s</b></div>
          </div>
          ${(!p.pass && p.reasons.length) ? `<div class="pair-reasons"><ul>${p.reasons.map(r => `<li>${escapeHtml(r)}</li>`).join('')}</ul></div>` : ''}
          ${p.blocked ? `<div class="pair-reasons">约束冲突：${p.blockReasons.map(escapeHtml).join('；')}</div>` : ''}
        </div>`).join('');
      return `<div class="chain-block"><h3 style="font-size:13.5px;margin:14px 0 8px;color:var(--brand)">${escapeHtml(c.name)}</h3>${body}</div>`;
    }).join('');

    panel.innerHTML = `
      <div class="chain-chips">${chips}</div>
      <div class="section-note">配合判据：配合点取<b>下级保护安装处出口</b>最大三相短路电流；
      要求 t<sub>上</sub>(I) ≥ t<sub>下</sub>(I) + Δt（Δt=${n.options.coordinationIntervalS.toFixed(2)} s），
      且 t<sub>上</sub>+断路器分闸时间 ≤ 被保护设备热稳定允许时间 I²t/I²。</div>
      ${blocks}`;

    panel.querySelectorAll('.chip').forEach(ch => ch.addEventListener('click', () => {
      state.coordChain = ch.dataset.chain;
      state.focusChain = ch.dataset.chain === 'ALL' ? null : ch.dataset.chain;
      renderCoord(); Diagram.render(state.network, state.result, { selected: state.selected, chainId: state.focusChain });
    }));
    panel.querySelectorAll('[data-pairhead]').forEach(h => h.addEventListener('click', e => {
      if (e.target.closest('[data-chart]')) return;
      const block = h.closest('.pair-row-block');
      const p = state.result.pairs.find(x => x.id === block.dataset.pair);
      if (p) {
        state.focusChain = p.chainId; state.coordChain = p.chainId;
        selectObject('relay', p.upstreamId, false);
        renderCoord();
      }
    }));
    panel.querySelectorAll('[data-chart]').forEach(btn => btn.addEventListener('click', e => {
      e.stopPropagation();
      state.chartChain = btn.dataset.chart; state.focusChain = btn.dataset.chart;
      switchTab('curves');
      renderCurves();
      Diagram.render(state.network, state.result, { selected: state.selected, chainId: state.focusChain });
    }));
  }

  function fmtT(v) { return isFinite(v) ? v.toFixed(2) : '未启动'; }

  // ---------------- 曲线页 ----------------
  function renderCurves() {
    const panel = $('#panelCurves');
    if (!state.result || !state.network) { panel.innerHTML = '<div class="empty-hint">计算中…</div>'; return; }
    const chips = state.network.chains.map(c =>
      `<button class="chip ${state.chartChain === c.id ? 'active' : ''}" data-cchart="${c.id}">${escapeHtml(c.name.replace(/（.*?）/g, ''))}</button>`).join('');
    panel.innerHTML = `
      <div class="chain-chips">${chips}</div>
      <div class="chart-wrap"><svg id="curveChart" viewBox="0 0 940 560" role="img"></svg></div>
      <div class="chart-legend" id="chartLegend"></div>
      <div class="section-note" style="margin-top:10px">实线为各级反时限曲线（颜色与图例对应），
      空心圆点为配合点上下两级动作时间；橙色虚线为上级被保护设备的热稳定允许时间。
      曲线与热稳线相交或配合点间距不足即表示该级配合/热稳冲突。</div>`;
    panel.querySelectorAll('[data-cchart]').forEach(ch => ch.addEventListener('click', () => {
      state.chartChain = ch.dataset.cchart; state.focusChain = ch.dataset.cchart;
      renderCurves();
      Diagram.render(state.network, state.result, { selected: state.selected, chainId: state.focusChain });
    }));
    CurveLib.renderChart($('#curveChart'), $('#chartLegend'), state.network, state.result, state.chartChain);
  }

  // ---------------- 参数录入页 ----------------
  function selectObject(kind, id, openProps) {
    state.selected = { kind, id };
    Diagram.render(state.network, state.result, { selected: state.selected, chainId: state.focusChain });
    if (openProps) { switchTab('props'); renderProps(); }
    else if (state.tab === 'props') renderProps();
  }

  function field(label, bind, value, type = 'number', step, full) {
    const stepAttr = step !== undefined ? `step="${step}"` : '';
    return `<div class="form-field ${full ? 'full' : ''}">
      <label>${label}</label>
      <input data-bind="${bind}" type="${type}" ${stepAttr} value="${value ?? ''}">
    </div>`;
  }
  function selectField(label, bind, value, options) {
    return `<div class="form-field"><label>${label}</label>
      <select data-bind="${bind}">${options.map(o => {
        const v = Array.isArray(o) ? o[0] : o, t = Array.isArray(o) ? o[1] : o;
        return `<option value="${v}" ${String(v) === String(value) ? 'selected' : ''}>${escapeHtml(t)}</option>`;
      }).join('')}</select></div>`;
  }
  function checkField(label, bind, value) {
    return `<div class="form-field"><label>${label}</label>
      <label style="flex-direction:row;align-items:center;gap:8px;font-weight:600">
        <input type="checkbox" data-bind="${bind}" ${value ? 'checked' : ''} style="width:16px;height:16px"> 启用</label></div>`;
  }

  function renderProps() {
    const panel = $('#panelProps');
    const n = state.network;
    if (!n) return;
    const sel = state.selected;
    let html = '';

    if (!sel) {
      const o = n.options, s = n.source, nd = n.neutralDevices[0];
      html = `<h3 class="props-title">全局计算参数</h3>
        <p class="props-sub">未选中图中元件；以下参数与网络数据源对应，修改后自动校核。点击单线图中的元件可录入其专有参数。</p>
        <div class="form-section">网络</div>
        <div class="form-grid">
          ${field('网络名称', 'net:name', n.name, 'text', null, true)}
        </div>
        <div class="form-section">配合与整定准则</div>
        <div class="form-grid">
          ${field('配合级差 Δt (s)', 'opt:coordinationIntervalS', o.coordinationIntervalS, 'number', 0.05)}
          ${field('负荷可靠系数 K', 'opt:loadFactor', o.loadFactor, 'number', 0.05)}
          ${field('灵敏系数要求 Ksen', 'opt:sensitivityFactor', o.sensitivityFactor, 'number', 0.1)}
          ${field('断路器分闸时间 (s)', 'opt:breakerTimeS', o.breakerTimeS, 'number', 0.01)}
          ${field('热稳定裕度系数', 'opt:thermalMargin', o.thermalMargin, 'number', 0.05)}
          ${checkField('允许自动切换曲线族', 'opt:allowCurveSwitch', o.allowCurveSwitch)}
        </div>
        <div class="form-section">系统等值电源（最大/最小运行方式）</div>
        <div class="form-grid">
          ${field('最大方式短路容量 (MVA)', 'src:sscMaxMva', s.sscMaxMva, 'number', 100)}
          ${field('最小方式短路容量 (MVA)', 'src:sscMinMva', s.sscMinMva, 'number', 100)}
          ${field('Z0/Z1 系统', 'src:z0OverZ1', s.z0OverZ1, 'number', 0.1)}
          ${field('Z2/Z1 系统', 'src:z2OverZ1', s.z2OverZ1, 'number', 0.1)}
        </div>
        <div class="form-section">10 kV 中性点接地装置</div>
        <div class="form-grid">
          ${field('接地电阻 Rn (Ω)', 'nd:resistanceOhm', nd ? nd.resistanceOhm : 12, 'number', 0.5)}
          ${field('接地变零序等值 (Ω)', 'nd:groundingTransformerZ0Ohm', nd ? nd.groundingTransformerZ0Ohm : 3, 'number', 0.1)}
        </div>
        <div class="props-actions">
          <button class="btn btn-primary" type="button" data-prop-action="auto">重新自动整定</button>
          <button class="btn btn-secondary" type="button" data-prop-action="check">校核当前定值</button>
        </div>`;
    } else if (sel.kind === 'relay') {
      const r = n.relays.find(x => x.id === sel.id);
      const rr = state.result.relayResults.find(x => x.relayId === r.id);
      if (!r) { state.selected = null; return renderProps(); }
      html = `<h3 class="props-title">保护装置：${escapeHtml(r.name)}</h3>
        <p class="props-sub">${r.id} · ${r.level} · 安装节点 ${r.nodeId} · CT ${r.ctPrimaryA}/${r.ctSecondaryA} A</p>
        <div class="props-readonly">
          <div class="pr-row"><span>计算负荷电流 / 最小动作电流</span><b>${rr ? rr.loadCurrentA.toFixed(0) + ' A / ' + rr.pickupMinA.toFixed(0) + ' A' : '–'}</b></div>
          <div class="pr-row"><span>末端最小两相电流 / 灵敏系数</span><b>${rr ? rr.sensitivity.toFixed(2) + (rr.sensitivityOk ? ' ✓' : ' ✗') : '–'}</b></div>
          <div class="pr-row"><span>本处最大短路 / 热稳允许时间</span><b>${rr ? (state.result.faults.find(f => f.nodeId === r.nodeId)?.i3phMaxKa.toFixed(2) || '–') + ' kA / ' + (isFinite(rr.thermalAllowS) ? rr.thermalAllowS.toFixed(2) + ' s' : '∞') : '–'}</b></div>
        </div>
        <div class="form-grid">
          ${field('装置名称', 'relay:' + r.id + ':name', r.name, 'text', null, true)}
          ${field('动作电流 Ip (A，一次值)', 'relay:' + r.id + ':pickupA', r.pickupA, 'number', 1)}
          ${selectField('反时限曲线', 'relay:' + r.id + ':curve', r.curve, CURVE_OPTIONS)}
          ${field('时间倍数 TMS', 'relay:' + r.id + ':tms', r.tms, 'number', 0.01)}
          ${field('TMS 上限（装置量程）', 'relay:' + r.id + ':tmsMax', r.tmsMax, 'number', 0.05)}
          ${field('TMS 步长', 'relay:' + r.id + ':tmsStep', r.tmsStep, 'number', 0.01)}
          ${field('CT 一次额定 (A)', 'relay:' + r.id + ':ctPrimaryA', r.ctPrimaryA, 'number', 50)}
        </div>
        <div class="props-actions">
          <button class="btn btn-primary" type="button" data-prop-action="auto">全部重新自动整定</button>
          <button class="btn btn-secondary" type="button" data-prop-action="check">校核此定值</button>
        </div>`;
    } else if (sel.kind === 'line') {
      const l = n.lines.find(x => x.id === sel.id);
      html = `<h3 class="props-title">线路：${escapeHtml(l.name)}</h3>
        <p class="props-sub">${l.id} · ${l.fromNodeId} → ${l.toNodeId}</p>
        <div class="form-grid">
          ${field('名称', 'line:' + l.id + ':name', l.name, 'text', null, true)}
          ${selectField('线路型式', 'line:' + l.id + ':lineType', l.lineType, LINE_TYPES)}
          ${field('长度 (km)', 'line:' + l.id + ':lengthKm', l.lengthKm, 'number', 0.1)}
          ${field('正序电阻 R1 (Ω/km)', 'line:' + l.id + ':r1PerKm', l.r1PerKm, 'number', 0.01)}
          ${field('正序电抗 X1 (Ω/km)', 'line:' + l.id + ':x1PerKm', l.x1PerKm, 'number', 0.01)}
          ${field('零序电阻 R0 (Ω/km)', 'line:' + l.id + ':r0PerKm', l.r0PerKm, 'number', 0.01)}
          ${field('零序电抗 X0 (Ω/km)', 'line:' + l.id + ':x0PerKm', l.x0PerKm, 'number', 0.01)}
          ${field('热稳定电流 Ith (kA)', 'line:' + l.id + ':thermalIka', l.thermalIka, 'number', 0.5)}
          ${field('热稳定时间 tth (s)', 'line:' + l.id + ':thermalTimeS', l.thermalTimeS, 'number', 0.1)}
        </div>`;
    } else if (sel.kind === 'transformer') {
      const t = n.transformers.find(x => x.id === sel.id);
      html = `<h3 class="props-title">变压器：${escapeHtml(t.name)}</h3>
        <p class="props-sub">${t.id} · ${t.fromNodeId} → ${t.toNodeId}</p>
        <div class="form-grid">
          ${field('名称', 'tr:' + t.id + ':name', t.name, 'text', null, true)}
          ${field('额定容量 Sn (MVA)', 'tr:' + t.id + ':snMva', t.snMva, 'number', 0.1)}
          ${field('短路电压 Uk (%)', 'tr:' + t.id + ':ukPercent', t.ukPercent, 'number', 0.1)}
          ${selectField('接线组别', 'tr:' + t.id + ':vectorGroup', t.vectorGroup, VECTOR_GROUPS)}
          ${field('Z0/Z1 比值', 'tr:' + t.id + ':z0OverZ1', t.z0OverZ1, 'number', 0.1)}
          ${field('热稳定电流 (kA)', 'tr:' + t.id + ':thermalIka', t.thermalIka, 'number', 0.5)}
          ${field('热稳定时间 (s)', 'tr:' + t.id + ':thermalTimeS', t.thermalTimeS, 'number', 0.1)}
          ${field('负载损耗 (kW)', 'tr:' + t.id + ':lossKw', t.lossKw, 'number', 0.1)}
        </div>`;
    } else if (sel.kind === 'node') {
      const nd = n.nodes.find(x => x.id === sel.id);
      html = `<h3 class="props-title">母线/节点：${escapeHtml(nd.name)}</h3>
        <p class="props-sub">${nd.id}${nd.isSource ? ' · 系统电源节点' : ''}</p>
        <div class="form-grid">
          ${field('名称', 'node:' + nd.id + ':name', nd.name, 'text', null, true)}
          ${field('标称电压 (kV)', 'node:' + nd.id + ':voltageKv', nd.voltageKv, 'number', 0.1)}
          ${selectField('母排方向', 'node:' + nd.id + ':busDir', nd.busDir, [['h', '水平'], ['v', '垂直']])}
          ${field('图上 X 坐标', 'node:' + nd.id + ':x', nd.x, 'number', 10)}
          ${field('图上 Y 坐标', 'node:' + nd.id + ':y', nd.y, 'number', 10)}
        </div>`;
    } else if (sel.kind === 'load') {
      const ld = n.loads.find(x => x.id === sel.id);
      html = `<h3 class="props-title">负荷：${escapeHtml(ld.name)}</h3>
        <p class="props-sub">${ld.id} · 挂接节点 ${ld.nodeId}</p>
        <div class="form-grid">
          ${field('名称', 'load:' + ld.id + ':name', ld.name, 'text', null, true)}
          ${field('视在功率 (kVA)', 'load:' + ld.id + ':powerKva', ld.powerKva, 'number', 10)}
          ${field('需要系数', 'load:' + ld.id + ':demandFactor', ld.demandFactor, 'number', 0.05)}
          ${checkField('含电机群（自启动）', 'load:' + ld.id + ':motorGroup', ld.motorGroup)}
        </div>`;
    }
    panel.innerHTML = html;
    panel.querySelectorAll('[data-prop-action]').forEach(b => b.addEventListener('click', () => {
      if (b.dataset.propAction === 'auto') runCalc(true); else runCalc(false);
    }));
  }

  // 参数表单绑定（事件委托）
  function bindPath(bind) {
    const el = $('#panelProps').querySelector(`[data-bind="${bind.replace(/"/g, '\\"')}"]`);
    const raw = el ? (el.type === 'checkbox' ? el.checked : el.value) : '';
    const [scope, id, key] = parseBind(bind);
    if (scope === 'net') state.network[key] = String(raw);
    else if (scope === 'opt') state.network.options[key] = el && el.type === 'checkbox' ? raw : Number(raw);
    else if (scope === 'src') state.network.source[key] = Number(raw);
    else if (scope === 'nd') { if (state.network.neutralDevices[0]) state.network.neutralDevices[0][key] = Number(raw); }
    else {
      const coll = { relay: state.network.relays, line: state.network.lines, tr: state.network.transformers, node: state.network.nodes, load: state.network.loads }[scope];
      const obj = coll.find(x => x.id === id);
      if (!obj) return;
      if (el && el.type === 'checkbox') obj[key] = !!raw;
      else if (key === 'name' || key === 'curve' || key === 'lineType' || key === 'vectorGroup' || key === 'busDir') obj[key] = String(raw);
      else obj[key] = Number(raw);
    }
    scheduleVerify();
  }
  function parseBind(bind) {
    const parts = bind.split(':');
    if (parts.length === 2) return [parts[0], null, parts[1]];
    return parts;
  }

  // ---------------- 标签页 ----------------
  function switchTab(tab) {
    state.tab = tab;
    $$('.tab').forEach(t => t.classList.toggle('active', t.dataset.tab === tab));
    $$('.tab-panel').forEach(p => { p.hidden = p.dataset.panel !== tab; });
    if (tab === 'props') renderProps();
    if (tab === 'curves') renderCurves();
  }

  // ---------------- 导出 ----------------
  function exportReport() {
    if (!state.result) return;
    const payload = {
      title: state.network.name,
      exportedAt: new Date().toISOString(),
      network: state.network,
      calculation: {
        faults: state.result.faults,
        relayResults: state.result.relayResults,
        pairs: state.result.pairs,
        issues: state.result.issues
      }
    };
    const blob = new Blob([JSON.stringify(payload, null, 2)], { type: 'application/json' });
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob);
    a.download = '继电保护整定计算书.json';
    document.body.appendChild(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(a.href), 4000);
  }

  function escapeHtml(s) {
    return String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  }

  function renderDiagramLegend() {
    $('#diagramLegend').innerHTML = `
      <span class="legend-item"><span class="legend-swatch" style="background:#2f4256;height:4px"></span>电缆/母线槽</span>
      <span class="legend-item"><span class="legend-swatch" style="background:repeating-linear-gradient(90deg,#6b7a8a 0 6px,transparent 6px 10px);height:3px"></span>架空线路</span>
      <span class="legend-item"><span class="legend-box" style="border-radius:50%"></span>变压器</span>
      <span class="legend-item"><span class="legend-box"></span>断路器</span>
      <span class="legend-item"><span class="legend-swatch" style="background:#1a7f4b;height:15px;width:34px;border-radius:9px"></span>继电器编号
        <span style="color:var(--bad);font-weight:700">红=阻断</span></span>
      <span class="legend-item"><span class="legend-box" style="border-radius:50%;border-color:#8a5a00"></span>负荷</span>`;
  }

  // ---------------- 初始化 ----------------
  function init() {
    renderDiagramLegend();
    $$('.tab').forEach(t => t.addEventListener('click', () => switchTab(t.dataset.tab)));
    $('#btnAuto').addEventListener('click', () => runCalc(true));
    $('#btnCheck').addEventListener('click', () => runCalc(false));
    $('#btnExport').addEventListener('click', exportReport);
    $('#btnReload').addEventListener('click', async () => {
      try { state.network = await fetchSeed(); state.selected = null; state.focusChain = null; runCalc(true); }
      catch (e) { setStatus('err', e.message); }
    });
    $('#intervalInput').addEventListener('change', e => {
      const v = parseFloat(e.target.value);
      if (isFinite(v) && state.network) { state.network.options.coordinationIntervalS = v; scheduleVerify(); }
    });
    $('#zoomIn').addEventListener('click', () => Diagram.zoomIn());
    $('#zoomOut').addEventListener('click', () => Diagram.zoomOut());
    $('#zoomFit').addEventListener('click', () => Diagram.fit());

    $('#panelProps').addEventListener('input', e => {
      const b = e.target.closest('[data-bind]');
      if (b) bindPath(b.dataset.bind);
    });
    $('#panelProps').addEventListener('change', e => {
      const b = e.target.closest('[data-bind]');
      if (b && (b.tagName === 'SELECT' || b.type === 'checkbox')) bindPath(b.dataset.bind);
    });

    Diagram.init($('#diagramSvg'), sel => selectObject(sel.kind, sel.id, true));
    runCalc(true);
  }

  document.addEventListener('DOMContentLoaded', init);
})();
