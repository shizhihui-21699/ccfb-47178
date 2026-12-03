/* 原生 JS + SVG 辐射状单线图渲染器（无依赖）。
 * 布局：左→右按拓扑深度分列，叶节点分配纵向槽位，母线按子节点均值定位；
 * 10kV 主母线与 0.4kV 母线绘制成竖母线排，馈线从母排不同槽位引出。
 * 注意：网络模型来自 /api/sample 的 camelCase JSON，本文件一律使用 camelCase 字段。 */
window.Diagram = (() => {
  const NS = 'http://www.w3.org/2000/svg';
  const W = 1620, H = 880;
  const X0 = 70, DX = 250, Y_TOP = 150, PITCH = 250;

  function el(name, attrs = {}, parent) {
    const e = document.createElementNS(NS, name);
    for (const [k, v] of Object.entries(attrs)) {
      if (v === null || v === undefined) continue;
      if (k === 'text') e.textContent = v;
      else e.setAttribute(k, String(v));
    }
    if (parent) parent.appendChild(e);
    return e;
  }

  function txt(parent, x, y, s, cls, anchor = 'middle', extra = {}) {
    return el('text', { x, y, class: cls, 'text-anchor': anchor, text: s, ...extra }, parent);
  }

  /** 图上短标签：去掉型号串，保留编号 + 名称。 */
  function shortLabel(br) {
    let n = (br.name || '').replace(/\s*(YJV22?|YJ|SCB\d+|SZ\d+|S\d+)[A-Za-z0-9×.\-/]*g?/g, ' ');
    n = n.replace(/\s*(电缆|线路)\s*$/, '').replace(/\s+/g, ' ').trim();
    return `${br.id} ${n}`;
  }

  function buildLayout(net) {
    const bus = Object.fromEntries(net.buses.map(b => [b.id, b]));
    const outgoing = {};
    for (const b of net.branches) (outgoing[b.parentBusId] ??= []).push(b);
    for (const k in outgoing) outgoing[k].sort((a, b) => a.id.localeCompare(b.id));

    const rootId = (net.source && bus[net.source.busId])
      ? net.source.busId
      : (net.buses.find(b => !net.branches.some(br => br.childBusId === b.id))?.id ?? net.buses[0].id);

    const pos = {};
    let slot = 0;
    (function layout(id, depth) {
      const kids = outgoing[id] || [];
      const x = X0 + depth * DX;
      if (kids.length === 0) {
        pos[id] = { x, y: Y_TOP + slot * PITCH, depth };
        slot++;
        return pos[id].y;
      }
      const ys = kids.map(br => layout(br.childBusId, depth + 1));
      pos[id] = { x, y: ys.reduce((a, b) => a + b, 0) / ys.length, depth };
      return pos[id].y;
    })(rootId, 0);

    return { bus, outgoing, rootId, pos };
  }

  function render(svg, opts) {
    const { network: net, report, selection, showSc = true, onSelect } = opts;
    svg.innerHTML = '';
    svg.setAttribute('viewBox', `0 0 ${W} ${H}`);

    const { pos, rootId } = buildLayout(net);
    const statusMap = Object.fromEntries((report?.relays || []).map(r => [r.id, r.status]));
    const checkByRelay = {};
    for (const c of report?.checks || []) {
      (checkByRelay[c.upstreamId] ??= []).push(c);
      (checkByRelay[c.downstreamId] ??= []).push(c);
    }

    const root = el('g', {}, svg);
    const gWire = el('g', {}, root);
    const gShunt = el('g', {}, root);
    const gBus = el('g', {}, root);
    const gLabel = el('g', {}, root);
    const gChip = el('g', {}, root);
    const gRelay = el('g', {}, root);

    const isSel = (kind, id) => selection && selection.kind === kind && selection.id === id;
    function interactive(g, kind, id, title) {
      g.setAttribute('data-key', `${kind}:${id}`);
      g.classList.add('d-clickable');
      el('title', { text: title }, g);
      g.addEventListener('click', (ev) => { ev.stopPropagation(); onSelect?.({ kind, id }); });
      return g;
    }

    // ---------- 导线 + 透明命中区 ----------
    for (const br of net.branches) {
      const p = pos[br.parentBusId], c = pos[br.childBusId];
      if (!p || !c) continue;
      let x1 = p.x, y1 = p.y, x2 = c.x, y2 = c.y;
      if (br.parentBusId === 'B10' && br.kind !== 'Transformer') y1 = c.y; // 母排槽位引出
      el('line', { x1, y1, x2, y2, class: 'd-wire' }, gWire);
      const hit = el('line', { x1, y1, x2, y2, stroke: 'transparent', 'stroke-width': 18 }, gWire);
      hit.style.cursor = 'pointer';
      hit.addEventListener('click', (ev) => { ev.stopPropagation(); onSelect?.({ kind: 'branch', id: br.id }); });
    }

    // ---------- 接地通路（B10 母排底部向下） ----------
    const shunt = net.shunts[0];
    if (shunt && pos[shunt.busId]) {
      const bp = pos[shunt.busId];
      const g = el('g', {}, gShunt);
      const topY = bp.y + 300;
      el('line', { x1: bp.x, y1: bp.y + 250, x2: bp.x, y2: topY + 14, class: 'd-wire d-wire.zero' }, g);
      el('rect', { x: bp.x - 42, y: topY, width: 84, height: 26, class: 'd-shunt-box' }, g);
      txt(g, bp.x, topY + 17, '接地变', 'd-label', 'middle', { 'font-size': 11 });
      el('line', { x1: bp.x, y1: topY + 26, x2: bp.x, y2: topY + 44, class: 'd-wire d-wire.zero' }, g);
      el('rect', { x: bp.x - 22, y: topY + 44, width: 44, height: 13, fill: '#fff', stroke: '#5b6b82', 'stroke-width': 1.6, rx: 2 }, g);
      txt(g, bp.x, topY + 54, 'Rₙ', 'd-label-sub', 'middle');
      el('line', { x1: bp.x, y1: topY + 57, x2: bp.x, y2: topY + 70, class: 'd-ground' }, g);
      el('line', { x1: bp.x - 15, y1: topY + 70, x2: bp.x + 15, y2: topY + 70, class: 'd-ground', 'stroke-width': 2.4 }, g);
      el('line', { x1: bp.x - 10, y1: topY + 77, x2: bp.x + 10, y2: topY + 77, class: 'd-ground', 'stroke-width': 2.2 }, g);
      el('line', { x1: bp.x - 5, y1: topY + 84, x2: bp.x + 5, y2: topY + 84, class: 'd-ground', 'stroke-width': 2 }, g);
      txt(gLabel, bp.x + 52, topY + 10, 'G1 接地变 + 电阻', 'd-label', 'start');
      txt(gLabel, bp.x + 52, topY + 26, `Z0=${shunt.z0Ohm}Ω  3Rₙ=${3 * shunt.neutralResistorOhm}Ω`, 'd-label-sub', 'start');
      interactive(g, 'shunt', shunt.id, `${shunt.name}（点击编辑）`);
      if (isSel('shunt', shunt.id)) el('rect', { x: bp.x - 48, y: topY - 6, width: 250, height: 96, class: 'd-sel' }, g);
    }

    // ---------- 电源符号 ----------
    if (net.source && pos[net.source.busId]) {
      const bp = pos[net.source.busId];
      const g = el('g', {}, gShunt);
      const cx = bp.x - 38, cy = bp.y;
      el('circle', { cx, cy, r: 19, class: 'd-source-circle' }, g);
      el('path', { d: `M ${cx - 12} ${cy} q 6 -11 12 0 t 12 0`, class: 'd-source-wave' }, g);
      el('line', { x1: cx + 19, y1: cy, x2: bp.x - 6, y2: cy, class: 'd-wire' }, g);
      txt(gLabel, bp.x, cy - 52, '系统电源 110kV', 'd-label');
      txt(gLabel, bp.x, cy - 37, `Ssc ${net.source.sscMaxMva}/${net.source.sscMinMva} MVA`, 'd-label-sub');
      interactive(g, 'source', net.source.busId, '系统等值电源（点击编辑短路容量）');
      if (isSel('source', net.source.busId)) el('circle', { cx, cy, r: 25, class: 'd-sel' }, g);
    }

    // ---------- 母线排 / 节点 ----------
    const BAR_BUSES = new Set(['B10', 'B04', 'B042', 'B043']);
    for (const b of net.buses) {
      const p = pos[b.id];
      if (!p) continue;
      const g = el('g', {}, gBus);
      if (b.id === 'B10') {
        el('line', { x1: p.x, y1: Y_TOP - 40, x2: p.x, y2: Y_TOP + 2 * PITCH + 40, class: 'd-busbar' }, g);
      } else if (BAR_BUSES.has(b.id)) {
        el('line', { x1: p.x, y1: p.y - 17, x2: p.x, y2: p.y + 17, class: 'd-busbar' }, g);
      } else {
        el('circle', { cx: p.x, cy: p.y, r: 6, class: 'd-node' }, g);
      }
      interactive(g, 'bus', b.id, `${b.name}（${b.voltageKv}kV）— 点击编辑`);
      if (isSel('bus', b.id)) {
        if (b.id === 'B10') el('rect', { x: p.x - 12, y: Y_TOP - 46, width: 24, height: 2 * PITCH + 92, class: 'd-sel' }, g);
        else el('circle', { cx: p.x, cy: p.y, r: 22, class: 'd-sel' }, g);
      }
    }

    // ---------- 支路符号 + 短标签 ----------
    for (const br of net.branches) {
      const p = pos[br.parentBusId], c = pos[br.childBusId];
      if (!p || !c) continue;
      let x1 = p.x, y1 = p.y, x2 = c.x, y2 = c.y;
      if (br.parentBusId === 'B10' && br.kind !== 'Transformer') y1 = c.y;
      const mx = (x1 + x2) / 2, my = y1;

      if (br.kind === 'Transformer') {
        const g = el('g', {}, gBus);
        el('circle', { cx: mx - 13, cy: my, r: 15, class: 'd-tr-circle' }, g);
        el('circle', { cx: mx + 13, cy: my, r: 15, class: 'd-tr-circle' }, g);
        txt(gLabel, mx, my - 30, shortLabel(br), 'd-label');
        interactive(g, 'branch', br.id,
          `${br.name}（变压器）\n容量 ${br.snMva}MVA，Uk=${br.ukPercent}%，${br.vectorGroup}，Z0/Z1=${br.z0Ratio} — 点击编辑参数`);
        if (isSel('branch', br.id)) el('rect', { x: mx - 34, y: my - 22, width: 68, height: 44, class: 'd-sel' }, g);
      } else {
        txt(gLabel, mx, my - 12, shortLabel(br), 'd-label');
        // 透明选中热区（覆盖整段）
        const g = el('g', {}, gBus);
        el('rect', { x: Math.min(x1, x2) - 10, y: my - 20, width: Math.abs(x2 - x1) + 20, height: 40, class: 'd-hit' }, g);
        interactive(g, 'branch', br.id,
          `${br.name}（${br.kind === 'Cable' ? '电缆' : '线路'}）\n长度 ${br.lengthKm}km；R1/X1=${br.r1OhmPerKm}/${br.x1OhmPerKm} Ω/km；R0/X0=${br.r0OhmPerKm}/${br.x0OhmPerKm} Ω/km — 点击编辑`);
        if (isSel('branch', br.id)) el('line', { x1, y1, x2, y2, class: 'd-sel' }, g);
      }

      // ---------- 继电器断路器（最上层） ----------
      const relay = net.relays.find(r => r.branchId === br.id && r.enabled !== false);
      if (relay) {
        const frac = relay.ctSide === 'Child' ? 0.82 : 0.17;
        const rx = x1 + (x2 - x1) * frac;
        const ry = y1 + (y2 - y1) * frac;
        const st = statusMap[relay.id] || 'ok';
        const rg = el('g', {}, gRelay);
        el('rect', { x: rx - 8, y: ry - 8, width: 16, height: 16, class: `d-breaker st-${st}` }, rg);
        const pillW = 34, pillH = 16, py = ry - 20;
        el('rect', { x: rx - pillW / 2, y: py - pillH / 2, width: pillW, height: pillH, rx: 8,
          fill: st === 'fail' ? '#fdecee' : st === 'warn' ? '#fdf3e0' : '#e8f1ff',
          stroke: st === 'fail' ? '#d1242f' : st === 'warn' ? '#9a6700' : '#1f6feb', 'stroke-width': 1.6 }, rg);
        txt(rg, rx, py + 4, relay.id, 'd-relay-pill', 'middle', {
          fill: st === 'fail' ? '#d1242f' : st === 'warn' ? '#9a6700' : '#1f6feb' });
        const cs = checkByRelay[relay.id] || [];
        const failTxt = cs.filter(c => c.verdict === 'FAIL').map(c => `${c.id} 配合失败`).join('；');
        const rep = report?.relays?.find(x => x.id === relay.id);
        interactive(rg, 'relay', relay.id,
          `${relay.id} ${relay.name}\n${relay.levelTag}\n曲线 ${rep?.curveName || relay.curveType}，TMS=${rep?.tms ?? relay.tmsOverride ?? '自动'}，Ip=${rep?.ipA ?? relay.ipOverrideA ?? '自动'}A\n` +
          (failTxt ? `⚠ ${failTxt}` : '配合/灵敏度校核见标签页') + '\n点击整定/编辑');
        if (isSel('relay', relay.id)) el('rect', { x: rx - 23, y: ry - 30, width: 46, height: 42, class: 'd-sel' }, rg);
      }
    }

    // ---------- 负荷符号 ----------
    for (const ld of net.loads) {
      const bp = pos[ld.busId];
      if (!bp) continue;
      const g = el('g', {}, gBus);
      if (ld.busId === 'B04') {
        const lx = bp.x + 26;
        el('path', { d: `M ${bp.x} ${bp.y + 18} L ${lx} ${bp.y + 18} L ${lx} ${bp.y + 44}`, class: 'd-wire' }, g);
        el('path', { d: `M ${lx - 11} ${bp.y + 44} L ${lx + 11} ${bp.y + 44} L ${lx} ${bp.y + 66} Z`, class: 'd-load' }, g);
        txt(gLabel, lx + 14, bp.y + 50, `${ld.id} ${ld.name}`, 'd-label', 'start');
        txt(gLabel, lx + 14, bp.y + 66, `${ld.pkw}kW  cosφ=${ld.cosphi}${ld.hasMotor ? ' 含电动机' : ''}`, 'd-label-sub', 'start');
        interactive(g, 'load', ld.id, `${ld.name}：${ld.pkw}kW，cosφ=${ld.cosphi} — 点击编辑`);
        if (isSel('load', ld.id)) el('circle', { cx: lx, cy: bp.y + 55, r: 26, class: 'd-sel' }, g);
      } else {
        const lx = bp.x + 42;
        el('line', { x1: bp.x + 6, y1: bp.y, x2: lx, y2: bp.y, class: 'd-wire' }, g);
        el('path', { d: `M ${lx} ${bp.y - 12} L ${lx} ${bp.y + 12} L ${lx + 22} ${bp.y} Z`, class: 'd-load' }, g);
        txt(gLabel, lx + 28, bp.y - 3, `${ld.id} ${ld.name}`, 'd-label', 'start');
        txt(gLabel, lx + 28, bp.y + 13, `${ld.pkw}kW  cosφ=${ld.cosphi}`, 'd-label-sub', 'start');
        interactive(g, 'load', ld.id, `${ld.name}：${ld.pkw}kW，cosφ=${ld.cosphi} — 点击编辑`);
        if (isSel('load', ld.id)) el('circle', { cx: lx + 8, cy: bp.y, r: 26, class: 'd-sel' }, g);
      }
    }

    // ---------- 母线名称 + 短路电流标注 ----------
    for (const b of net.buses) {
      const p = pos[b.id];
      if (!p) continue;
      if (b.id !== 'B10') txt(gLabel, p.x, p.y + 15, b.name, 'd-label-sub');
      else txt(gLabel, p.x - 14, Y_TOP - 52, b.name, 'd-label', 'end');

      if (!showSc) continue;
      const sc = report?.buses?.find(x => x.id === b.id);
      if (!sc) continue;

      let cx = p.x, cy = p.y + 46;
      if (b.id === 'B04') cy = p.y - 62;
      if (b.id === 'B10') { cx = p.x + 150; cy = p.y - 130; }
      const chip = el('g', { class: 'd-sc-chip' }, gChip);
      const hot = sc.i3MaxKa >= 20;
      if (b.id === 'B10') {
        el('line', { x1: cx - 64, y1: cy, x2: p.x + 8, y2: cy, stroke: '#c6d2e2', 'stroke-width': 1.5, 'stroke-dasharray': '4 3' }, chip);
      }
      el('rect', { x: cx - 64, y: cy - 15, width: 128, height: 30, rx: 6, class: `d-sc-chip-bg${hot ? ' hot' : ''}` }, chip);
      txt(chip, cx, cy - 3, `I₃max ${sc.i3MaxKa.toFixed(1)} kA`, 'd-sc-chip', 'middle', { 'font-weight': 700 });
      txt(chip, cx, cy + 11, `I₁gmax ${sc.i1MaxKa.toFixed(2)} kA`, 'd-sc-chip', 'middle');
      el('title', { text:
        `${b.name}\n三相 max/min: ${sc.i3MaxKa} / ${sc.i3MinKa} kA\n单相接地 max/min: ${sc.i1MaxKa} / ${sc.i1MinKa} kA\nZ1Σ=${sc.z1Pu}pu Z0Σ=${sc.z0PuMax}pu` }, chip);
      chip.addEventListener('click', (ev) => { ev.stopPropagation(); onSelect?.({ kind: 'bus', id: b.id }); });
      chip.style.cursor = 'pointer';
    }

    // 点击空白取消选择（属性处理器每次渲染替换，避免监听器累积）
    svg.onclick = () => onSelect?.({ kind: 'none', id: null });
  }

  return { render, W, H, WIDTH: W, HEIGHT: H };
})();
