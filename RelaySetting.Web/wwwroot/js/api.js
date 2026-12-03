/* 后端 API 客户端：C# ASP.NET Core 提供 /api/sample 与 /api/calculate */
window.API = (() => {
  async function getJson(url) {
    const res = await fetch(url, { headers: { Accept: 'application/json' } });
    const text = await res.text();
    let data = null;
    try { data = text ? JSON.parse(text) : null; } catch { /* ignore */ }
    if (!res.ok) {
      const msg = (data && (data.detail || data.error)) || `HTTP ${res.status}`;
      throw new Error(msg);
    }
    return data;
  }

  return {
    health: () => getJson('/api/health'),
    sample: (scenario = 'normal') => getJson(`/api/sample?scenario=${encodeURIComponent(scenario)}`),
    calculate: async (network) => {
      const res = await fetch('/api/calculate', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
        body: JSON.stringify(network),
      });
      const text = await res.text();
      let data = null;
      try { data = text ? JSON.parse(text) : null; } catch { /* ignore */ }
      if (!res.ok) {
        const msg = (data && (data.detail || data.error)) || `计算服务返回 HTTP ${res.status}`;
        const err = new Error(msg);
        err.detail = data;
        throw err;
      }
      return data;
    },
    exportJson: (filename, obj) => {
      const blob = new Blob([JSON.stringify(obj, null, 2)], { type: 'application/json;charset=utf-8' });
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url; a.download = filename;
      document.body.appendChild(a); a.click(); a.remove();
      setTimeout(() => URL.revokeObjectURL(url), 4000);
    },
  };
})();
