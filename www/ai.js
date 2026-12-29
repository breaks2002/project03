/* PBI 网关 · AI 智能问数与 AI 分析前端模块（各页共用）
   调用方：PbiAI.init({ page, getFilters, getSnapshot, allowAi })
   API Key 只存浏览器 localStorage，经网关代理转发，不落盘。 */
(function () {
  const CFG_KEY = 'pbic_ai_cfg';
  let opts = null;
  let history = [];
  let busy = false;

  const $ = (id) => document.getElementById(id);
  const esc = (s) => String(s == null ? '' : s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const fmtMoney = (v) => v == null ? '—' : (Math.abs(v) >= 1e8 ? (v / 1e8).toFixed(2) + '亿' : Math.abs(v) >= 1e4 ? (v / 1e4).toFixed(1) + '万' : Number(v).toLocaleString('zh-CN'));

  function cfg() { try { return JSON.parse(localStorage.getItem(CFG_KEY) || 'null'); } catch (e) { return null; } }
  function saveCfg(c) { localStorage.setItem(CFG_KEY, JSON.stringify(c)); }
  function llmPayload() {
    const c = cfg() || {};
    return { provider: c.provider || 'openai', baseUrl: c.baseUrl || '', model: c.model || '', apiKey: c.apiKey || '', temperature: c.temperature == null ? 0.2 : Number(c.temperature) };
  }
  function ensureCfg() {
    const c = cfg();
    if (!c || !c.baseUrl || !c.apiKey || !c.model) { openSettings(); toast('请先配置 AI 接口（地址 / Key / 模型）', false); return false; }
    return true;
  }

  // ---------- 设置弹窗 ----------
  function injectModal() {
    if ($('aiSetModal')) return;
    const div = document.createElement('div');
    div.id = 'aiSetModal';
    div.className = 'ai-modal-bg';
    div.innerHTML = `
      <div class="ai-modal">
        <h3>AI 设置 <span style="font-weight:400;font-size:12px;color:#86909c">仅保存在本浏览器，经网关转发，不落盘</span></h3>
        <div class="ai-field"><label>接口类型</label>
          <select id="aiProvider">
            <option value="openai">OpenAI 兼容（DeepSeek / OpenAI / 通义 / 智谱 等）</option>
            <option value="anthropic">Anthropic（Claude）</option>
            <option value="gemini">Google Gemini</option>
          </select>
        </div>
        <div class="ai-field"><label>接口地址（Base URL）</label>
          <input type="text" id="aiBaseUrl" placeholder="如 https://api.deepseek.com/v1 或 https://api.openai.com/v1">
        </div>
        <div class="ai-field"><label>模型名</label>
          <input type="text" id="aiModel" placeholder="如 deepseek-chat / gpt-4o-mini / claude-3-5-haiku-latest / gemini-2.0-flash">
        </div>
        <div class="ai-field"><label>API Key</label>
          <input type="password" id="aiKey" placeholder="sk-..." autocomplete="off">
        </div>
        <div class="ai-field"><label>温度（0 最稳定，默认 0.2）</label>
          <input type="number" id="aiTemp" min="0" max="1" step="0.1" value="0.2" style="width:100px">
        </div>
        <div id="aiSetMsg" class="ai-setmsg"></div>
        <div class="ai-modal-actions">
          <button class="ai-btn" id="aiTestBtn" type="button">测试连接</button>
          <span style="flex:1"></span>
          <button class="ai-btn" id="aiCancelBtn" type="button">取消</button>
          <button class="ai-btn primary" id="aiSaveBtn" type="button">保存</button>
        </div>
      </div>`;
    document.body.appendChild(div);
    $('aiCancelBtn').onclick = () => { div.style.display = 'none'; };
    $('aiSaveBtn').onclick = () => {
      const c = {
        provider: $('aiProvider').value, baseUrl: $('aiBaseUrl').value.trim(), model: $('aiModel').value.trim(),
        apiKey: $('aiKey').value.trim(), temperature: Number($('aiTemp').value || 0.2),
      };
      if (!c.baseUrl || !c.model || !c.apiKey) { setMsg('接口地址、模型名、API Key 均必填', false); return; }
      saveCfg(c); div.style.display = 'none'; toast('AI 设置已保存', true);
    };
    $('aiTestBtn').onclick = async () => {
      const c = { provider: $('aiProvider').value, baseUrl: $('aiBaseUrl').value.trim(), model: $('aiModel').value.trim(), apiKey: $('aiKey').value.trim(), temperature: 0 };
      if (!c.baseUrl || !c.model || !c.apiKey) { setMsg('请先填写完整再测试', false); return; }
      setMsg('测试中…', true);
      try {
        const r = await fetch('/api/ai/chat', {
          method: 'POST', headers: { 'Content-Type': 'application/json' }, credentials: 'same-origin',
          body: JSON.stringify({ ...c, messages: [{ role: 'user', content: '请只回复两个字：正常' }], maxTokens: 20 }),
        });
        const d = await r.json().catch(() => ({}));
        if (!r.ok) throw new Error(d.error || ('HTTP ' + r.status));
        setMsg('连接成功：' + (d.text || '').slice(0, 40), true);
      } catch (e) { setMsg('连接失败：' + e.message, false); }
    };
  }
  function setMsg(t, ok) { const m = $('aiSetMsg'); if (!m) return; m.textContent = t; m.className = 'ai-setmsg ' + (ok ? 'ok' : 'err'); m.style.display = 'block'; }
  function openSettings() {
    injectModal();
    const c = cfg() || {};
    $('aiProvider').value = c.provider || 'openai';
    $('aiBaseUrl').value = c.baseUrl || '';
    $('aiModel').value = c.model || '';
    $('aiKey').value = c.apiKey || '';
    $('aiTemp').value = c.temperature == null ? 0.2 : c.temperature;
    $('aiSetMsg').style.display = 'none';
    $('aiSetModal').style.display = 'flex';
  }

  let toastTimer = null;
  function toast(text, ok) {
    let t = $('aiToast');
    if (!t) { t = document.createElement('div'); t.id = 'aiToast'; t.className = 'ai-toast'; document.body.appendChild(t); }
    t.textContent = text; t.className = 'ai-toast ' + (ok ? 'ok' : 'err'); t.style.display = 'block';
    clearTimeout(toastTimer); toastTimer = setTimeout(() => { t.style.display = 'none'; }, 3200);
  }

  // ---------- 渲染 ----------
  function fmtCell(v, format) {
    if (v === null || v === undefined) return '—';
    if (typeof v === 'number') {
      if (format === 'pct') return (v * 100).toFixed(1) + '%';
      if (format === 'money') return fmtMoney(v);
      if (format === 'int') return Math.round(v).toLocaleString('zh-CN');
      return Number.isInteger(v) ? v.toLocaleString('zh-CN') : v.toFixed(2);
    }
    return esc(v);
  }
  function dataTable(columns, rows) {
    if (!rows || !rows.length) return '<div class="ai-empty">查询结果为空</div>';
    const head = '<tr>' + columns.map((c) => `<th>${esc(c.title || c)}</th>`).join('') + '</tr>';
    const body = rows.slice(0, 50).map((r) => '<tr>' + r.map((v, i) => `<td>${fmtCell(v, columns[i] && columns[i].format)}</td>`).join('') + '</tr>').join('');
    return `<div class="ai-table-wrap"><table class="ai-table"><thead>${head}</thead><tbody>${body}</tbody></table></div>` + (rows.length > 50 ? `<div class="ai-note">仅展示前 50 行，共 ${rows.length} 行</div>` : '');
  }
  function planChips(plan) {
    if (!plan) return '';
    const parts = [];
    if (plan.dimensions && plan.dimensions.length) parts.push('<span class="ai-chip">维度：' + plan.dimensions.map(esc).join('、') + '</span>');
    if (plan.measures && plan.measures.length) parts.push('<span class="ai-chip">指标：' + plan.measures.map(esc).join('、') + '</span>');
    const fk = Object.keys(plan.filters || {});
    if (fk.length) parts.push('<span class="ai-chip">筛选：' + fk.map((k) => esc(k) + '=' + plan.filters[k].map(esc).join('/')).join('；') + '</span>');
    return '<div class="ai-chips">' + parts.join('') + '</div>';
  }
  function groundingBadge(d) {
    if (d.grounded !== false) return '<span class="ai-badge ok">数字已核对</span>';
    return `<span class="ai-badge warn">有未核对数字：${esc((d.unverified || []).join('、'))}</span>`;
  }

  // ---------- 智能问数 ----------
  async function sendAsk(text) {
    const question = (text || '').trim();
    if (!question) return;
    if (!ensureCfg()) return;
    if (busy) return;
    busy = true;
    const log = $('aiAskLog');
    if (log) log.insertAdjacentHTML('beforeend', `<div class="ai-qa"><div class="ai-q">${esc(question)}</div><div class="ai-a ai-loading">正在理解问题并查询数据…</div></div>`);
    try {
      const body = { page: opts.page, question, filters: opts.getFilters ? opts.getFilters() : {}, history: history.slice(-6), ...llmPayload() };
      const r = await fetch('/api/ai/ask', { method: 'POST', headers: { 'Content-Type': 'application/json' }, credentials: 'same-origin', body: JSON.stringify(body) });
      if (r.status === 401) { location.href = '/login?next=' + encodeURIComponent(location.pathname); return; }
      const d = await r.json().catch(() => ({}));
      if (!r.ok) throw new Error(d.error || ('HTTP ' + r.status));
      history.push({ role: 'user', content: question }, { role: 'assistant', content: d.answer || '' });
      const html = `
        <div class="ai-q">${esc(question)}</div>
        <div class="ai-a">
          ${d.answer ? `<div class="ai-answer">${esc(d.answer)}</div>` : '<div class="ai-note">该问题未能生成查询计划</div>'}
          <div class="ai-meta">${groundingBadge(d)} ${d.plan ? planChips(d.plan) : ''}</div>
          ${d.columns && d.rows ? dataTable(d.columns, d.rows) : ''}
          ${d.dax ? `<details class="ai-details"><summary>查看本次查询 DAX</summary><pre>${esc(d.dax)}</pre></details>` : ''}
        </div>`;
      if (log) {
        const loading = log.querySelector('.ai-qa:last-child .ai-loading');
        if (loading) loading.parentElement.outerHTML = `<div class="ai-qa">${html}</div>`;
        log.scrollTop = log.scrollHeight;
      }
    } catch (e) {
      if (log) {
        const loading = log.querySelector('.ai-qa:last-child .ai-loading');
        if (loading) loading.outerHTML = `<div class="ai-a ai-err">失败：${esc(e.message)}</div>`;
      }
      toast(e.message, false);
    } finally { busy = false; }
  }

  // ---------- AI 分析 ----------
  async function runAnalyze() {
    if (!ensureCfg()) return;
    if (busy) return;
    busy = true;
    const btn = $('aiAnalyzeBtn');
    const box = $('aiAnalyzeBody');
    if (btn) { btn.disabled = true; btn.textContent = '分析中…'; }
    if (box) box.innerHTML = '<div class="ai-loading" style="padding:14px 4px">正在读取当前看板数据并生成分析…</div>';
    try {
      const snap = opts.getSnapshot ? opts.getSnapshot() : {};
      const r = await fetch('/api/ai/analyze', {
        method: 'POST', headers: { 'Content-Type': 'application/json' }, credentials: 'same-origin',
        body: JSON.stringify({ page: opts.page, snapshot: snap, filters: opts.getFilters ? opts.getFilters() : {}, ...llmPayload() }),
      });
      if (r.status === 401) { location.href = '/login?next=' + encodeURIComponent(location.pathname); return; }
      const d = await r.json().catch(() => ({}));
      if (!r.ok) throw new Error(d.error || ('HTTP ' + r.status));
      renderAnalysis(d, box);
    } catch (e) {
      if (box) box.innerHTML = `<div class="ai-err">分析失败：${esc(e.message)}</div>`;
    } finally {
      busy = false;
      if (btn) { btn.disabled = false; btn.textContent = '开始分析'; }
    }
  }
  function renderAnalysis(d, box) {
    if (!box) return;
    const insights = (d.insights || []).map((it) => `<div class="ai-insight"><div class="ai-insight-t">${esc(it.title || '')}</div><div class="ai-insight-x">${esc(it.text || '')}</div></div>`).join('') || '<div class="ai-empty">AI 未返回分析要点</div>';
    const followups = (d.followups || []).map((f) => `<span class="ai-followup" data-q="${esc(f)}">${esc(f)}</span>`).join('');
    const qs = (d.queries || []).map((q, i) => `<details class="ai-details"><summary>补充查询 ${i + 1}${q.plan ? '：' + esc((q.plan.dimensions || []).join('、') + ' × ' + (q.plan.measures || []).join('、')) : ''}</summary>${q.columns ? dataTable(q.columns, q.rows) : ''}</details>`).join('');
    box.innerHTML = `
      <div class="ai-meta">${groundingBadge(d)} <span class="ai-note">基于当前筛选下的看板数据生成；补充查询 ${(d.queries || []).length} 次</span></div>
      <div class="ai-insights">${insights}</div>
      ${followups ? `<div class="ai-followups"><span class="ai-note">继续追问：</span>${followups}</div>` : ''}
      ${qs}`;
    box.querySelectorAll('.ai-followup').forEach((el) => el.addEventListener('click', () => { sendAsk(el.dataset.q); }));
  }

  // ---------- 样式注入 ----------
  function injectStyle() {
    if ($('aiStyle')) return;
    const st = document.createElement('style');
    st.id = 'aiStyle';
    st.textContent = `
      .ai-section{background:#fff;border:1px solid var(--line,#e5e9f2);border-radius:14px;padding:16px;box-shadow:var(--shadow,0 8px 24px rgba(49,46,129,.07));margin-bottom:12px}
      .ai-head{display:flex;align-items:center;gap:10px;flex-wrap:wrap;margin-bottom:10px}
      .ai-title{font-size:15px;font-weight:700;color:var(--text,#1b2330);display:flex;align-items:center;gap:7px}
      .ai-title::before{content:"";width:8px;height:8px;border-radius:50%;background:var(--accent,#4f46e5);box-shadow:0 0 0 3px var(--accent-soft,#eef0ff)}
      .ai-sub{font-size:12px;color:var(--muted,#6b7686)}
      .ai-btn{height:30px;padding:0 12px;border:1px solid var(--line,#e5e9f2);background:#fff;border-radius:8px;cursor:pointer;font-size:12.5px;color:#3a4356}
      .ai-btn:hover{border-color:var(--accent,#4f46e5);color:var(--accent,#4f46e5)}
      .ai-btn.primary{background:var(--accent,#4f46e5);border-color:var(--accent,#4f46e5);color:#fff}
      .ai-btn.primary:hover{filter:brightness(.94);color:#fff}
      .ai-btn:disabled{opacity:.55;cursor:default}
      .ai-body{border:1px dashed var(--line,#e5e9f2);border-radius:10px;padding:12px 14px;min-height:52px;background:#fbfcff}
      .ai-placeholder,.ai-empty,.ai-note{font-size:12.5px;color:var(--muted,#6b7686)}
      .ai-insights{display:grid;grid-template-columns:repeat(auto-fit,minmax(260px,1fr));gap:10px;margin-top:8px}
      .ai-insight{background:#fff;border:1px solid var(--line,#e5e9f2);border-radius:10px;padding:10px 12px}
      .ai-insight-t{font-size:13px;font-weight:600;color:var(--text,#1b2330);margin-bottom:4px}
      .ai-insight-x{font-size:12.5px;color:#3a4356;line-height:1.65}
      .ai-followups{margin-top:10px;display:flex;gap:6px;flex-wrap:wrap;align-items:center}
      .ai-followup{font-size:12px;padding:3px 10px;border-radius:12px;background:var(--accent-soft,#eef0ff);color:var(--accent,#4f46e5);cursor:pointer}
      .ai-followup:hover{filter:brightness(.95)}
      .ai-meta{display:flex;gap:8px;align-items:center;flex-wrap:wrap;margin-bottom:6px}
      .ai-badge{font-size:11.5px;padding:1px 8px;border-radius:10px}
      .ai-badge.ok{background:#f6ffed;color:#237804;border:1px solid #b7eb8f}
      .ai-badge.warn{background:#fffbe6;color:#ad6800;border:1px solid #ffe58f}
      .ai-chips{display:flex;gap:6px;flex-wrap:wrap}
      .ai-chip{font-size:11.5px;padding:1px 8px;border-radius:10px;background:#f2f4f8;color:#4e5969}
      .ai-table-wrap{overflow:auto;max-height:240px;border:1px solid var(--line,#e5e9f2);border-radius:8px;margin-top:8px;background:#fff}
      .ai-table{border-collapse:collapse;font-size:12.5px;width:100%}
      .ai-table th{position:sticky;top:0;background:#f7f8fa;text-align:left;color:#4e5969;font-weight:500;padding:6px 9px;border-bottom:1px solid var(--line,#e5e9f2);white-space:nowrap}
      .ai-table td{padding:5px 9px;border-bottom:1px solid #f0f2f6;white-space:nowrap;font-variant-numeric:tabular-nums}
      .ai-details{margin-top:8px;font-size:12px;color:#4e5969}
      .ai-details summary{cursor:pointer;color:var(--accent,#4f46e5)}
      .ai-details pre{margin-top:6px;background:#0f172a;color:#e2e8f0;border-radius:8px;padding:10px 12px;font-size:11.5px;overflow:auto;white-space:pre-wrap;word-break:break-all}
      .ai-ask-wrap{margin-top:14px;border-top:1px solid var(--line,#e5e9f2);padding-top:12px}
      .ai-ask-head{display:flex;align-items:center;gap:8px;margin-bottom:8px;flex-wrap:wrap}
      .ai-asklog{display:flex;flex-direction:column;gap:10px;max-height:380px;overflow:auto;margin-bottom:10px}
      .ai-asklog:empty{display:none}
      .ai-qa{border:1px solid var(--line,#e5e9f2);border-radius:10px;padding:10px 12px;background:#fbfcff}
      .ai-q{font-size:13px;font-weight:600;color:var(--text,#1b2330);margin-bottom:6px}
      .ai-q::before{content:"问 ";color:var(--accent,#4f46e5)}
      .ai-a{font-size:13px;color:#2a3345}
      .ai-answer{line-height:1.7;white-space:pre-wrap}
      .ai-askform{display:flex;gap:8px}
      .ai-input{flex:1;height:36px;border:1px solid var(--line,#e5e9f2);border-radius:9px;padding:0 12px;font-size:13px;outline:none;background:#fff;color:var(--text,#1b2330)}
      .ai-input:focus{border-color:var(--accent,#4f46e5);box-shadow:0 0 0 3px rgba(79,70,229,.1)}
      .ai-err{color:#b42318;font-size:12.5px}
      .ai-loading{color:var(--muted,#6b7686);font-size:12.5px}
      .ai-modal-bg{position:fixed;inset:0;background:rgba(15,23,42,.45);display:none;align-items:center;justify-content:center;z-index:99}
      .ai-modal{background:#fff;border-radius:12px;padding:20px 22px;width:520px;max-width:94vw;max-height:90vh;overflow:auto;box-shadow:0 20px 60px rgba(15,23,42,.3)}
      .ai-modal h3{font-size:15px;margin-bottom:12px;color:#1b2330}
      .ai-field{display:flex;flex-direction:column;gap:5px;margin-bottom:10px}
      .ai-field label{font-size:12px;color:#6b7686}
      .ai-field input,.ai-field select{height:34px;border:1px solid #e5e9f2;border-radius:7px;padding:0 10px;font-size:13px;outline:none;background:#fff;color:#1b2330}
      .ai-field input:focus,.ai-field select:focus{border-color:#4f46e5}
      .ai-modal-actions{display:flex;gap:8px;margin-top:12px;align-items:center}
      .ai-setmsg{display:none;font-size:12.5px;padding:7px 10px;border-radius:7px;margin-top:6px}
      .ai-setmsg.ok{background:#f6ffed;border:1px solid #b7eb8f;color:#237804}
      .ai-setmsg.err{background:#fff1f0;border:1px solid #ffd6de;color:#b42318}
      .ai-toast{position:fixed;left:50%;bottom:28px;transform:translateX(-50%);padding:9px 16px;border-radius:9px;font-size:13px;z-index:120;display:none;box-shadow:0 8px 24px rgba(0,0,0,.15)}
      .ai-toast.ok{background:#1f2937;color:#fff}.ai-toast.err{background:#b42318;color:#fff}
    `;
    document.head.appendChild(st);
  }

  // ---------- 初始化 ----------
  function init(options) {
    opts = options || {};
    injectStyle();
    injectModal();
    const sec = $('aiSection');
    if (!sec) return;
    if (opts.allowAi === false) { sec.style.display = 'none'; return; }
    sec.style.display = '';
    const setBtn = $('aiSettingsBtn'); if (setBtn) setBtn.onclick = openSettings;
    const anaBtn = $('aiAnalyzeBtn'); if (anaBtn) anaBtn.onclick = runAnalyze;
    const form = $('aiAskForm');
    if (form) form.addEventListener('submit', (e) => { e.preventDefault(); const inp = $('aiAskInput'); const v = inp.value.trim(); if (!v) return; inp.value = ''; sendAsk(v); });
    const clearBtn = $('aiAskClear'); if (clearBtn) clearBtn.onclick = () => { history = []; const log = $('aiAskLog'); if (log) log.innerHTML = ''; };
    const c = cfg();
    const hint = $('aiCfgHint');
    if (hint) hint.textContent = c && c.model ? ('当前 AI：' + (c.provider || 'openai') + ' / ' + c.model) : '尚未配置 AI 接口，点击「AI 设置」填写自己的 Key';
  }

  window.PbiAI = { init, ask: sendAsk, analyze: runAnalyze, openSettings };
})();
