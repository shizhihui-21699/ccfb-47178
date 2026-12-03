/* 时间-电流特性（TCC）双对数图：绘制后端返回的 IDMT 曲线采样点 + 配合对工作点。 */
window.TCC = (() => {
  const NS = 'http://www.w3.org/2000/svg';
  const COLORS = ['#1f6feb', '#d1242f', '#1a7f37', '#8a5cf6', '#e8890c', '#0891b2', '#be185d', '#65a30d', '#7c2d12'];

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

  const LOG10 = (v) => Math.log(v) / Math.LN10;

  function render(svg, legendEl, report, hidden = new Set()) {
    svg.innerHTML = '';
    if (!report || !report.curves?.length) return;

    const W = 920, H = 540;
    const M = { l: 66, r: 18, t: 18, b: 52 };
    const iw = W - M.l - M.r, ih = H - M.t - M.b;

    // 坐标域：x 0.12~120 kA；y 0.01~20 s
    const xMin = 0.12, xMax = 120, yMin = 0.01, yMax = 20;
    const X = (ka) => M.l + (LOG10(ka) - LOG10(xMin)) / (LOG10(xMax) - LOG10(xMin)) * iw;
    const Y = (s) => M.t + (LOG10(yMax) - LOG10(s)) / (LOG10(yMax) - LOG10(yMin)) * ih;

    svg.setAttribute('viewBox', `0 0 ${W} ${H}`);

    // 背景与网格
    el('rect', { x: M.l, y: M.t, width: iw, height: ih, fill: '#fbfcfe', stroke: '#d8e0ec' }, svg);

    const xTicks = [0.2, 0.5, 1, 2, 5, 10, 20, 50, 100];
    for (const t of xTicks) {
      const x = X(t);
      el('line', { x1: x, y1: M.t, x2: x, y2: M.t + ih, stroke: '#e6ecf4', 'stroke-width': 1 }, svg);
      el('text', { x, y: M.t + ih + 18, 'text-anchor': 'middle', 'font-size': 11, fill: '#4a5a72',
        'font-family': 'ui-monospace,Menlo,monospace', text: t }, svg);
    }
    const yTicks = [0.01, 0.02, 0.05, 0.1, 0.2, 0.5, 1, 2, 5, 10];
    for (const t of yTicks) {
      const y = Y(t);
      el('line', { x1: M.l, y1: y, x2: M.l + iw, y2: y, stroke: '#e6ecf4', 'stroke-width': 1 }, svg);
      el('text', { x: M.l - 8, y: y + 4, 'text-anchor': 'end', 'font-size': 11, fill: '#4a5a72',
        'font-family': 'ui-monospace,Menlo,monospace', text: t }, svg);
    }
    el('text', { x: M.l + iw / 2, y: H - 12, 'text-anchor': 'middle', 'font-size': 12.5, fill: '#16233a', 'font-weight': 700, text: '继电器一次电流 I (kA，对数坐标)' }, svg);
    el('text', { x: 18, y: M.t + ih / 2, 'text-anchor': 'middle', 'font-size': 12.5, fill: '#16233a', 'font-weight': 700,
      transform: `rotate(-90 18 ${M.t + ih / 2})`, text: '动作时间 t (s，对数坐标)' }, svg);

    const colorOf = {};
    report.curves.forEach((c, i) => { colorOf[c.relayId] = COLORS[i % COLORS.length]; });

    // 配合对连线与工作点（先画连线，再画曲线/点）
    const mk = el('g', {}, svg);
    for (const c of report.checks || []) {
      const cu = c.coordUp, cd = c.coordDown;
      if (!cu || !cd || !isFinite(cu.timeS) || !isFinite(cd.timeS)) continue;
      const ok = c.verdict === 'OK';
      const col = ok ? '#1a7f37' : '#d1242f';
      el('line', { x1: X(cu.currentKa), y1: Y(cu.timeS), x2: X(cd.currentKa), y2: Y(cd.timeS),
        stroke: col, 'stroke-width': 1.2, 'stroke-dasharray': '5 4', opacity: 0.55 }, mk);
      // 上级：方形；下级：三角
      const pu = el('g', {}, mk);
      el('rect', { x: X(cu.currentKa) - 5, y: Y(cu.timeS) - 5, width: 10, height: 10, fill: '#fff', stroke: col, 'stroke-width': 2.2 }, pu);
      el('title', { text: `${c.id} 上级 ${c.upstreamId}：I=${cu.currentKa}kA t=${cu.timeS}s` }, pu);
      const pd = el('g', {}, mk);
      const dx = X(cd.currentKa), dy = Y(cd.timeS);
      el('path', { d: `M ${dx} ${dy - 6} L ${dx - 6} ${dy + 5} L ${dx + 6} ${dy + 5} Z`, fill: col, stroke: '#fff', 'stroke-width': 1 }, pd);
      el('title', { text: `${c.id} 下级 ${c.downstreamId}：I=${cd.currentKa}kA t=${cd.timeS}s` }, pd);
      // 配对编号标签（放在上级点旁）
      el('text', { x: X(cu.currentKa) + 8, y: Y(cu.timeS) - 8, 'font-size': 10, 'font-weight': 800, fill: col,
        'font-family': 'ui-monospace,Menlo,monospace', text: c.id.replace('P', '') }, mk);
    }

    // 曲线
    const cg = el('g', {}, svg);
    report.curves.forEach((c) => {
      if (hidden.has(c.relayId) || !c.points?.length) return;
      const col = colorOf[c.relayId];
      let d = '';
      for (const p of c.points) {
        const t = (p.ts ?? p.tS);
        if (p.iKa < xMin || p.iKa > xMax || t < yMin || t > yMax || !isFinite(t)) continue;
        d += `${d ? 'L' : 'M'} ${X(p.iKa).toFixed(1)} ${Y(t).toFixed(1)} `;
      }
      if (d) el('path', { d, fill: 'none', stroke: col, 'stroke-width': c.tmsAuto === false ? 2.6 : 2.1,
        'stroke-dasharray': c.tmsAuto === false ? '7 4' : null, 'stroke-linejoin': 'round', 'stroke-linecap': 'round' }, cg);
    });

    // 图例（HTML）
    if (legendEl) {
      legendEl.innerHTML = '';
      report.curves.forEach((c) => {
        const item = document.createElement('div');
        item.className = 'tcc-leg-item' + (hidden.has(c.relayId) ? ' off' : '');
        item.innerHTML = `<span class="sw" style="background:${colorOf[c.relayId]}${c.tmsAuto === false ? ';background-image:linear-gradient(90deg,' + colorOf[c.relayId] + ' 60%,transparent 40%);background-size:8px 4px' : ''}"></span>
          <span><b>${c.relayId}</b> ${c.name}<br>
          <span class="meta">${c.curveType} · TMS=${c.tms}${c.tmsAuto ? '' : ' 手动'} · Ip=${c.ipA}A</span></span>`;
        item.style.cursor = 'pointer';
        item.title = '点击显示/隐藏该曲线';
        item.addEventListener('click', () => {
          if (hidden.has(c.relayId)) hidden.delete(c.relayId); else hidden.add(c.relayId);
          render(svg, legendEl, report, hidden);
        });
        legendEl.appendChild(item);
      });
      const note = document.createElement('div');
      note.className = 'tcc-leg-item';
      note.style.cursor = 'default';
      note.innerHTML = `<span class="sw" style="background:repeating-linear-gradient(90deg,#1a7f37 0 5px,transparent 5px 9px)"></span>
        <span><b>配合工作点</b><br><span class="meta">■ 上级　▲ 下级<br>绿=通过 / 红=失败</span></span>`;
      legendEl.appendChild(note);
    }
  }

  return { render };
})();
