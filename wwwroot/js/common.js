/* Shared helpers and UI primitives */
const { useState, useEffect, useCallback, useMemo, useContext, createContext } = React;
const html = htm.bind(React.createElement);

const SLOTS = ['Morning', 'Afternoon', 'Evening'];
const SLOT_TIME = { Morning: '09:00 - 12:00', Afternoon: '14:00 - 17:00', Evening: '18:00 - 21:00' };

const ToastCtx = createContext(() => {});
const useToast = () => useContext(ToastCtx);

const Auth = {
  get() { try { return JSON.parse(sessionStorage.getItem('ers_auth')); } catch { return null; } },
  set(a) { sessionStorage.setItem('ers_auth', JSON.stringify(a)); },
  clear() { sessionStorage.removeItem('ers_auth'); },
};

async function api(method, url, body) {
  const opt = { method, headers: {} };
  const auth = Auth.get();
  if (auth) opt.headers.Authorization = 'Bearer ' + auth.token;
  if (body !== undefined) { opt.headers['Content-Type'] = 'application/json'; opt.body = JSON.stringify(body); }
  let res;
  try { res = await fetch('/api' + url, opt); }
  catch (e) { throw { status: 0, code: 'NETWORK', message: 'Cannot reach the server. Is the application running?' }; }
  if (res.status === 401 && auth) { Auth.clear(); window.dispatchEvent(new Event('ers-signout')); throw { status: 401, code: 'UNAUTHORIZED', message: 'Your session has expired. Please sign in again.' }; }
  if (res.status === 403) throw { status: 403, code: 'FORBIDDEN', message: 'You do not have permission to perform this action.' };
  if (res.status === 204) return null;
  const text = await res.text();
  let data = null;
  try { data = text ? JSON.parse(text) : null; } catch { /* not json */ }
  if (!res.ok) {
    let msg = (data && data.message) || res.statusText || 'Request failed';
    if (data && data.details && data.code === 'VALIDATION_ERROR' && typeof data.details === 'object') {
      const parts = Object.entries(data.details).map(([k, v]) => `${k}: ${[].concat(v).join(', ')}`);
      if (parts.length) msg += ' ' + parts.join(' | ');
    }
    throw { status: res.status, code: (data && data.code) || 'ERROR', message: msg };
  }
  return data;
}
const get = (u) => api('GET', u);
const post = (u, b) => api('POST', u, b === undefined ? {} : b);
const put = (u, b) => api('PUT', u, b);
const del = (u) => api('DELETE', u);

/* Authenticated file download (the Authorization header cannot be sent by a plain link) */
async function downloadFile(url, fallbackName) {
  const auth = Auth.get();
  const res = await fetch('/api' + url, { headers: auth ? { Authorization: 'Bearer ' + auth.token } : {} });
  if (!res.ok) throw { message: 'Download failed (' + res.status + ').' };
  const blob = await res.blob();
  const a = document.createElement('a');
  a.href = URL.createObjectURL(blob); a.download = fallbackName;
  document.body.appendChild(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(a.href), 1000);
}

function DownloadButton({ url, name, children }) {
  const toast = useToast();
  return html`<button className="btn sec" onClick=${() => downloadFile(url, name).catch((e) => toast('err', e.message, 'Download failed'))}>${children}</button>`;
}

function useLoad(fn, deps) {
  const [state, reload, setData] = useLoadable(fn, deps);
  return [state, reload];
}

function useLoadable(fn, deps) {
  const [state, setState] = useState({ loading: true, data: null, error: null });
  const toast = useToast();
  const reload = useCallback(async () => {
    try { const data = await fn(); setState({ loading: false, data, error: null }); }
    catch (e) { setState({ loading: false, data: null, error: e }); toast('err', e.message, 'Load failed'); }
  }, deps);
  useEffect(() => { reload(); }, [reload]);
  const setData = useCallback((data) => setState({ loading: false, data, error: null }), []);
  return [state, reload, setData];
}

function Toasts({ items }) {
  return html`<div className="toasts">${items.map((t) => html`
    <div key=${t.id} className=${'toast ' + t.type}>${t.title ? html`<b>${t.title}</b>` : null}${t.msg}</div>`)}</div>`;
}

function Modal({ title, subtitle, onClose, children, wide }) {
  useEffect(() => {
    const h = (e) => e.key === 'Escape' && onClose();
    window.addEventListener('keydown', h);
    return () => window.removeEventListener('keydown', h);
  }, []);
  return html`<div className="overlay" onMouseDown=${(e) => e.target === e.currentTarget && onClose()}>
    <div className=${'modal' + (wide ? ' wide' : '')}>
      <h3>${title}</h3>${subtitle ? html`<div className="muted">${subtitle}</div>` : null}${children}
    </div></div>`;
}

function PageHeader({ title, subtitle, children }) {
  return html`<div className="topbar"><div><h2>${title}</h2><p>${subtitle}</p></div><div className="row no-print">${children}</div></div>`;
}

function Spinner() { return html`<div className="spinner">Loading...</div>`; }

