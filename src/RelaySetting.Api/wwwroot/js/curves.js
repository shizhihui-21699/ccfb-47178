/* curves.js — IEC 60255 反时限曲线数学（与 C# CurveMath 完全一致）+ 配合曲线 SVG 图 */
(function (global) {
  'use strict';

  const CURVE_CONST = {
    StandardInverse:     { a: 0.14,  alpha: 0.02, label: '标准反时限 SI' },
    VeryInverse:         { a: 13.5, alpha: 1.0,  label: '非常反时限 VI' },
    ExtremelyInverse:    { a: 80.0,  alpha: 2.0,  label: '极度反时限 EI' },
    LongTimeInverse:      { a: 120.0, alpha: 1.0, label: '长时反时限 LTI' },
    DefiniteTime:        { a: 1.0,   alpha: 0.0,  label: '定时限 DT' }
  };

  function tripSeconds(curve, tms, currentA, pickupA) {
    if (!(pickupA > 0)) return Infinity;
    if (curve === 'DefiniteTime') return Math.max(0, tms || 0);
    const c = CURVE_CONST[curve] || CURVE_CONST.StandardInverse;
    const r = currentA / pickupA;
    if (r <= 1.000001) return Infinity;
    const denom = Math.pow(r, c.alpha) - 1;
    if (denom <= 1e-12) return Infinity;
    return (tms || 0) * c.a / denom;
  }

  const PALETTE = ['#0f4c81', '#c8102e', '#1a7f4b', '#b36b00', '#7b3fb2', '#0e8a8d', '#d6458b'];
  const THERMAL_COLOR = '#d9480f';

  function el(name, attrs, parent) {
    const n = document.createElementNS('http://www.w3.org/2000/svg', name);
    for (const k in attrs) {
      if (attrs[k] !== undefined && attrs[k] !== null) n.setAttribute(k, attrs[k]);
    }
    if (parent) parent.appendChild(n);
    return n;
  }

  function fmt(v, d = 2) {
    if (!isFinite(v)) return '∞';
    return v.toFixed(d);
  }

  /**
   * 渲染某条配合链的曲线协调图。
   * @param {SVGElement} svg
   * @param {HTMLElement} legendEl
   * @param {object} network  当前网络（含 relays / lines / transformers）
   * @param {object} result  /api/calculate 结果
   * @param {string} chainId
   */
  function renderChart(svg, legendEl, network, result, chainId) {
    svg.innerHTML = '';
    legendEl.innerHTML = '';
    const chain = network.chains.find(c => c.id === chainId);
    if (!chain) return;
    const relays = chain.relayIds
      .map(id => network.relays.find(r => r.id === id))
      .filter(Boolean);
    const rrById = new Map((result.relayResults || []).map(r => [r.relayId, r]));
    const pairs = (result.pairs || []).filter(p => p.chainId === chainId);

    const W = 940, H = 560, M = { l: 74, r: 26, t: 18, b: 60 };
    const pw = W - M.l - M.r, ph = H - M.t - M.b;

    // ---- 坐标范围 ----
    let xMin = Infinity, xMax = 0, yMin = 0.05, yMax = 6;
    relays.forEach(r => {
      xMin = Math.min(xMin, r.pickupA * 1.02);
      xMax = Math.max(xMax, r.pickupA * 60);
    });
    pairs.forEach(p => {
      xMin = Math.min(xMin, Math.min(p.iCoopUpA, p.iCoopDownA) * 0.9);
      xMax = Math.max(xMax, Math.max(p.iCoopUpA, p.iCoopDownA) * 1.1);
      yMax = Math.max(yMax, Math.max(p.tUpS, p.tDownS) * 1.6);
    });
    // 热稳定曲线电流范围用到各继电器安装处最大短路
    relays.forEach(r => {
      const rr = rrById.get(r.id);
      const f = (result.faults || []).find(f => f.nodeId === r.nodeId);
      if (f) xMax = Math.max(xMax, f.i3phMaxKa * 1000 * 1.1);
    });
    xMin = Math.max(10, xMin / 1.2);
    xMax = Math.min(200000, xMax * 1.15);
    yMax = Math.min(20, yMax);

    const lx0 = Math.log10(xMin), lx1 = Math.log10(xMax);
    const ly0 = Math.log10(yMin), ly1 = Math.log10(yMax);
    const X = v => M.l + (Math.log10(v) - lx0) / (lx1 - lx0) * pw;
    const Y = v => M.t + (ly1 - Math.log10(Math.max(v, 1e-6))) / (ly1 - ly0) * ph;

    // ---- 定义裁剪 ----
    const defs = el('defs', {}, svg);
    const clip = el('clipPath', { id: 'chartClip' }, defs);
    el('rect', { x: M.l, y: M.t, width: pw, height: ph }, clip);

    // 背景
    el('rect', { x: M.l, y: M.t, width: pw, height: ph, fill: '#fcfdff', stroke: '#d7dde5' }, svg);

    // ---- 网格 + 刻度 ----
    function decadeTicks(lo, hi) {
      const ticks = [];
      const d0 = Math.floor(lo), d1 = Math.ceil(hi);
      for (let d = d0; d <= d1; d++) {
        for (let m = 1; m <= 9; m++) {
          const v = Math.pow(10, d) * m;
          if (v >= 10 ** lo * 0.999 && v <= 10 ** hi * 1.001) ticks.push(v);
        }
      }
      return ticks;
    }
    const xTicks = decadeTicks(lx0, lx1);
    xTicks.forEach(v => {
      const major = Math.abs(v / Math.pow(10, Math.floor(Math.log10(v))) - 1) < 1e-6;
      el('line', { x1: X(v), y1: M.t, x2: X(v), y2: M.t + ph, stroke: major ? '#d7dde5' : '#eef2f6', 'stroke-width': 1 }, svg);
      if (major || v === xTicks[0] || v === xTicks[xTicks.length - 1]) {
        const t = el('text', { x: X(v), y: M.t + ph + 18, 'text-anchor': 'middle', class: 'dg-label-small' }, svg);
        t.textContent = v >= 1000 ? (v / 1000) + 'k' : String(Math.round(v));
      }
    });
    const yTicks = decadeTicks(ly0, ly1).filter(v => v >= yMin * 0.999 && v <= yMax * 1.001);
    yTicks.forEach(v => {
      const major = Math.abs(v / Math.pow(10, Math.floor(Math.log10(v))) - 1) < 1e-6;
      el('line', { x1: M.l, y1: Y(v), x2: M.l + pw, y2: Y(v), stroke: major ? '#d7dde5' : '#eef2f6' }, svg);
      if (major) {
        const t = el('text', { x: M.l - 8, y: Y(v) + 4, 'text-anchor': 'end', class: 'dg-label-small' }, svg);
        t.textContent = v < 1 ? v.toFixed(2) : String(v);
      }
    });

    // 坐标轴标题
    const xt = el('text', { x: M.l + pw / 2, y: H - 14, 'text-anchor': 'middle', class: 'dg-label' }, svg);
    xt.textContent = '故障电流 I / A（折算到各继电器安装电压侧，对数坐标）';
    const yt = el('text', { x: 20, y: M.t + ph / 2, 'text-anchor': 'middle', class: 'dg-label', transform: `rotate(-90 20 ${M.t + ph / 2})` }, svg);
    yt.textContent = '继电器动作时间 t / s（对数坐标）';

    const plotG = el('g', { 'clip-path': 'url(#chartClip)' }, svg);

    // ---- 热稳定允许时间曲线 t_th = I²t_thermal / I² ----
    relays.forEach((r, idx) => {
      const branch = network.lines.find(l => l.id === r.protectedBranchId)
        || network.transformers.find(t => t.id === r.protectedBranchId);
      if (!branch || !(branch.thermalIka > 0) || !(branch.thermalTimeS > 0)) return;
      const i2t = branch.thermalIka * branch.thermalIka * branch.thermalTimeS; // kA²·s
      let d = '';
      const N = 160;
      for (let i = 0; i <= N; i++) {
        const I = 10 ** (lx0 + (lx1 - lx0) * i / N); // A
        const tAllow = i2t / (I / 1000) ** 2;
        if (!isFinite(tAllow)) continue;
        const px = X(I), py = Y(Math.min(yMax * 1.2, Math.max(yMin * 0.8, tAllow)));
        d += (i === 0 ? 'M' : 'L') + px.toFixed(1) + ',' + py.toFixed(1) + ' ';
      }
      const p = el('path', { d, fill: 'none', stroke: THERMAL_COLOR, 'stroke-width': 1.8, 'stroke-dasharray': '7 4', opacity: 0.85 }, plotG);
      const tt = el('title', {}, p);
      tt.textContent = `${r.name} 被保护设备热稳定允许时间 I²t=${i2t.toFixed(1)} kA²·s（${branch.thermalIka}kA/${branch.thermalTimeS}s）`;
      // 热稳定曲线图例（仅一次）
      if (idx === 0 || !legendEl.querySelector('[data-thermal]')) {
        const lg = document.createElement('span');
        lg.className = 'lg'; lg.setAttribute('data-thermal', '1');
        lg.innerHTML = `<i style="background:repeating-linear-gradient(90deg,${THERMAL_COLOR} 0 6px,transparent 6px 10px);height:3px"></i>设备热稳定允许时间 I²t`;
        legendEl.appendChild(lg);
      }
    });

    // ---- 各继电器反时限曲线 ----
    relays.forEach((r, idx) => {
      const color = PALETTE[idx % PALETTE.length];
      let d = '';
      const N = 200;
      for (let i = 0; i <= N; i++) {
        const mult = 1.02 * Math.pow(60, i / N); // 倍数 1.02 → 61.2
        const I = r.pickupA * mult;
        if (I < xMin || I > xMax * 1.05) continue;
        const t = tripSeconds(r.curve, r.tms || 0.05, I, r.pickupA);
        if (!isFinite(t) || t < yMin * 0.7 || t > yMax * 1.5) continue;
        const px = X(I), py = Y(Math.min(yMax * 1.3, Math.max(yMin * 0.7, t)));
        d += (d === '' ? 'M' : 'L') + px.toFixed(1) + ',' + py.toFixed(1) + ' ';
      }
      const path = el('path', { d, fill: 'none', stroke: color, 'stroke-width': 2.8, 'stroke-linejoin': 'round' }, plotG);
      const c = CURVE_CONST[r.curve] || CURVE_CONST.StandardInverse;
      const title = el('title', {}, path);
      title.textContent = `${r.name}｜${c.label}｜Ip=${r.pickupA}A｜TMS=${r.tms}（${r.level}）`;

      const lg = document.createElement('span');
      lg.className = 'lg';
      lg.innerHTML = `<i style="background:${color}"></i>${r.id} ${r.name.replace(/^[A-Za-z0-9]+ /, '')} · ${c.label.replace(/ .*/, '')} Ip=${r.pickupA}A TMS=${r.tms}`;
      legendEl.appendChild(lg);
    });

    // ---- 配合点标记 ----
    pairs.forEach(p => {
      const upIdx = relays.findIndex(r => r.id === p.upstreamId);
      const dnIdx = relays.findIndex(r => r.id === p.downstreamId);
      const upColor = PALETTE[Math.max(0, upIdx) % PALETTE.length];
      const dnColor = PALETTE[Math.max(0, dnIdx) % PALETTE.length];
      if (isFinite(p.tDownS) && p.iCoopDownA > 0) {
        const c = el('circle', { cx: X(p.iCoopDownA), cy: Y(p.tDownS), r: 5, fill: '#fff', stroke: dnColor, 'stroke-width': 2.4 }, svg);
        const t = el('title', {}, c);
        t.textContent = `下级 ${p.downstreamName}：I=${p.iCoopDownA.toFixed(0)}A，t=${p.tDownS.toFixed(2)}s（配合点 ${p.pointName}）`;
      }
      if (isFinite(p.tUpS) && p.iCoopUpA > 0) {
        const c = el('circle', { cx: X(p.iCoopUpA), cy: Y(p.tUpS), r: 5, fill: upColor, stroke: '#fff', 'stroke-width': 1.6 }, svg);
        const t = el('title', {}, c);
        t.textContent = `上级 ${p.upstreamName}：I=${p.iCoopUpA.toFixed(0)}A，t=${p.tUpS.toFixed(2)}s，裕度 ${p.marginS.toFixed(2)}s（要求 Δt=${p.requiredIntervalS.toFixed(2)}s）`;
      }
      // 级差标注：在上级点旁写 Δ 裕度
      if (isFinite(p.tUpS) && isFinite(p.tDownS)) {
        const tx = X(p.iCoopUpA), ty = Y(p.tUpS);
        const txt = el('text', { x: tx + 8, y: ty - 8, class: 'dg-label-small', fill: p.pass && !p.blocked ? '#1a7f4b' : '#c8102e', 'font-weight': 700 }, svg);
        txt.textContent = `Δ=${p.marginS >= 0 ? '+' : ''}${p.marginS.toFixed(2)}s`;
      }
    });

    // 边框置顶
    el('rect', { x: M.l, y: M.t, width: pw, height: ph, fill: 'none', stroke: '#b8c2cd', 'stroke-width': 1.2 }, svg);
  }

  global.CurveLib = { CURVE_CONST, tripSeconds, renderChart, PALETTE };
})(window);
