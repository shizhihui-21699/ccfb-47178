/* diagram.js — 原生 SVG 辐射状单线图渲染 + 选中/链高亮/缩放平移 */
(function (global) {
  'use strict';
  const NS = 'http://www.w3.org/2000/svg';
  const BASE_W = 1360, BASE_H = 1140;

  // 拥挤枢纽上的继电器徽标偏移（相对标记点，px）；竖直支路的徽标统一放右侧，避开节点故障标注
  const BADGE_DX = { R01: 0, R02: 0, R03: 20, R04: 26, R05: 22, R06: 0, R07: 24, R08: 22,
                     R09: -30, R10: 0, R11: 24, R12: 22, R13: 0, R14: 24, R15: 22 };
  const BADGE_DY = { R01: -20, R02: 24, R03: 0, R04: -4, R05: 0, R06: -20, R07: -8, R08: 0,
                     R09: 0, R10: -19, R11: -4, R12: 0, R13: 28, R14: -4, R15: 0 };
  // 节点故障电流标注位置覆盖（相对节点中心）
  const FAULT_DX = { N2: 0, N3: -96, N10: 96 };
  const FAULT_DY = { N2: -34, N3: 40, N10: 40 };

  let svgEl = null, rootG = null;
  let cb = null; // onSelect({kind,id})
  const view = { x: 0, y: 0, w: BASE_W, h: BASE_H };
  let drag = null;

  function svgEl_(tag, attrs, parent) {
    const n = document.createElementNS(NS, tag);
    for (const k in attrs) {
      const v = attrs[k];
      if (v !== undefined && v !== null) n.setAttribute(k, v);
    }
    if (parent) parent.appendChild(n);
    return n;
  }
  function text(parent, x, y, content, cls, attrs) {
    const t = svgEl_('text', Object.assign({ x, y, class: cls }, attrs || {}), parent);
    t.textContent = content;
    return t;
  }

  function nodeById(net, id) { return net.nodes.find(n => n.id === id); }
  function branchById(net, id) {
    return net.lines.find(l => l.id === id) || net.transformers.find(t => t.id === id);
  }

  function busLength(n, degree) {
    if (n.id === 'N2') return 300;
    if (n.busDir === 'v') return Math.min(110, 56 + degree * 16);
    return n.id === 'N5' || n.id === 'N8' || n.id === 'N12' || n.id === 'N15' ? 84 : 64;
  }

  /** 母线端点的接入点（把对端投影/钳制到母排上）。 */
  function attachPoint(n, other) {
    const len = busLength(n, 0);
    if (n.busDir === 'v') {
      const half = len / 2 - 4;
      return { x: n.x, y: Math.max(n.y - half, Math.min(n.y + half, other.y)) };
    }
    const half = len / 2 - 4;
    return { x: Math.max(n.x - half, Math.min(n.x + half, other.x)), y: n.y };
  }

  /** 支路折线路由（From→To），返回点序列与累计长度。 */
  function routePoints(net, b) {
    const a = nodeById(net, b.fromNodeId), c = nodeById(net, b.toNodeId);
    if (!a || !c) return [{ x: 0, y: 0 }, { x: 1, y: 1 }];
    const p0 = attachPoint(a, c);
    const p2 = attachPoint(c, a);
    const pts = [p0];
    if (Math.abs(p0.x - p2.x) < 1 || Math.abs(p0.y - p2.y) < 1) {
      pts.push(p2);
    } else if (Math.abs(p2.y - p0.y) >= Math.abs(p2.x - p0.x)) {
      pts.push({ x: p0.x, y: p2.y });
      pts.push(p2);
    } else {
      pts.push({ x: p2.x, y: p0.y });
      pts.push(p2);
    }
    return pts;
  }

  function pointAtDistance(pts, dist) {
    let remain = dist;
    for (let i = 0; i < pts.length - 1; i++) {
      const a = pts[i], b = pts[i + 1];
      const seg = Math.hypot(b.x - a.x, b.y - a.y);
      if (remain <= seg || i === pts.length - 2) {
        const t = seg === 0 ? 0 : Math.min(1, remain / seg);
        return { x: a.x + (b.x - a.x) * t, y: a.y + (b.y - a.y) * t, angle: Math.atan2(b.y - a.y, b.x - a.x) * 180 / Math.PI };
      }
      remain -= seg;
    }
    return Object.assign({ angle: 0 }, pts[pts.length - 1]);
  }
  function totalLength(pts) {
    let L = 0;
    for (let i = 0; i < pts.length - 1; i++) L += Math.hypot(pts[i + 1].x - pts[i].x, pts[i + 1].y - pts[i].y);
    return L;
  }

  function applyView() { svgEl.setAttribute('viewBox', `${view.x} ${view.y} ${view.w} ${view.h}`); }

  function zoomAt(factor, cx, cy) {
    const nx = cx === undefined ? view.x + view.w / 2 : cx;
    const ny = cy === undefined ? view.y + view.h / 2 : cy;
    const nw = Math.max(420, Math.min(BASE_W * 1.6, view.w / factor));
    const nh = nw * BASE_H / BASE_W;
    // 保持光标下的点不动
    const kx = (nx - view.x) / view.w, ky = (ny - view.y) / view.h;
    view.w = nw; view.h = nh;
    view.x = nx - kx * nw; view.y = ny - ky * nh;
    applyView();
  }
  function fit() { view.x = 0; view.y = 0; view.w = BASE_W; view.h = BASE_H; applyView(); }

  function init(svg, onSelect) {
    svgEl = svg; cb = onSelect;
    svg.addEventListener('click', e => {
      const hit = e.target.closest('[data-sel]');
      if (hit && cb) cb({ kind: hit.getAttribute('data-kind'), id: hit.getAttribute('data-sel') });
    });
    svg.addEventListener('pointerdown', e => {
      if (e.target.closest('[data-sel]')) return;
      drag = { x: e.clientX, y: e.clientY, vx: view.x, vy: view.y, moved: false };
      svg.classList.add('dragging');
      svg.setPointerCapture(e.pointerId);
    });
    svg.addEventListener('pointermove', e => {
      if (!drag) return;
      const rect = svg.getBoundingClientRect();
      const sx = view.w / rect.width, sy = view.h / rect.height;
      const dx = (e.clientX - drag.x) * sx, dy = (e.clientY - drag.y) * sy;
      if (Math.abs(e.clientX - drag.x) + Math.abs(e.clientY - drag.y) > 4) drag.moved = true;
      view.x = drag.vx - dx; view.y = drag.vy - dy;
      applyView();
    });
    const endDrag = () => { drag = null; svg.classList.remove('dragging'); };
    svg.addEventListener('pointerup', endDrag);
    svg.addEventListener('pointercancel', endDrag);
    svg.addEventListener('wheel', e => {
      e.preventDefault();
      const rect = svg.getBoundingClientRect();
      const cx = view.x + (e.clientX - rect.left) / rect.width * view.w;
      const cy = view.y + (e.clientY - rect.top) / rect.height * view.h;
      zoomAt(e.deltaY < 0 ? 1.12 : 1 / 1.12, cx, cy);
    }, { passive: false });
  }

  function render(network, result, ui) {
    const selected = ui.selected || null;
    const chainId = ui.chainId || null;
    const chain = chainId ? network.chains.find(c => c.id === chainId) : null;
    const chainRelayIds = new Set(chain ? chain.relayIds : []);
    const chainBranchIds = new Set();
    chain ? chain.relayIds.forEach(rid => {
      const r = network.relays.find(x => x.id === rid);
      if (r) chainBranchIds.add(r.protectedBranchId);
    }) : null;

    const errorRelay = new Set((result.issues || []).filter(i => i.severity === 'error' && i.relayId).map(i => i.relayId));
    const warnRelay = new Set((result.issues || []).filter(i => i.severity === 'warning' && i.relayId).map(i => i.relayId));
    const faults = new Map((result.faults || []).map(f => [f.nodeId, f]));
    const rr = new Map((result.relayResults || []).map(r => [r.relayId, r]));

    svgEl.innerHTML = '';
    rootG = svgEl_('g', { id: 'dg-root' }, svgEl);
    const gEdges = svgEl_('g', {}, rootG);
    const gSym = svgEl_('g', {}, rootG);
    const gBus = svgEl_('g', {}, rootG);
    const gLab = svgEl_('g', {}, rootG); // 文字层先建，继电器徽标最后绘制以压在文字之上
    const gMark = svgEl_('g', {}, rootG);

    const dimFor = (inChain) => chain && !inChain ? 'dg-dim' : '';
    const hlFor = (inChain) => chain && inChain ? 'dg-edge-hl' : '';

    // ---------- 1) 支路连线 ----------
    const edgeGeo = new Map(); // branchId -> pts
    network.lines.forEach(l => {
      const pts = routePoints(network, l);
      edgeGeo.set(l.id, pts);
      const d = pts.map((p, i) => (i ? 'L' : 'M') + p.x.toFixed(1) + ',' + p.y.toFixed(1)).join(' ');
      const cls = ['dg-edge', l.lineType === '电缆' || l.lineType === '母线槽' ? 'cable' : 'overhead',
        dimFor(chainBranchIds.has(l.id)), hlFor(chainBranchIds.has(l.id))].join(' ');
      const path = svgEl_('path', { d, class: cls, 'data-kind': 'line', 'data-sel': l.id }, gEdges);
      const t = svgEl_('title', {}, path);
      t.textContent = `${l.name}｜${l.lengthKm}km｜热稳 ${l.thermalIka}kA/${l.thermalTimeS}s`;
    });
    network.transformers.forEach(t => {
      const pts = routePoints(network, t);
      edgeGeo.set(t.id, pts);
      const d = pts.map((p, i) => (i ? 'L' : 'M') + p.x.toFixed(1) + ',' + p.y.toFixed(1)).join(' ');
      const path = svgEl_('path', { d, class: 'dg-edge ' + dimFor(chainBranchIds.has(t.id)) + ' ' + hlFor(chainBranchIds.has(t.id)),
        'data-kind': 'transformer', 'data-sel': t.id }, gEdges);
      const tt = svgEl_('title', {}, path);
      tt.textContent = `${t.name}｜${t.vectorGroup}｜Uk=${t.ukPercent}%`;
    });

    // ---------- 2) 变压器符号（双圆）+ 线路名称标签 ----------
    network.transformers.forEach(t => {
      const pts = edgeGeo.get(t.id);
      const mid = pointAtDistance(pts, totalLength(pts) / 2);
      const rad = 14;
      const ux = Math.cos(mid.angle * Math.PI / 180), uy = Math.sin(mid.angle * Math.PI / 180);
      const g = svgEl_('g', { class: 'dg-clickable ' + dimFor(chainBranchIds.has(t.id)), 'data-kind': 'transformer', 'data-sel': t.id }, gSym);
      if (selected && selected.kind === 'transformer' && selected.id === t.id)
        svgEl_('circle', { cx: mid.x, cy: mid.y, r: 30, class: 'dg-select' }, g);
      const c1 = svgEl_('circle', { cx: mid.x - ux * 9, cy: mid.y - uy * 9, r: rad, class: 'dg-sym' + (selected?.id === t.id && selected.kind === 'transformer' ? ' dg-sym-hl' : '') }, g);
      const c2 = svgEl_('circle', { cx: mid.x + ux * 9, cy: mid.y + uy * 9, r: rad, class: 'dg-sym' }, g);
      const ti = svgEl_('title', {}, c1); ti.textContent = t.name;
      text(gLab, mid.x, mid.y - 26, `${t.id} ${t.snMva >= 1 ? t.snMva * 1000 : t.snMva}kVA`, 'dg-label', { 'text-anchor': 'middle' });
      text(gLab, mid.x, mid.y + 34, `${t.vectorGroup} Uk${t.ukPercent}%`, 'dg-label-small', { 'text-anchor': 'middle' });
    });

    // 线路标签（取线段中点，避开变压器）
    network.lines.forEach(l => {
      const pts = edgeGeo.get(l.id);
      const mid = pointAtDistance(pts, totalLength(pts) / 2);
      const first = l.name.split(' ')[0];
      const prefix = first.includes('低压') ? '' : first + ' ';
      const short = prefix + l.lineType + ' ' + l.lengthKm + 'km';
      const t = text(gLab, mid.x, mid.y - 8, short, 'dg-label-small', {
        'text-anchor': 'middle',
        style: HALO
      });
      if (chain && !chainBranchIds.has(l.id)) t.setAttribute('opacity', '0.35');
    });

    // ---------- 3) 母线 ----------
    network.nodes.forEach(n => {
      const degree = network.lines.filter(l => l.fromNodeId === n.id || l.toNodeId === n.id).length
        + network.transformers.filter(t => t.fromNodeId === n.id || t.toNodeId === n.id).length;
      const len = busLength(n, degree);
      const isMain = n.id === 'N2';
      const cls = 'dg-bus' + (isMain ? ' dg-bus-main' : '');
      const g = svgEl_('g', { class: dimFor(chain && !nodeInChain(n, chainRelayIds, network)) }, gBus);
      if (n.isSource) {
        svgEl_('circle', { cx: n.x, cy: n.y, r: 24, class: 'dg-source dg-clickable', 'data-kind': 'node', 'data-sel': n.id }, g);
        const st = text(g, n.x, n.y + 1, '~', 'dg-source-text');
        text(gLab, n.x, n.y - 34, n.name, 'dg-label', { 'text-anchor': 'middle' });
        const f = faults.get(n.id);
        if (f) text(gLab, n.x, n.y + 44, `I3max ${f.i3phMaxKa.toFixed(1)}kA`, 'dg-fault', { 'text-anchor': 'middle', style: HALO });
        return;
      }
      if (n.busDir === 'v') {
        svgEl_('line', { x1: n.x, y1: n.y - len / 2, x2: n.x, y2: n.y + len / 2, class: cls,
          'data-kind': 'node', 'data-sel': n.id }, g);
      } else {
        svgEl_('line', { x1: n.x - len / 2, y1: n.y, x2: n.x + len / 2, y2: n.y, class: cls,
          'data-kind': 'node', 'data-sel': n.id }, g);
      }
      if (selected && selected.kind === 'node' && selected.id === n.id)
        svgEl_('rect', { x: n.busDir === 'v' ? n.x - 12 : n.x - len / 2 - 6, y: n.busDir === 'v' ? n.y - len / 2 - 6 : n.y - 12,
          width: n.busDir === 'v' ? 24 : len + 12, height: n.busDir === 'v' ? len + 12 : 24, rx: 6, class: 'dg-select' }, g);

      // 名称
      const nameY = n.busDir === 'v' ? n.y - len / 2 - 10 : n.y - 14;
      text(gLab, n.x, nameY, n.name, 'dg-label', { 'text-anchor': 'middle', style: HALO });
      // 短路电流标注（末端负荷母线不重复标注，避免与负荷符号拥挤；数值见短路电流表）
      const f = faults.get(n.id);
      const hostsLoad = network.loads.some(ld => ld.nodeId === n.id);
      if (f && !hostsLoad) {
        const dx = FAULT_DX[n.id] || 0, dy = FAULT_DY[n.id] ?? 24;
        const s = n.voltageKv <= 0.5
          ? `I3 ${f.i3phMaxKa.toFixed(1)}kA`
          : `I3max ${f.i3phMaxKa.toFixed(2)}kA  I1max ${f.i1phMaxKa.toFixed(2)}kA`;
        text(gLab, n.x + dx, n.y + dy, s, 'dg-fault', { 'text-anchor': dx ? (dx < 0 ? 'end' : 'start') : 'middle', style: HALO });
      }
    });

    // ---------- 4) 负荷符号（母线下挂，短标注） ----------
    network.loads.forEach((ld) => {
      const n = nodeById(network, ld.nodeId);
      if (!n) return;
      const g = svgEl_('g', { class: 'dg-clickable', 'data-kind': 'load', 'data-sel': ld.id }, gSym);
      const lx = n.x, ly = n.y + 44;
      svgEl_('circle', { cx: lx, cy: ly, r: 13, class: 'dg-load' }, g);
      text(g, lx, ly + 1, '负', 'dg-load-text');
      const tt = svgEl_('title', {}, g);
      tt.textContent = `${ld.name}｜${ld.powerKva}kVA（需要系数 ${ld.demandFactor}）`;
      text(gLab, n.x, n.y + 68, `${ld.powerKva} kVA`, 'dg-label-small',
        { 'text-anchor': 'middle', style: 'fill:#8a5a00;font-weight:700;' + HALO });
    });

    // ---------- 5) 继电器 / 断路器标记 + 编号徽标 ----------
    network.relays.forEach((r, idx) => {
      const b = branchById(network, r.protectedBranchId);
      if (!b) return;
      const pts = edgeGeo.get(b.id) || routePoints(network, b);
      const L = totalLength(pts);
      const fromStart = r.nodeId === b.fromNodeId;
      const dist = Math.min(46, L * 0.35);
      const p = fromStart ? pointAtDistance(pts, dist) : pointAtDistance(pts, L - dist);
      const status = errorRelay.has(r.id) ? 'bad' : warnRelay.has(r.id) ? 'warn' : 'ok';
      const inChain = chainRelayIds.has(r.id);
      const g = svgEl_('g', { class: 'dg-relay-badge ' + status + ' ' + dimFor(chain && !inChain),
        'data-kind': 'relay', 'data-sel': r.id }, gMark);

      // 透明命中区：覆盖断路器方块与编号胶囊之间的 footprint，避免点间隙误选到下方线路
      const bx0 = p.x + (BADGE_DX[r.id] ?? 0), by0 = p.y + (BADGE_DY[r.id] ?? -19);
      svgEl_('rect', {
        x: Math.min(p.x, bx0) - 22, y: Math.min(p.y, by0) - 13,
        width: Math.abs(bx0 - p.x) + 44, height: Math.abs(by0 - p.y) + 26,
        fill: 'transparent'
      }, g);

      // 断路器方块（沿线路方向旋转）
      const bg = svgEl_('g', { transform: `translate(${p.x.toFixed(1)},${p.y.toFixed(1)}) rotate(${p.angle.toFixed(1)})` }, g);
      svgEl_('rect', { x: -8, y: -8, width: 16, height: 16, rx: 2, class: 'dg-breaker' }, bg);
      svgEl_('line', { x1: -5, y1: -5, x2: 5, y2: 5, stroke: '#22303e', 'stroke-width': 1.4 }, bg);

      // 编号胶囊
      const dx = BADGE_DX[r.id] ?? 0, dy = BADGE_DY[r.id] ?? -19;
      const bx = p.x + dx, by = p.y + dy;
      const selectedNow = selected && selected.kind === 'relay' && selected.id === r.id;
      if (selectedNow) svgEl_('circle', { cx: p.x, cy: p.y, r: 15, class: 'dg-select' }, g);
      const pillW = 34;
      svgEl_('rect', { x: bx - pillW / 2, y: by - 9, width: pillW, height: 18, rx: 9, class: 'rb-bg' }, g);
      text(g, bx, by + 0.5, r.id, '', { style: 'fill:#fff;font-size:10.5px;font-weight:700;text-anchor:middle;dominant-baseline:central;pointer-events:none' });
      const rr0 = rr.get(r.id);
      const tip = svgEl_('title', {}, g);
      tip.textContent = `${r.id} ${r.name}｜${r.level}｜Ip=${r.pickupA}A｜${r.curve} TMS=${r.tms}${rr0 ? `｜灵敏系数 ${rr0.sensitivity.toFixed(1)}` : ''}${errorRelay.has(r.id) ? '｜存在阻断问题' : ''}`;
    });

    // 选中对象的信息浮层由右侧面板承担；这里仅保证 viewBox 不变
  }

  function nodeInChain(n, chainRelayIds, network) {
    // 节点是否为链上继电器安装节点或链上支路端点
    const relayAt = network.relays.some(r => r.nodeId === n.id && chainRelayIds.has(r.id));
    if (relayAt) return true;
    const chainBranch = new Set();
    network.relays.forEach(r => { if (chainRelayIds.has(r.id)) chainBranch.add(r.protectedBranchId); });
    return network.lines.some(l => chainBranch.has(l.id) && (l.fromNodeId === n.id || l.toNodeId === n.id))
      || network.transformers.some(t => chainBranch.has(t.id) && (t.fromNodeId === n.id || t.toNodeId === n.id));
  }

  const HALO = 'paint-order:stroke;stroke:#fbfcfe;stroke-width:4px;stroke-linejoin:round';

  global.Diagram = { init, render, zoomIn: () => zoomAt(1.2), zoomOut: () => zoomAt(1 / 1.2), fit };
})(window);