function UtilBar({ pct }) {
  const cls = pct >= 95 ? 'bar full' : pct < 50 ? 'bar warn' : 'bar';
  return html`<div className="row" style=${{ flexWrap: 'nowrap' }}><div className=${cls} style=${{ width: 130 }}><div style=${{ width: Math.min(100, pct) + '%' }}></div></div><b>${pct.toFixed(1)}%</b></div>`;
}

function StatusBadge({ s }) {
  const c = s === 'Allocated' ? 'b-ok' : s === 'Partial' ? 'b-warn' : 'b-info';
  return html`<span className=${'badge ' + c}>${s}</span>`;
}

const fmtDate = (d) => new Date(d + 'T00:00:00').toLocaleDateString('en-GB', { weekday: 'short', day: '2-digit', month: 'short', year: 'numeric' });

/* Generic form modal */
function FormModal({ title, fields, initial, onSubmit, onClose, submitLabel }) {
  const [v, setV] = useState(() => ({ ...initial }));
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const set = (k, val) => setV((p) => ({ ...p, [k]: val }));
  const submit = async (e) => {
    e.preventDefault(); setErr(''); setBusy(true);
    try { await onSubmit(v); onClose(); } catch (x) { setErr(x.message || 'Failed'); } finally { setBusy(false); }
  };
  return html`<${Modal} title=${title} onClose=${onClose}>
    <form onSubmit=${submit}>
      ${fields.map((f) => html`<div key=${f.key}>
        <label>${f.label}${f.required ? ' *' : ''}</label>
        ${f.options
          ? html`<select value=${v[f.key] ?? ''} onChange=${(e) => set(f.key, e.target.value)} required=${f.required}>
              <option value="">-- select --</option>${f.options.map((o) => html`<option key=${o.value} value=${o.value}>${o.label}</option>`)}</select>`
          : html`<input type=${f.type || 'text'} value=${v[f.key] ?? ''} required=${f.required} min=${f.min} max=${f.max} maxLength=${f.maxLength}
              onChange=${(e) => set(f.key, e.target.value)} />`}
      </div>`)}
      ${err ? html`<div className="badge b-bad" style=${{ marginTop: 12, whiteSpace: 'normal' }}>${err}</div>` : null}
      <div className="actions"><button type="button" className="btn sec" onClick=${onClose}>Cancel</button>
        <button className="btn" disabled=${busy}>${busy ? 'Saving...' : submitLabel || 'Save'}</button></div>
    </form></${Modal}>`;
}

function ConfirmModal({ title, message, onConfirm, onClose, danger }) {
  const [busy, setBusy] = useState(false);
  return html`<${Modal} title=${title} onClose=${onClose}>
    <p>${message}</p>
    <div className="actions"><button className="btn sec" onClick=${onClose}>Cancel</button>
      <button className=${'btn ' + (danger ? 'danger' : '')} disabled=${busy}
        onClick=${async () => { setBusy(true); try { await onConfirm(); onClose(); } finally { setBusy(false); } }}>Confirm</button></div>
  </${Modal}>`;
}

/* ---------- Sorting + pagination ---------- */
function useTable(rows, pageSize = 10, defaultSort = null) {
  const [sort, setSort] = useState(defaultSort ? { key: defaultSort, dir: 1 } : { key: null, dir: 1 });
  const [page, setPage] = useState(1);
  const sorted = useMemo(() => {
    if (!sort.key) return rows;
    const k = sort.key;
    return [...rows].sort((a, b) => {
      const x = a[k], y = b[k];
      if (x == null) return 1; if (y == null) return -1;
      return (typeof x === 'number' && typeof y === 'number' ? x - y : String(x).localeCompare(String(y), undefined, { numeric: true })) * sort.dir;
    });
  }, [rows, sort]);
  const pages = Math.max(1, Math.ceil(sorted.length / pageSize));
  useEffect(() => { if (page > pages) setPage(pages); }, [pages]);
  const toggle = (key) => { setSort((s) => (s.key === key ? { key, dir: -s.dir } : { key, dir: 1 })); setPage(1); };
  return { sort, toggle, page, setPage, pages, total: sorted.length, rows: sorted.slice((page - 1) * pageSize, page * pageSize), pageSize };
}

function SortTh({ t, k, children }) {
  const on = t.sort.key === k;
  return html`<th className="sortable" onClick=${() => t.toggle(k)}>${children}<span className="arrow">${on ? (t.sort.dir > 0 ? ' \u25B2' : ' \u25BC') : ' \u2195'}</span></th>`;
}

function Pager({ t }) {
  if (t.total <= t.pageSize) return html`<div className="muted pager-info">${t.total} record(s)</div>`;
  const from = (t.page - 1) * t.pageSize + 1, to = Math.min(t.total, t.page * t.pageSize);
  return html`<div className="pager no-print"><span className="muted">${from}-${to} of ${t.total}</span>
    <button className="btn sm sec" disabled=${t.page === 1} onClick=${() => t.setPage(1)}>${'\u00AB'}</button>
    <button className="btn sm sec" disabled=${t.page === 1} onClick=${() => t.setPage(t.page - 1)}>Prev</button>
    <span>Page ${t.page} / ${t.pages}</span>
    <button className="btn sm sec" disabled=${t.page === t.pages} onClick=${() => t.setPage(t.page + 1)}>Next</button>
    <button className="btn sm sec" disabled=${t.page === t.pages} onClick=${() => t.setPage(t.pages)}>${'\u00BB'}</button></div>`;
}

