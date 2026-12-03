/* 应用主控：状态、表格、参数录入面板、标签页、缩放与事件接线 */
(() => {
  const $ = (sel) => document.querySelector(sel);
  const $$ = (sel) => Array.from(document.querySelectorAll(sel));

  const state = {
    network: null,
    report: null,
    selection: null,
    showSc: true,
    zoom: 1,
    tccHidden: new Set(),
    dirty: false,
  };

  const ROMAN_RANK = { 'Ⅰ': 1, 'Ⅱ': 2, 'Ⅲ': 3, 'Ⅳ': 4, 'Ⅴ': 5, 'I': 1, 'II': 2, 'III': 3, 'IV': 4, 'V': 5 };
  const levelRank = (tag = '') => {
    const ch = tag.trim()[0] || '';
    return ROMAN_RANK[ch] ?? 9;
  };
  const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) =>
    ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const fmt = (v, d = 2) => (typeof v === 'number' && isFinite(v)) ? v.toFixed(d) : '—';

  // ---------------- DOM 小工具 ----------------
  function el(tag, attrs = {}, children = []) {
    const e = document.createElement(tag);
    for (const [k, v] of Object.entries(attrs)) {
      if (k === 'class') e.className = v;
      else if (k === 'html') e.innerHTML = v;
      else if (k === 'text') e.textContent = v;
      else if (k.startsWith('on') && typeof v === 'function') e.addEventListener(k.slice(2), v);
      else if (v !== null && v !== undefined) e.setAttribute(k, v);
    }
    for (const ch of [].concat(children)) {
      if (ch == null) continue;
      e.appendChild(typeof ch === 'string' ? document.createTextNode(ch) : ch);
    }
    return e;
  }

  function field(label, { value = '', type = 'text', step, placeholder = '', onInput, disabled = false } = {}) {
    const wrap = el('label', { class: 'form-field' });
    wrap.appendChild(el('span', { text: label }));
    const inp = el('input', { type, value: value ?? '', placeholder, disabled });
    if (step !== undefined) inp.setAttribute('step', step);
    if (onInput) inp.addEventListener('input', () => onInput(inp.value, inp));
    wrap.appendChild(inp);
    return wrap;
  }

  function selectField(label, value, options, onChange) {
    const wrap = el('label', { class: 'form-field' });
    wrap.appendChild(el('span', { text: label }));
    const sel = el('select');
    for (const [v, t] of options) {
      const o = el('option', { value: v, text: t });
      if (String(v) === String(value)) o.selected = true;
      sel.appendChild(o);
    }
    sel.addEventListener('change', () => onChange(sel.value));
    wrap.appendChild(sel);
    return wrap;
  }

  function checkField(label, checked, onChange) {
    const wrap = el('label', { class: 'form-check' });
    const cb = el('input', { type: 'checkbox' });
    cb.checked = !!checked;
    cb.addEventListener('change', () => onChange(cb.checked));
    wrap.prepend(cb);
    wrap.appendChild(document.createTextNode(label));
    return wrap;
  }

  // ---------------- 数据加载 / 计算 ----------------
  async function loadScenario(scenario) {
    setBanner(null);
    const hint = $('#diagramHint');
    hint.classList.remove('hidden');
    hint.textContent = scenario === 'conflict' ? '正在载入冲突示例…' : '正在载入示例网络…';
    try {
      state.network = await API.sample(scenario);
      state.selection = null;
      state.dirty = false;
      await runCalc();
    } catch (e) {
      hint.textContent = '示例加载失败：' + e.message;
    }
  }

  async function runCalc() {
    if (!state.network) return;
    const btn = $('#btnCalc');
    btn.disabled = true;
    btn.textContent = '计算中…';
    try {
      state.report = await API.calculate(state.network);
      state.dirty = false;
      btn.classList.remove('dirty');
      renderAll();
    } catch (e) {
      console.error(e);
      setBanner({ kind: 'fail', title: '计算失败：' + e.message, items: e.detail?.detail ? [e.detail.detail] : [] });
    } finally {
      btn.disabled = false;
      btn.textContent = '▶ 开始整定计算';
    }
  }

  function markDirty() {
    state.dirty = true;
    $('#btnCalc').classList.add('dirty');
    $('#netName').textContent = (state.network?.name || '') + '（参数已修改，待计算）';
  }

  // ---------------- 总渲染 ----------------
  function renderAll() {
    const net = state.network, rep = state.report;
    $('#netName').textContent = net?.name || '';
    $('#diagramHint').classList.add('hidden');
    renderDiagram();
    renderBanner();
    renderScTable();
    renderRelayTable();
    renderCoord();
    renderFormula();
    TCC.render($('#tccChart'), $('#tccLegend'), rep, state.tccHidden);
    renderInspector();
    applyZoom();
  }

  function renderDiagram() {
    Diagram.render($('#diagram'), {
      network: state.network,
      report: state.report,
      selection: state.selection,
      showSc: state.showSc,
      onSelect: select,
    });
  }

  function renderBanner() {
    const rep = state.report;
    const banner = $('#banner');
    if (!rep) { banner.className = 'banner hidden'; banner.innerHTML = ''; return; }
    const ok = rep.summary.overallOk;
    banner.className = `banner ${ok ? 'ok' : 'fail'}`;
    const icon = ok ? '✅' : '⚠️';
    const items = (rep.issues || []).filter(i => i.severity === 'error').slice(0, 6)
      .map(i => `<li>${esc(i.message)}</li>`).join('');
    banner.innerHTML = `<span class="b-icon">${icon}</span>
      <div><div>${esc(rep.summary.headline)}</div>${items ? `<ul>${items}</ul>` : ''}</div>`;
  }

  function setBanner(b) {
    const banner = $('#banner');
    if (!b) { banner.className = 'banner hidden'; banner.innerHTML = ''; return; }
    banner.className = `banner ${b.kind || 'fail'}`;
    banner.innerHTML = `<span class="b-icon">${b.kind === 'ok' ? '✅' : '⚠️'}</span><div><div>${esc(b.title)}</div>${(b.items || []).length ? `<ul>${b.items.map(i => `<li>${esc(i)}</li>`).join('')}</ul>` : ''}</div>`;
  }

  // ---------------- 短路电流表 ----------------
  function renderScTable() {
    const body = $('#scBody');
    body.innerHTML = '';
    for (const b of state.report?.buses || []) {
      const tr = el('tr');
      tr.innerHTML = `<td><strong>${esc(b.name)}</strong><br><span style="color:var(--ink-3);font-size:11px;font-family:var(--mono)">${esc(b.id)}</span></td>
        <td class="num">${fmt(b.voltageKv, 1)}</td>
        <td class="num"><strong>${fmt(b.i3MaxKa, 2)}</strong></td>
        <td class="num">${fmt(b.i3MinKa, 2)}</td>
        <td class="num"><strong>${fmt(b.i1MaxKa, 2)}</strong></td>
        <td class="num">${fmt(b.i1MinKa, 2)}</td>
        <td class="num">${fmt(b.z1Pu, 3)}</td>
        <td class="num">${fmt(b.z0PuMax, 3)}</td>`;
      tr.addEventListener('click', () => select({ kind: 'bus', id: b.id }));
      body.appendChild(tr);
    }
  }

  // ---------------- 保护整定表 ----------------
  function sortedRelays() {
    return [...(state.report?.relays || [])].sort((a, b) =>
      levelRank(a.levelTag) - levelRank(b.levelTag) || a.id.localeCompare(b.id));
  }

  function statusPill(status) {
    if (status === 'fail') return '<span class="pill fail">● 不通过</span>';
    if (status === 'warn') return '<span class="pill warn">● 警告</span>';
    return '<span class="pill ok">● 通过</span>';
  }

  function renderRelayTable() {
    const body = $('#relayBody');
    body.innerHTML = '';
    for (const r of sortedRelays()) {
      const tr = el('tr');
      tr.innerHTML = `<td>${esc(r.levelTag)}<br><span style="color:var(--ink-3);font-size:11px;font-family:var(--mono)">${esc(r.id)}</span></td>
        <td><strong>${esc(r.name)}</strong></td>
        <td>${esc(r.curveName)}</td>
        <td class="num">${fmt(r.tms, 3)}${r.tmsAuto ? '' : '<span class="man-tag">手动</span>'}</td>
        <td class="num">${fmt(r.ipA, 0)}${r.ipAuto ? '' : '<span class="man-tag">手动</span>'}</td>
        <td class="num">${fmt(r.loadRunA, 0)}</td>
        <td class="num">${fmt(r.ctPrimaryA / r.ctSecondaryA, 0)}:${fmt(r.ctSecondaryA, 0)}</td>
        <td class="num" style="color:${r.sensitivityOk ? 'var(--ok)' : 'var(--fail)'};font-weight:700">${fmt(r.sensitivityKsen, 2)}</td>
        <td class="num">${fmt(r.instantA, 0)}</td>
        <td>${statusPill(r.status)}</td>`;
      tr.addEventListener('click', () => select({ kind: 'relay', id: r.id }));
      body.appendChild(tr);
    }
  }

  // ---------------- 配合校验 ----------------
  function renderCoord() {
    const rep = state.report;
    const badge = $('#coordBadge');
    const failCount = rep?.summary?.failCount || 0;
    badge.textContent = failCount;
    badge.classList.toggle('hidden', failCount === 0);

    const sum = $('#coordSummary');
    sum.innerHTML = '';
    if (!rep) return;
    const s = rep.summary;
    const cards = [
      ['accent', s.pairCount, '配合级对总数'],
      ['ok', s.passCount, '级差配合通过'],
      ['fail', s.failCount, '配合失败（指出级别）'],
      ['fail', s.sensitivityFailCount, '灵敏度不足'],
      [s.overallOk ? 'ok' : 'fail', s.overallOk ? '全部满足' : '存在冲突', '总体结论'],
    ];
    for (const [cls, v, l] of cards) {
      sum.appendChild(el('div', { class: `stat-card ${cls}` }, [
        el('div', { class: 'v', text: String(v) }),
        el('div', { class: 'l', text: l }),
      ]));
    }

    const issueList = $('#issueList');
    issueList.innerHTML = '';
    for (const i of rep.issues || []) {
      const d = el('div', { class: `issue ${i.severity === 'error' ? 'error' : 'warning'}` });
      d.innerHTML = `<span class="code">${esc(i.code)}</span><span>${esc(i.message)}</span>`;
      if (i.relayId) d.style.cursor = 'pointer';
      d.addEventListener('click', () => i.relayId && select({ kind: 'relay', id: i.relayId }));
      issueList.appendChild(d);
    }

    const box = $('#checkCards');
    box.innerHTML = '';
    for (const c of rep.checks || []) {
      const card = el('div', { class: `check-card ${c.verdict === 'FAIL' ? 'fail' : 'ok'}` });
      const head = el('div', { class: 'cc-head' });
      head.innerHTML = `<span class="cc-title"><b style="font-family:var(--mono)">${c.id}</b>
        ${esc(c.upstreamId)} ${esc(c.upstreamName)}<span class="arrow">→</span>${esc(c.downstreamId)} ${esc(c.downstreamName)}</span>
        ${statusPill(c.verdict === 'FAIL' ? 'fail' : 'ok')}`;
      card.appendChild(head);

      const body = el('div', { class: 'cc-body' });
      const kv = (k, v) => el('div', { class: 'cc-kv' }, [el('span', { text: k }), el('span', { html: v })]);
      body.appendChild(kv('配合点', esc(c.coordBusName)));
      body.appendChild(kv('要求级差 CTI', `${fmt(c.ctiS, 2)} s`));
      body.appendChild(kv('上级所需 TMS', `${fmt(c.tmsRequired, 3)}${c.tmsClamped ? '（超上限钳位）' : ''}`));
      body.appendChild(kv('上级实际 TMS', fmt(c.tmsUsed, 3)));
      body.appendChild(kv('配合点裕度 t上−t下', `${fmt(c.marginAtCoordS, 3)} s`));
      body.appendChild(kv('全扫描最劣裕度', `${fmt(c.minMarginS, 3)} s`));

      const pts = el('div', { class: 'cc-points cc-section' });
      pts.innerHTML = `
        <div class="pt-box u"><h5>■ 上级 ${esc(c.upstreamId)}（CT 侧）</h5>
          <div class="big">${fmt(c.coordUp.timeS, 3)} s</div>
          <div class="sub">I=${fmt(c.coordUp.currentKa, 2)} kA · r=${fmt(c.coordUp.ratio, 1)}×Ip</div></div>
        <div class="pt-box d"><h5>▲ 下级 ${esc(c.downstreamId)}（CT 侧）</h5>
          <div class="big">${fmt(c.coordDown.timeS, 3)} s</div>
          <div class="sub">I=${fmt(c.coordDown.currentKa, 2)} kA · r=${fmt(c.coordDown.ratio, 1)}×Ip</div></div>`;
      body.appendChild(pts);

      body.appendChild(kv('上级设备热稳允许 / 利用率',
        `${isFinite(c.thermalUpAllowS) ? fmt(c.thermalUpAllowS, 2) + ' s' : '—'} / <b style="color:${c.thermalUpUtilMax > 1 ? 'var(--fail)' : c.thermalUpUtilMax > 0.8 ? 'var(--warn)' : 'inherit'}">${(c.thermalUpUtilMax * 100).toFixed(0)}%</b>`));
      body.appendChild(kv('下级设备热稳允许 / 利用率',
        `${isFinite(c.thermalDownAllowS) ? fmt(c.thermalDownAllowS, 2) + ' s' : '—'} / <b style="color:${c.thermalDownUtilMax > 1 ? 'var(--fail)' : c.thermalDownUtilMax > 0.8 ? 'var(--warn)' : 'inherit'}">${(c.thermalDownUtilMax * 100).toFixed(0)}%</b>`));

      if (c.warnings?.length) {
        const w = el('div', { class: 'cc-warn cc-section', html: c.warnings.map(esc).join('<br>') });
        body.appendChild(w);
      }
      if (c.reasons?.length) {
        const rs = el('div', { class: 'cc-reasons' });
        for (const r of c.reasons) rs.appendChild(el('div', { class: 'cc-reason', text: '✖ ' + r }));
        body.appendChild(rs);
        const resp = c.responsibleLevel ? state.network?.relays.find(r => r.id === c.responsibleLevel) : null;
        body.appendChild(el('div', { class: 'cc-fix', html:
          `👉 <b>失败级别：${esc(c.responsibleLevel || c.upstreamId)}</b>${resp ? '（' + esc(resp.name) + '）' : ''}。` +
          `处置建议：下调下级曲线/TMS（如改用 VI/EI）、增大上级 TMS 或更换热稳定更高的设备；修改右侧参数后重新计算。` }));
        const jump = el('button', { class: 'btn btn-mini', type: 'button', style: 'grid-column:1/-1;justify-self:start' }, '定位该保护');
        jump.addEventListener('click', () => select({ kind: 'relay', id: c.responsibleLevel || c.upstreamId }));
        body.appendChild(jump);
      }
      card.appendChild(body);
      box.appendChild(card);
    }
  }

  // ---------------- 公式 ----------------
  function renderFormula() {
    const box = $('#formulaList');
    box.innerHTML = '';
    for (const n of state.report?.formulaNotes || []) {
      box.appendChild(el('div', { class: 'formula-item', html: esc(n) }));
    }
  }

  // ---------------- 检查器（参数录入） ----------------
  function select(sel) {
    state.selection = (sel && sel.kind !== 'none') ? sel : null;
    renderInspector();
    renderDiagram();
    if (state.selection && window.innerWidth < 1180) {
      $('.inspector').scrollIntoView({ behavior: 'smooth', block: 'start' });
    }
  }

  function findById(arr, id) { return arr.find(x => x.id === id); }

  function renderInspector() {
    const body = $('#inspectorBody');
    body.innerHTML = '';
    const sel = state.selection;
    if (!sel) {
      body.innerHTML = `<p class="muted">点击单线图中的<strong>母线、线路、变压器、负荷、接地装置或保护继电器</strong>，即可在此录入/修改参数。修改后点击右上角「开始整定计算」。</p>
        <div class="inspector-tip"><h3>计算流程</h3><ol>
          <li>录入拓扑与元件参数（示例数据已虚构填入）</li>
          <li>对称分量法计算各点三相 / 单相接地 max、min 短路电流</li>
          <li>按最大负荷整定各级过流动作电流 Ip，校验灵敏系数</li>
          <li>自末端向电源逐对求解反时限 TMS，保证 CTI 级差</li>
          <li>校验设备热稳定 I²t；不满足时指出失败级别与原因</li>
        </ol></div>`;
      return;
    }
    const net = state.network;
    if (sel.kind === 'relay') return renderRelayInspector(body, sel.id);
    if (sel.kind === 'bus') return renderBusInspector(body, sel.id);
    if (sel.kind === 'branch') return renderBranchInspector(body, sel.id);
    if (sel.kind === 'load') return renderLoadInspector(body, sel.id);
    if (sel.kind === 'shunt') return renderShuntInspector(body, sel.id);
    if (sel.kind === 'source') return renderSourceInspector(body);
  }

  function inspHeader(tag, title, status) {
    const h = el('div', { class: 'insp-head' });
    h.appendChild(el('span', { class: 'insp-tag', text: tag }));
    h.appendChild(el('h3', { text: title }));
    if (status) h.appendChild(el('span', { class: `insp-status ${status}`, text: status === 'fail' ? '不通过' : status === 'warn' ? '警告' : '通过' }));
    return h;
  }

  function readout(rows) {
    const box = el('div', { class: 'insp-readout insp-section' });
    box.appendChild(el('h4', { text: '上次计算结果（点击「开始整定计算」刷新）' }));
    for (const [k, v, color] of rows) {
      const r = el('div', { class: 'row' }, [el('span', { text: k })]);
      const val = el('span', { text: v });
      if (color) val.style.color = color;
      r.appendChild(val);
      box.appendChild(r);
    }
    return box;
  }

  function renderRelayInspector(body, id) {
    const r = findById(state.network.relays, id);
    if (!r) return;
    const dto = state.report?.relays?.find(x => x.id === id);
    body.appendChild(inspHeader('保护继电器', `${r.id} · ${r.name}`, dto?.status));

    const grid = el('div', { class: 'form-grid' });
    grid.appendChild(field('保护名称', { value: r.name, onInput: v => { r.name = v; markDirty(); } }));
    grid.appendChild(field('级别标签', { value: r.levelTag, onInput: v => { r.levelTag = v; markDirty(); } }));
    grid.appendChild(selectField('反时限曲线', r.curveType,
      [['SI', '标准反时限 SI'], ['VI', '非常反时限 VI'], ['EI', '极端反时限 EI'], ['LTI', '长时反时限 LTI']],
      v => { r.curveType = v; markDirty(); renderDiagram(); }));
    grid.appendChild(field('CT 一次电流 A', { type: 'number', step: 1, value: r.ctPrimaryA,
      onInput: v => { r.ctPrimaryA = parseFloat(v) || 0; markDirty(); } }));
    grid.appendChild(field('CT 二次电流 A', { type: 'number', step: 0.1, value: r.ctSecondaryA,
      onInput: v => { r.ctSecondaryA = parseFloat(v) || 5; markDirty(); } }));
    grid.appendChild(field('动作电流下限 A（如变压器额定）', { type: 'number', step: 1, value: r.pickupFloorA || '',
      placeholder: '0 = 无下限', onInput: v => { r.pickupFloorA = parseFloat(v) || 0; markDirty(); } }));

    // TMS：勾选=自动求解；取消勾选或直接填值=手动
    const tmsCb = el('input', { type: 'checkbox' });
    tmsCb.checked = r.tmsOverride == null;
    grid.appendChild(el('label', { class: 'form-check' }, [tmsCb, document.createTextNode('自动配合求解 TMS（取消勾选则使用手填值）')]));
    const tmsInput = field('时间倍数 TMS（留空=自动）', {
      type: 'number', step: 0.01, value: r.tmsOverride ?? '', placeholder: `自动 ≈ ${dto ? dto.tms : '—'}`,
      onInput: (v) => { r.tmsOverride = v === '' ? null : (parseFloat(v) || 0); tmsCb.checked = r.tmsOverride == null; markDirty(); },
    });
    grid.appendChild(tmsInput);
    tmsCb.addEventListener('change', () => {
      if (tmsCb.checked) r.tmsOverride = null;
      else r.tmsOverride = parseFloat(tmsInput.querySelector('input').value) || 0.1;
      markDirty();
    });

    // Ip：勾选=自动整定；取消勾选或直接填值=手动
    const ipCb = el('input', { type: 'checkbox' });
    ipCb.checked = r.ipOverrideA == null;
    grid.appendChild(el('label', { class: 'form-check' }, [ipCb, document.createTextNode('动作电流 Ip 自动整定（取消勾选则手填）')]));
    const ipInput = field('动作电流 Ip (A)（留空=自动）', {
      type: 'number', step: 1, value: r.ipOverrideA ?? '', placeholder: `自动 ≈ ${dto ? dto.ipA : '—'}`,
      onInput: (v) => { r.ipOverrideA = v === '' ? null : (parseFloat(v) || 0); ipCb.checked = r.ipOverrideA == null; markDirty(); },
    });
    grid.appendChild(ipInput);
    ipCb.addEventListener('change', () => {
      if (ipCb.checked) r.ipOverrideA = null;
      else r.ipOverrideA = parseFloat(ipInput.querySelector('input').value) || 100;
      markDirty();
    });

    grid.appendChild(field('本对 CTI 覆盖 s（空=全局 0.30）', { type: 'number', step: 0.01, value: r.ctiOverrideS ?? '',
      placeholder: '0.30', onInput: v => { r.ctiOverrideS = v === '' ? null : (parseFloat(v) || null); markDirty(); } }));
    body.appendChild(grid);

    if (dto) {
      body.appendChild(readout([
        ['整定 TMS', `${fmt(dto.tms, 3)} ${dto.tmsAuto ? '（自动求解）' : '（手动）'}`],
        ['整定 Ip', `${fmt(dto.ipA, 0)} A ${dto.ipAuto ? '（自动）' : '（手动）'}`],
        ['计算最大负荷', `${fmt(dto.loadRunA, 0)} A`],
        ['灵敏系数', `${fmt(dto.sensitivityKsen, 2)}（要求 ≥1.3）`, dto.sensitivityOk ? 'var(--ok)' : 'var(--fail)'],
        ['速断建议动作电流', `${fmt(dto.instantA, 0)} A（瞬动）`],
        ['CT 变比', `${fmt(dto.ctRatio, 0)}/${fmt(dto.ctSecondaryA, 0)}`],
      ]));
      const relChecks = (state.report.checks || []).filter(c => c.upstreamId === r.id || c.downstreamId === r.id);
      if (relChecks.length) {
        const sec = el('div', { class: 'insp-section' });
        sec.appendChild(el('h4', { text: '相关配合对' }));
        for (const c of relChecks) {
          const b = el('button', { class: 'rel-link', type: 'button' }, [
            el('b', { text: c.id }),
            document.createTextNode(`${c.upstreamId}→${c.downstreamId} · ${c.verdict === 'OK' ? '通过' : '失败'} · 最劣裕度 ${fmt(c.minMarginS, 2)}s`),
          ]);
          if (c.verdict === 'FAIL') b.style.borderColor = '#f0a6ab';
          b.addEventListener('click', () => { document.querySelector('.tab[data-tab="coord"]').click(); });
          sec.appendChild(b);
        }
        body.appendChild(sec);
      }
    }
    const acts = el('div', { class: 'insp-actions' });
    const calcBtn = el('button', { class: 'btn btn-primary', type: 'button', text: '重新计算并校核' });
    calcBtn.addEventListener('click', runCalc);
    acts.appendChild(calcBtn);
    body.appendChild(acts);
  }

  function renderBusInspector(body, id) {
    const b = findById(state.network.buses, id);
    if (!b) return;
    body.appendChild(inspHeader('母线', b.name));
    const grid = el('div', { class: 'form-grid' });
    grid.appendChild(field('母线名称', { value: b.name, onInput: v => { b.name = v; markDirty(); renderDiagram(); } }));
    grid.appendChild(selectField('电压等级 kV', b.voltageKv,
      [[110, '110 kV'], [10.5, '10.5 kV'], [0.4, '0.4 kV']],
      v => { b.voltageKv = parseFloat(v); markDirty(); renderInspector(); renderDiagram(); }));
    body.appendChild(grid);

    const sc = state.report?.buses?.find(x => x.id === id);
    if (sc) body.appendChild(readout([
      ['三相短路 max / min', `${fmt(sc.i3MaxKa, 2)} / ${fmt(sc.i3MinKa, 2)} kA`],
      ['单相接地 max / min', `${fmt(sc.i1MaxKa, 2)} / ${fmt(sc.i1MinKa, 2)} kA`],
      ['正序阻抗 Z1Σ', `${fmt(sc.z1Pu, 4)} pu（${fmt(sc.z1OhmMax, 3)} Ω）`],
      ['零序阻抗 Z0Σ', `${fmt(sc.z0PuMax, 4)} pu（${fmt(sc.z0OhmMax, 3)} Ω）`],
    ]));

    const related = [
      ...state.network.branches.filter(x => x.parentBusId === id || x.childBusId === id).map(x => ['branch', x.id, `${x.id} ${x.name}`]),
      ...state.network.loads.filter(x => x.busId === id).map(x => ['load', x.id, `${x.id} ${x.name}`]),
      ...state.network.shunts.filter(x => x.busId === id).map(x => ['shunt', x.id, `${x.id} ${x.name}`]),
      ...state.network.relays.filter(x => x.locationBusId === id).map(x => ['relay', x.id, `${x.id} ${x.name}`]),
    ];
    if (related.length) {
      const sec = el('div', { class: 'insp-section' });
      sec.appendChild(el('h4', { text: '连接元件（点击跳转）' }));
      for (const [kind, rid, label] of related) {
        const btn = el('button', { class: 'rel-link', type: 'button' }, [el('b', { text: kind === 'branch' ? '支路' : kind === 'relay' ? '保护' : kind === 'load' ? '负荷' : '接地' }), document.createTextNode(' ' + label)]);
        btn.addEventListener('click', () => select({ kind, id: rid }));
        sec.appendChild(btn);
      }
      body.appendChild(sec);
    }
  }

  function renderBranchInspector(body, id) {
    const br = findById(state.network.branches, id);
    if (!br) return;
    body.appendChild(inspHeader(br.kind === 'Transformer' ? '变压器' : '线路/电缆', `${br.id} · ${br.name}`));
    const grid = el('div', { class: 'form-grid' });
    grid.appendChild(field('名称', { value: br.name, onInput: v => { br.name = v; markDirty(); renderDiagram(); } }));
    grid.appendChild(field('设备类型', { type: 'text', value: br.kind, onInput: v => { br.kind = v === 'Transformer' ? 'Transformer' : (v === 'Line' ? 'Line' : 'Cable'); markDirty(); } }));

    if (br.kind === 'Transformer') {
      grid.appendChild(field('额定容量 Sn (MVA)', { type: 'number', step: 0.1, value: br.snMva, onInput: v => { br.snMva = parseFloat(v) || 0; markDirty(); } }));
      grid.appendChild(field('短路电压 Uk (%)', { type: 'number', step: 0.1, value: br.ukPercent, onInput: v => { br.ukPercent = parseFloat(v) || 0; markDirty(); } }));
      grid.appendChild(field('高压侧额定电压 kV', { type: 'number', step: 0.1, value: br.uhKv, onInput: v => { br.uhKv = parseFloat(v) || 0; markDirty(); } }));
      grid.appendChild(field('低压侧额定电压 kV', { type: 'number', step: 0.1, value: br.ulKv, onInput: v => { br.ulKv = parseFloat(v) || 0; markDirty(); } }));
      grid.appendChild(selectField('接线组别', br.vectorGroup,
        [['YNd11', 'YNd11（高压接地Y/低压Δ）'], ['Dyn11', 'Dyn11（高压Δ/低压接地Y）'], ['YNyn0', 'YNyn0（两侧接地Y）']],
        v => { br.vectorGroup = v; markDirty(); }));
      grid.appendChild(field('Z0/Z1 比值', { type: 'number', step: 0.05, value: br.z0Ratio, onInput: v => { br.z0Ratio = parseFloat(v) || 1; markDirty(); } }));
      grid.appendChild(field('额定电流 A（展示）', { type: 'number', step: 1, value: br.ratedCurrentA || '', onInput: v => { br.ratedCurrentA = parseFloat(v) || 0; markDirty(); } }));
    } else {
      grid.appendChild(field('长度 km', { type: 'number', step: 0.01, value: br.lengthKm, onInput: v => { br.lengthKm = parseFloat(v) || 0; markDirty(); renderDiagram(); } }));
      grid.appendChild(field('正序 R1 Ω/km', { type: 'number', step: 0.001, value: br.r1OhmPerKm, onInput: v => { br.r1OhmPerKm = parseFloat(v) || 0; markDirty(); } }));
      grid.appendChild(field('正序 X1 Ω/km', { type: 'number', step: 0.001, value: br.x1OhmPerKm, onInput: v => { br.x1OhmPerKm = parseFloat(v) || 0; markDirty(); } }));
      grid.appendChild(field('零序 R0 Ω/km', { type: 'number', step: 0.001, value: br.r0OhmPerKm, onInput: v => { br.r0OhmPerKm = parseFloat(v) || 0; markDirty(); } }));
      grid.appendChild(field('零序 X0 Ω/km', { type: 'number', step: 0.001, value: br.x0OhmPerKm, onInput: v => { br.x0OhmPerKm = parseFloat(v) || 0; markDirty(); } }));
      grid.appendChild(field('长期允许载流量 A', { type: 'number', step: 1, value: br.ratedCurrentA || '', onInput: v => { br.ratedCurrentA = parseFloat(v) || 0; markDirty(); } }));
      grid.appendChild(field('电缆热稳定系数 K（铜XLPE=143）', { type: 'number', step: 1, value: br.thermalK ?? '', placeholder: '如 143', onInput: v => { br.thermalK = v === '' ? null : parseFloat(v); markDirty(); } }));
      grid.appendChild(field('导体截面 mm²', { type: 'number', step: 1, value: br.conductorAreaMm2 ?? '', placeholder: '如 300', onInput: v => { br.conductorAreaMm2 = v === '' ? null : parseFloat(v); markDirty(); } }));
    }
    grid.appendChild(field('短时耐受电流 Ith (kA)', { type: 'number', step: 0.5, value: br.thermalIka || '', placeholder: '0 = 用电缆 K·A 公式', onInput: v => { br.thermalIka = parseFloat(v) || 0; markDirty(); } }));
    grid.appendChild(field('短时耐受时间 tth (s)', { type: 'number', step: 0.5, value: br.thermalS, onInput: v => { br.thermalS = parseFloat(v) || 3; markDirty(); } }));
    body.appendChild(grid);

    const acts = el('div', { class: 'insp-actions' });
    const calcBtn = el('button', { class: 'btn btn-primary', type: 'button', text: '重新计算' });
    calcBtn.addEventListener('click', runCalc);
    acts.appendChild(calcBtn);
    body.appendChild(acts);
  }

  function renderLoadInspector(body, id) {
    const ld = findById(state.network.loads, id);
    if (!ld) return;
    body.appendChild(inspHeader('负荷', `${ld.id} · ${ld.name}`));
    const grid = el('div', { class: 'form-grid' });
    grid.appendChild(field('负荷名称', { value: ld.name, onInput: v => { ld.name = v; markDirty(); renderDiagram(); } }));
    grid.appendChild(field('有功功率 P (kW)', { type: 'number', step: 10, value: ld.pkw, onInput: v => { ld.pkw = parseFloat(v) || 0; markDirty(); } }));
    grid.appendChild(field('功率因数 cosφ', { type: 'number', step: 0.01, value: ld.cosphi, onInput: v => { ld.cosphi = parseFloat(v) || 0.85; markDirty(); } }));
    grid.appendChild(checkField('含电动机（自启动裕度）', ld.hasMotor, on => { ld.hasMotor = on; markDirty(); renderDiagram(); }));
    body.appendChild(grid);
    const acts = el('div', { class: 'insp-actions' });
    const calcBtn = el('button', { class: 'btn btn-primary', type: 'button', text: '重新计算' });
    calcBtn.addEventListener('click', runCalc);
    acts.appendChild(calcBtn);
    body.appendChild(acts);
  }

  function renderShuntInspector(body, id) {
    const sh = findById(state.network.shunts, id);
    if (!sh) return;
    body.appendChild(inspHeader('零序接地通路', sh.name));
    const grid = el('div', { class: 'form-grid' });
    grid.appendChild(field('名称', { value: sh.name, onInput: v => { sh.name = v; markDirty(); renderDiagram(); } }));
    grid.appendChild(selectField('类型', sh.kind,
      [['GroundingTransformer', '接地变压器+电阻'], ['SolidGround', '中性点直接接地'], ['ArcSuppression', '消弧线圈']],
      v => { sh.kind = v; markDirty(); }));
    grid.appendChild(field('接地装置零序阻抗 Z0 (Ω)', { type: 'number', step: 0.1, value: sh.z0Ohm, onInput: v => { sh.z0Ohm = parseFloat(v) || 0; markDirty(); } }));
    grid.appendChild(field('中性点电阻 Rn (Ω，按 3Rn 入零序网)', { type: 'number', step: 0.5, value: sh.neutralResistorOhm, onInput: v => { sh.neutralResistorOhm = parseFloat(v) || 0; markDirty(); } }));
    body.appendChild(grid);
    const acts = el('div', { class: 'insp-actions' });
    const calcBtn = el('button', { class: 'btn btn-primary', type: 'button', text: '重新计算' });
    calcBtn.addEventListener('click', runCalc);
    acts.appendChild(calcBtn);
    body.appendChild(acts);
  }

  function renderSourceInspector(body) {
    const s = state.network.source;
    body.appendChild(inspHeader('系统电源', '110kV 等值系统'));
    const grid = el('div', { class: 'form-grid' });
    grid.appendChild(field('最大方式短路容量 (MVA)', { type: 'number', step: 50, value: s.sscMaxMva, onInput: v => { s.sscMaxMva = parseFloat(v) || 0; markDirty(); } }));
    grid.appendChild(field('最小方式短路容量 (MVA)', { type: 'number', step: 50, value: s.sscMinMva, onInput: v => { s.sscMinMva = parseFloat(v) || 0; markDirty(); } }));
    grid.appendChild(field('Z2/Z1', { type: 'number', step: 0.05, value: s.z2Ratio, onInput: v => { s.z2Ratio = parseFloat(v) || 1; markDirty(); } }));
    grid.appendChild(field('Z0/Z1（110kV 接地系统）', { type: 'number', step: 0.1, value: s.z0Ratio, onInput: v => { s.z0Ratio = parseFloat(v) || 1; markDirty(); } }));
    body.appendChild(grid);
    const acts = el('div', { class: 'insp-actions' });
    const calcBtn = el('button', { class: 'btn btn-primary', type: 'button', text: '重新计算' });
    calcBtn.addEventListener('click', runCalc);
    acts.appendChild(calcBtn);
    body.appendChild(acts);
  }

  // ---------------- 缩放 ----------------
  function applyZoom() {
    const svg = $('#diagram');
    svg.style.width = `${Diagram.W * state.zoom}px`;
    svg.style.height = `${Diagram.H * state.zoom}px`;
    $('#zoomLabel').textContent = `${Math.round(state.zoom * 100)}%`;
  }
  function fitZoom() {
    const wrap = $('#diagramWrap');
    state.zoom = Math.max(0.4, Math.min(1, (wrap.clientWidth - 12) / Diagram.W));
    applyZoom();
  }

  // ---------------- 事件接线 ----------------
  $('#btnSample').addEventListener('click', () => loadScenario('normal'));
  $('#btnConflict').addEventListener('click', () => loadScenario('conflict').then(() => {
    if (state.report && !state.report.summary.overallOk) $$('.tab').find(t => t.dataset.tab === 'coord')?.click();
  }));
  $('#btnCalc').addEventListener('click', runCalc);
  $('#btnExport').addEventListener('click', () => {
    if (state.report) API.exportJson(`relay-report-${state.network.scenario || 'normal'}.json`, { network: state.network, report: state.report });
    else if (state.network) API.exportJson('relay-network.json', state.network);
  });
  $('#zoomIn').addEventListener('click', () => { state.zoom = Math.min(2, state.zoom + 0.15); applyZoom(); });
  $('#zoomOut').addEventListener('click', () => { state.zoom = Math.max(0.4, state.zoom - 0.15); applyZoom(); });
  $('#zoomFit').addEventListener('click', fitZoom);
  $('#toggleSc').addEventListener('change', (e) => { state.showSc = e.target.checked; renderDiagram(); });

  $$('.tab').forEach(t => t.addEventListener('click', () => {
    $$('.tab').forEach(x => x.classList.toggle('active', x === t));
    const name = t.dataset.tab;
    $$('.tab-panel').forEach(p => p.classList.toggle('active', p.dataset.panel === name));
    if (name === 'tcc' && state.report) TCC.render($('#tccChart'), $('#tccLegend'), state.report, state.tccHidden);
    try { history.replaceState(null, '', '#' + name); } catch { /* file:// 等环境忽略 */ }
  }));

  window.addEventListener('resize', () => { /* 保持用户缩放；「适配宽度」可重新 fit */ });

  // ---------------- 启动（支持 #conflict 冲突演示、#tcc 等标签页深链） ----------------
  fitZoom();
  const hash = location.hash.replace('#', '');
  if (['sc', 'relay', 'coord', 'tcc', 'formula'].includes(hash)) {
    document.querySelector(`.tab[data-tab="${hash}"]`)?.click();
  }
  const startupScenario = hash.includes('conflict') ? 'conflict' : 'normal';
  loadScenario(startupScenario).then(() => {
    if (startupScenario === 'conflict' && state.report && !state.report.summary.overallOk) {
      $$('.tab').find(t => t.dataset.tab === 'coord')?.click();
    }
  });
})();