/* ---------- Charts (pure SVG, work offline) ---------- */
const PALETTE = ['#3b82c4', '#2f9e8f', '#e0a030', '#c8554f', '#7c6bc4', '#5aa05a'];

function BarChart({ items, max = 100, unit = '%', height = 190 }) {
  if (!items.length) return html`<div className="empty">No data yet.</div>`;
  const w = Math.max(320, items.length * 64), pad = 28, ch = height - pad - 22, bw = Math.min(38, (w - 40) / items.length - 12);
  return html`<div className="chart-scroll"><svg viewBox=${`0 0 ${w} ${height}`} width="100%" style=${{ minWidth: Math.min(w, 560), maxHeight: height + 30 }}>
    ${[0, 25, 50, 75, 100].map((g) => html`<g key=${g}><line x1="30" x2=${w} y1=${pad + ch - (g / 100) * ch} y2=${pad + ch - (g / 100) * ch} stroke="#e2e8f0" />
      <text x="26" y=${pad + ch - (g / 100) * ch + 3} fontSize="9" textAnchor="end" fill="#64748b">${Math.round((g / 100) * max)}</text></g>`)}
    ${items.map((it, i) => {
      const x = 40 + i * ((w - 40) / items.length) + ((w - 40) / items.length - bw) / 2, h = Math.min(1, it.value / max) * ch;
      return html`<g key=${i}><title>${it.label}: ${it.value}${unit}${it.sub ? ' (' + it.sub + ')' : ''}</title>
        <rect x=${x} y=${pad + ch - h} width=${bw} height=${h} rx="3" fill=${it.color || (it.value < 50 ? '#e0a030' : '#3b82c4')} />
        <text x=${x + bw / 2} y=${pad + ch - h - 4} fontSize="10" textAnchor="middle" fill="#1e293b" fontWeight="600">${it.value}</text>
        <text x=${x + bw / 2} y=${height - 8} fontSize="10" textAnchor="middle" fill="#475569">${it.label}</text></g>`;
    })}</svg></div>`;
}

function Donut({ parts, center }) {
  const total = parts.reduce((a, p) => a + p.value, 0) || 1;
  let acc = 0; const R = 52, C = 2 * Math.PI * R;
  return html`<div className="donut-wrap"><svg viewBox="0 0 140 140" width="150" height="150">
    <circle cx="70" cy="70" r=${R} fill="none" stroke="#eef2f7" strokeWidth="20" />
    ${parts.map((p, i) => { const len = (p.value / total) * C, off = -acc; acc += len;
      return p.value ? html`<circle key=${i} cx="70" cy="70" r=${R} fill="none" stroke=${p.color} strokeWidth="20" strokeDasharray=${`${len} ${C - len}`} strokeDashoffset=${off} transform="rotate(-90 70 70)"><title>${p.label}: ${p.value}</title></circle>` : null; })}
    <text x="70" y="68" textAnchor="middle" fontSize="22" fontWeight="700" fill="#1e293b">${center}</text>
    <text x="70" y="84" textAnchor="middle" fontSize="9" fill="#64748b">TOTAL</text></svg>
    <ul className="legend">${parts.map((p) => html`<li key=${p.label}><i style=${{ background: p.color }}></i>${p.label} <b>${p.value}</b></li>`)}</ul></div>`;
}

/* Seat map: rows of seats colored by state (allocated / present / absent / empty) */
function SeatMap({ capacity, seats, onSeat, cols = 10 }) {
  const bySeat = {}; seats.forEach((s) => { bySeat[s.seatNo] = s; });
  const cells = Array.from({ length: capacity }, (_, i) => i + 1);
  return html`<div className="seatmap" style=${{ gridTemplateColumns: `repeat(${cols}, minmax(46px, 1fr))` }}>
    ${cells.map((n) => { const s = bySeat[n];
      const cls = !s ? 'empty' : (s.status || 'Allocated').toLowerCase();
      return html`<div key=${n} className=${'sm-seat ' + cls + (s && onSeat ? ' clickable' : '')} title=${s ? `${s.rollNo} - ${s.name || s.studentName}${s.status ? ' (' + s.status + ')' : ''}` : 'Empty seat'} onClick=${s && onSeat ? () => onSeat(s) : undefined}>
        <b>${n}</b><span>${s ? s.rollNo.slice(-4) : ''}</span></div>`; })}</div>`;
}

function exportPdf(title) {
  const prev = document.title; document.title = title;
  window.print();
  setTimeout(() => { document.title = prev; }, 500);
}
function PdfButton({ title, children }) {
  return html`<button className="btn sec no-print" onClick=${() => exportPdf(title)} title="Choose 'Save as PDF' as the printer">${children || 'Export PDF'}</button>`;
}
