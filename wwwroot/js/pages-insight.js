/* Dashboard, calendar, conflict report, what-if simulator, activity log, notifications, profile */

function DashboardPage({ go }) {
  const [{ loading, data }] = useLoad(async () => ({
    d: await get('/reports/dashboard'), u: await get('/reports/utilization'), e: await get('/exams'),
    c: await get('/reports/conflicts'), a: await get('/reports/attendance'),
  }), []);
  if (loading || !data) return html`<${Spinner} />`;
  const { d, u, e, c, a } = data;
  const stat = (n, l, color) => html`<div className="stat" style=${color ? { borderTopColor: color } : null}><div className="n">${n}</div><div className="l">${l}</div></div>`;
  const cnt = (s) => e.filter((x) => x.status === s).length;
  const byRoom = u.rows.map((r) => ({ label: r.roomName + ' ' + r.courseCode.slice(-3), value: Math.round(r.utilizationPercent), sub: `${r.allocated}/${r.capacity} seats` }));
  const slots = u.slots.map((s) => ({ label: s.date.slice(5) + ' ' + s.slot[0], value: Math.round(s.campusUtilizationPercent), color: '#2f9e8f', sub: `${s.allocated} of ${s.campusCapacity} campus seats` }));
  const present = a.reduce((x, r) => x + r.present, 0), absent = a.reduce((x, r) => x + r.absent, 0), pending = a.reduce((x, r) => x + r.pending, 0);
  const upcoming = [...e].sort((x, y) => x.date.localeCompare(y.date)).slice(0, 6);
  return html`<div>
    <${PageHeader} title="Dashboard" subtitle="Overview of master data, exam allocation, room utilization and attendance">
      <${PdfButton} title="Dashboard report">Export PDF</${PdfButton}></${PageHeader}>
    <div className="grid stats" style=${{ marginBottom: 18 }}>
      ${stat(d.students, 'Students')}${stat(d.courses, 'Courses')}${stat(d.rooms, 'Rooms')}${stat(d.invigilators, 'Invigilators')}
      ${stat(d.exams, 'Exams scheduled')}${stat(d.examsAllocated + ' / ' + d.exams, 'Rosters generated', '#2f9e8f')}${stat(d.seatsAllocated, 'Seats allocated', '#2f9e8f')}
      ${stat(d.overallUtilizationPercent.toFixed(1) + '%', 'Overall utilization', '#e0a030')}</div>

    <div className="grid two">
      <div className="card"><h3>Room utilization by exam (%)</h3><${BarChart} items=${byRoom} /></div>
      <div className="card"><h3>Campus seat load per slot (%)</h3><${BarChart} items=${slots} /></div>
    </div>
    <div className="grid three">
      <div className="card"><h3>Exam roster status</h3><${Donut} center=${e.length}
        parts=${[{ label: 'Allocated', value: cnt('Allocated'), color: '#2f9e8f' }, { label: 'Partial', value: cnt('Partial'), color: '#e0a030' }, { label: 'Pending', value: cnt('Pending'), color: '#9fb3c8' }]} /></div>
      <div className="card"><h3>Attendance (all rooms)</h3><${Donut} center=${present + absent + pending}
        parts=${[{ label: 'Present', value: present, color: '#2f9e8f' }, { label: 'Absent', value: absent, color: '#c8554f' }, { label: 'Not marked', value: pending, color: '#9fb3c8' }]} /></div>
      <div className="card"><h3>Schedule health</h3>
        <div className="health"><div className=${'hcount ' + (c.errors ? 'bad' : 'ok')}>${c.errors}<span>conflicts</span></div>
          <div className=${'hcount ' + (c.warnings ? 'warn' : 'ok')}>${c.warnings}<span>warnings</span></div>
          <div className="hcount info">${c.infos}<span>notes</span></div></div>
        <p className="muted">${c.errors === 0 && c.warnings === 0 ? 'No scheduling conflicts detected.' : 'Review the conflict report to resolve issues before the exams.'}</p>
        <button className="btn sm" onClick=${() => go('conflicts')}>Open conflict report</button></div>
    </div>
    <div className="card"><h3>Exam timeline</h3><div className="tablewrap"><table><thead><tr><th>Course</th><th>Date</th><th>Slot</th><th>Seated</th><th>Rooms</th><th>Status</th><th></th></tr></thead>
      <tbody>${upcoming.map((x) => html`<tr key=${x.id}><td><b>${x.courseCode}</b><div className="muted">${x.courseTitle}</div></td><td>${fmtDate(x.date)}</td><td>${x.slot}</td>
        <td>${x.seatedStudents}/${x.enrolledStudents}</td><td>${x.roomCount}</td><td><${StatusBadge} s=${x.status} /></td>
        <td><button className="btn sm sec" onClick=${() => go('roster', x.id)}>Open roster</button></td></tr>`)}</tbody></table></div>
      <div style=${{ marginTop: 12 }}><button className="btn" onClick=${() => go('exams')}>Manage exam schedule</button></div></div>
  </div>`;
}

/* ---------- Exam calendar ---------- */
function CalendarPage({ go }) {
  const [{ loading, data }] = useLoad(() => get('/exams'), []);
  const [cursor, setCursor] = useState(null);
  const [pick, setPick] = useState(null);
  if (loading || !data) return html`<${Spinner} />`;
  const first = data.length ? [...data].sort((a, b) => a.date.localeCompare(b.date))[0].date : new Date().toISOString().slice(0, 10);
  const cur = cursor || { y: Number(first.slice(0, 4)), m: Number(first.slice(5, 7)) - 1 };
  const move = (n) => { const d = new Date(cur.y, cur.m + n, 1); setCursor({ y: d.getFullYear(), m: d.getMonth() }); };
  const days = new Date(cur.y, cur.m + 1, 0).getDate(), lead = (new Date(cur.y, cur.m, 1).getDay() + 6) % 7;
  const key = (day) => `${cur.y}-${String(cur.m + 1).padStart(2, '0')}-${String(day).padStart(2, '0')}`;
  const cells = [...Array(lead).fill(null), ...Array.from({ length: days }, (_, i) => i + 1)];
  const cls = { Morning: 'am', Afternoon: 'pm', Evening: 'ev' };
  return html`<div>
    <${PageHeader} title="Exam Calendar" subtitle="Month view of the examination timetable. Select an exam to open its roster">
      <${PdfButton} title="Exam calendar">Export PDF</${PdfButton}></${PageHeader}>
    <div className="card">
      <div className="cal-head no-print"><button className="btn sm sec" onClick=${() => move(-1)}>Previous</button>
        <h3>${new Date(cur.y, cur.m, 1).toLocaleDateString('en-GB', { month: 'long', year: 'numeric' })}</h3>
        <button className="btn sm sec" onClick=${() => move(1)}>Next</button></div>
      <div className="cal">${['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'].map((w) => html`<div key=${w} className="cal-w">${w}</div>`)}
        ${cells.map((day, i) => html`<div key=${i} className=${'cal-d' + (day ? '' : ' blank')}>
          ${day ? html`<span className="dn">${day}</span>${data.filter((x) => x.date === key(day)).map((x) => html`<button key=${x.id} className=${'chip ' + cls[x.slot]} onClick=${() => setPick(x)}>
            <b>${x.courseCode}</b> ${x.slot.slice(0, 3)}${x.status !== 'Allocated' ? ' *' : ''}</button>`)}` : null}</div>`)}</div>
      <div className="legend-row"><span><i className="chip am"></i> Morning</span><span><i className="chip pm"></i> Afternoon</span><span><i className="chip ev"></i> Evening</span><span className="muted">* roster not complete</span></div>
    </div>
    ${pick ? html`<${Modal} title=${pick.courseCode + ' - ' + pick.courseTitle} subtitle=${`${fmtDate(pick.date)} - ${pick.slot} (${pick.slotTime})`} onClose=${() => setPick(null)}>
      <dl className="kv"><dt>Enrolled students</dt><dd>${pick.enrolledStudents}</dd><dt>Seated</dt><dd>${pick.seatedStudents}</dd><dt>Rooms booked</dt><dd>${pick.roomCount}</dd><dt>Status</dt><dd><${StatusBadge} s=${pick.status} /></dd></dl>
      <div className="actions"><button className="btn sec" onClick=${() => setPick(null)}>Close</button><button className="btn" onClick=${() => go('roster', pick.id)}>Open roster</button></div></${Modal}>` : null}
  </div>`;
}

/* ---------- Conflict report ---------- */
function ConflictsPage({ go }) {
  const [{ loading, data }, reload] = useLoad(() => get('/reports/conflicts'), []);
  const [sev, setSev] = useState('All');
  const items = data ? data.items.filter((i) => sev === 'All' || i.severity === sev) : [];
  const t = useTable(items, 8);
  if (loading || !data) return html`<${Spinner} />`;
  const badge = { Error: 'b-bad', Warning: 'b-warn', Info: 'b-info' };
  return html`<div>
    <${PageHeader} title="Conflict Report" subtitle="Automatic validation of the whole timetable with suggested fixes">
      <button className="btn sec no-print" onClick=${reload}>Re-run analysis</button><${PdfButton} title="Conflict report">Export PDF</${PdfButton}></${PageHeader}>
    <div className="grid stats" style=${{ marginBottom: 18 }}>
      <div className="stat"><div className="n">${data.examsChecked}</div><div className="l">Exams checked</div></div>
      <div className="stat" style=${{ borderTopColor: '#c8554f' }}><div className="n">${data.errors}</div><div className="l">Conflicts</div></div>
      <div className="stat" style=${{ borderTopColor: '#e0a030' }}><div className="n">${data.warnings}</div><div className="l">Warnings</div></div>
      <div className="stat"><div className="n">${data.infos}</div><div className="l">Notes</div></div></div>
    <div className="card"><div className="row no-print" style=${{ marginBottom: 10 }}>${['All', 'Error', 'Warning', 'Info'].map((s) => html`<button key=${s} className=${'btn sm ' + (sev === s ? '' : 'sec')} onClick=${() => { setSev(s); t.setPage(1); }}>${s}</button>`)}</div>
      ${items.length === 0 ? html`<div className="empty">${data.items.length === 0 ? 'No conflicts found. The timetable is consistent.' : 'Nothing in this category.'}</div>` : html`
      <div className="tablewrap"><table><thead><tr><th>Severity</th><th>Issue</th><th>Detail</th><th>Suggested fix</th><th className="no-print"></th></tr></thead>
        <tbody>${t.rows.map((i, n) => html`<tr key=${n}><td><span className=${'badge ' + badge[i.severity]}>${i.severity}</span></td><td><b>${i.title}</b><div className="muted">${i.code}</div></td>
          <td>${i.detail}</td><td>${i.suggestion || ''}</td>
          <td className="no-print">${i.examId ? html`<button className="btn sm sec" onClick=${() => go('exams')}>Open schedule</button>` : null}</td></tr>`)}</tbody></table></div><${Pager} t=${t} />`}</div>
  </div>`;
}

/* ---------- What-if simulator ---------- */
function SimulatorPage({ go }) {
  const toast = useToast();
  const [{ loading, data }] = useLoad(async () => ({ exams: await get('/exams'), rooms: await get('/rooms') }), []);
  const [examId, setExamId] = useState('');
  const [excl, setExcl] = useState([]);
  const [res, setRes] = useState(null);
  const [busy, setBusy] = useState(false);
  const run = async () => {
    setBusy(true);
    try { setRes(await post('/roster/simulate', { examId: Number(examId), excludeRoomIds: excl })); } catch (e) { toast('err', e.message, 'Simulation failed'); } finally { setBusy(false); }
  };
  const apply = async (s) => {
    try { const r = await post(`/roster/exams/${examId}/generate`, { roomIds: s.roomIds, regenerate: true }); toast('ok', r.message); await run(); }
    catch (e) { toast('err', e.message, 'Could not apply'); }
  };
  if (loading || !data) return html`<${Spinner} />`;
  const toggle = (id) => setExcl((p) => p.includes(id) ? p.filter((x) => x !== id) : [...p, id]);
  return html`<div>
    <${PageHeader} title="What-if Simulator" subtitle="Compare room-allocation strategies without changing the saved roster" />
    <div className="card"><div className="grid two"><div><label style=${{ marginTop: 0 }}>Exam</label>
      <select value=${examId} onChange=${(e) => { setExamId(e.target.value); setRes(null); }}><option value="">-- choose an exam --</option>
        ${data.exams.map((e) => html`<option key=${e.id} value=${e.id}>${e.courseCode} - ${e.date} ${e.slot} (${e.enrolledStudents} students)</option>`)}</select></div>
      <div><label style=${{ marginTop: 0 }}>Assume these rooms are unavailable</label><div className="row">${data.rooms.map((r) => html`<label key=${r.id} className="chk">
        <input type="checkbox" checked=${excl.includes(r.id)} onChange=${() => toggle(r.id)} />${r.name} (${r.capacity})</label>`)}</div></div></div>
      <div style=${{ marginTop: 14 }}><button className="btn" disabled=${!examId || busy} onClick=${run}>${busy ? 'Simulating...' : 'Run simulation'}</button></div></div>
    ${res ? html`
      <div className="card"><div className="row"><span><b>${res.courseCode}</b>: ${res.students} students</span><span className="muted">|</span><span>${res.freeRooms} free room(s)</span><span className="muted">|</span><span>${res.freeInvigilators} free invigilator(s)</span>
        <span className="muted">|</span><span>Saved roster: ${res.current.length ? `${res.current.length} room(s), ${res.currentUtilization}% utilization` : 'none'}</span></div></div>
      <div className="grid two">${res.strategies.map((s) => html`<div key=${s.name} className=${'card strat' + (s.recommended ? ' rec' : '') + (s.feasible ? '' : ' infeasible')}>
        <h3>${s.name} ${s.recommended ? html`<span className="badge b-ok">Recommended</span>` : null}</h3><p className="muted">${s.description}</p>
        ${!s.feasible ? html`<div className="badge b-bad" style=${{ whiteSpace: 'normal' }}>${s.note}</div>` : html`
          <div className="row" style=${{ marginBottom: 8 }}><span>Rooms <b>${s.roomsUsed}</b></span><span>Invigilators <b>${s.invigilatorsNeeded}</b></span><span>Utilization <b>${s.utilizationPercent}%</b></span><span>Spare <b>${s.spareSeats}</b></span></div>
          ${s.rooms.map((r) => html`<div key=${r.roomName} className="simrow"><span>${r.roomName}</span><${UtilBar} pct=${r.utilizationPercent} /><span className="muted">${r.seats}/${r.capacity}</span></div>`)}
          ${s.note ? html`<div className="badge b-warn" style=${{ whiteSpace: 'normal', marginTop: 8 }}>${s.note}</div>` : null}
          ${s.canApply ? html`<div style=${{ marginTop: 10 }}><button className="btn sm ok" onClick=${() => apply(s)}>Apply this plan</button></div>` : html`<div className="muted" style=${{ marginTop: 8 }}>Comparison only</div>`}`}
      </div>`)}</div>` : null}
  </div>`;
}

/* ---------- Activity (audit) log ---------- */
function ActivityPage() {
  const [q, setQ] = useState('');
  const [role, setRole] = useState('');
  const [page, setPage] = useState(1);
  const [{ loading, data }, reload] = useLoad(() => get(`/audit?page=${page}&size=15&q=${encodeURIComponent(q)}&role=${role}`), [page, q, role]);
  const pages = data ? Math.max(1, Math.ceil(data.total / 15)) : 1;
  const rc = { Admin: 'b-info', Student: 'b-ok', Invigilator: 'b-warn' };
  return html`<div>
    <${PageHeader} title="Activity Log" subtitle="Audit trail of sign-ins and every change made in the system">
      <input className="search" placeholder="Search user, action..." value=${q} onChange=${(e) => { setQ(e.target.value); setPage(1); }} />
      <select style=${{ width: 140 }} value=${role} onChange=${(e) => { setRole(e.target.value); setPage(1); }}><option value="">All roles</option><option>Admin</option><option>Student</option><option>Invigilator</option></select>
      <button className="btn sec" onClick=${reload}>Refresh</button></${PageHeader}>
    <div className="card"><div className="tablewrap">${loading && !data ? html`<${Spinner} />` : html`<table><thead><tr><th>When</th><th>User</th><th>Role</th><th>Action</th><th>Detail</th><th>Result</th></tr></thead>
      <tbody>${data.items.length === 0 ? html`<tr><td colSpan="6" className="empty">No activity recorded.</td></tr>` : data.items.map((a) => html`<tr key=${a.id}>
        <td style=${{ whiteSpace: 'nowrap' }}>${new Date(a.at + 'Z').toLocaleString('en-GB')}</td><td>${a.userName}</td><td>${a.role !== '-' ? html`<span className=${'badge ' + (rc[a.role] || '')}>${a.role}</span>` : '-'}</td>
        <td><b>${a.action}</b></td><td>${a.detail || ''}</td><td><span className=${'badge ' + (a.statusCode < 400 ? 'b-ok' : 'b-bad')}>${a.statusCode < 400 ? 'Success' : 'Failed'}</span></td></tr>`)}</tbody></table>`}</div>
      ${data ? html`<div className="pager"><span className="muted">${data.total} event(s)</span>
        <button className="btn sm sec" disabled=${page === 1} onClick=${() => setPage(page - 1)}>Prev</button><span>Page ${page} / ${pages}</span>
        <button className="btn sm sec" disabled=${page >= pages} onClick=${() => setPage(page + 1)}>Next</button></div>` : null}</div>
  </div>`;
}

/* ---------- Notifications ---------- */
function NotificationsPage({ onChanged }) {
  const [{ loading, data }, reload] = useLoad(() => get('/notifications'), []);
  const mark = async (id) => { await (id ? post(`/notifications/${id}/read`) : post('/notifications/read-all')); await reload(); onChanged(); };
  if (loading || !data) return html`<${Spinner} />`;
  return html`<div>
    <${PageHeader} title="Notifications" subtitle=${data.unread ? `${data.unread} unread` : 'You are all caught up'}>
      <button className="btn sec" disabled=${!data.unread} onClick=${() => mark(null)}>Mark all as read</button></${PageHeader}>
    <div className="card">${data.items.length === 0 ? html`<div className="empty">No notifications yet.</div>` : data.items.map((n) => html`<div key=${n.id} className=${'notif' + (n.isRead ? '' : ' unread')}>
      <div><b>${n.title}</b><div>${n.message}</div><div className="muted">${new Date(n.createdAt + 'Z').toLocaleString('en-GB')}</div></div>
      ${n.isRead ? null : html`<button className="btn sm sec" onClick=${() => mark(n.id)}>Mark read</button>`}</div>`)}</div>
  </div>`;
}

function NotificationBell({ count, onClick }) {
  return html`<button className="icon-btn" onClick=${onClick} title="Notifications" aria-label="Notifications">
    <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"><path d="M18 8a6 6 0 10-12 0c0 7-3 9-3 9h18s-3-2-3-9M13.7 21a2 2 0 01-3.4 0" /></svg>
    ${count > 0 ? html`<span className="dot">${count > 9 ? '9+' : count}</span>` : null}</button>`;
}

/* ---------- Global search (admin) ---------- */
function GlobalSearch({ go }) {
  const [q, setQ] = useState('');
  const [hits, setHits] = useState([]);
  const [open, setOpen] = useState(false);
  useEffect(() => {
    if (q.trim().length < 2) { setHits([]); return; }
    const t = setTimeout(() => get('/search?q=' + encodeURIComponent(q.trim())).then(setHits).catch(() => setHits([])), 250);
    return () => clearTimeout(t);
  }, [q]);
  const choose = (h) => { setOpen(false); setQ(''); go(h.page, h.type === 'Exam' ? h.id : undefined); };
  return html`<div className="gsearch">
    <input placeholder="Search students, courses, rooms, exams..." value=${q} onChange=${(e) => { setQ(e.target.value); setOpen(true); }} onFocus=${() => setOpen(true)} onBlur=${() => setTimeout(() => setOpen(false), 180)} />
    ${open && q.trim().length >= 2 ? html`<div className="gs-pop">${hits.length === 0 ? html`<div className="gs-empty">No matches</div>` : hits.map((h) => html`<button key=${h.type + h.id} onMouseDown=${() => choose(h)}>
      <span className="gs-type">${h.type}</span><b>${h.title}</b><small>${h.subtitle}</small></button>`)}</div>` : null}</div>`;
}

/* ---------- Profile & password ---------- */
function ProfilePage() {
  const toast = useToast();
  const [{ loading, data }] = useLoad(() => get('/me/profile'), []);
  const [f, setF] = useState({ cur: '', neu: '', conf: '' });
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  if (loading || !data) return html`<${Spinner} />`;
  const submit = async (e) => {
    e.preventDefault(); setErr('');
    if (f.neu !== f.conf) { setErr('New password and confirmation do not match.'); return; }
    setBusy(true);
    try { await post('/me/password', { currentPassword: f.cur, newPassword: f.neu }); toast('ok', 'Password changed. Use the new password next time you sign in.'); setF({ cur: '', neu: '', conf: '' }); }
    catch (x) { setErr(x.message); } finally { setBusy(false); }
  };
  const initials = data.name.split(' ').filter((w) => /^[A-Za-z]/.test(w)).slice(0, 2).map((w) => w[0]).join('').toUpperCase();
  return html`<div>
    <${PageHeader} title="My Profile" subtitle="Your account details and security settings" />
    <div className="grid two">
      <div className="card"><div className="profile-head"><div className="avatar">${initials}</div><div><h3 style=${{ margin: 0 }}>${data.name}</h3><span className="badge b-info">${data.subtitle}</span></div></div>
        <dl className="kv">${data.details.map((x) => html`<${React.Fragment} key=${x.label}><dt>${x.label}</dt><dd>${x.value}</dd><//>`)}</dl>
        <h3 style=${{ marginTop: 18 }}>At a glance</h3><div className="grid stats">${data.stats.map((x) => html`<div key=${x.label} className="stat"><div className="n">${x.value}</div><div className="l">${x.label}</div></div>`)}</div></div>
      <div className="card"><h3>Change password</h3>
        <form onSubmit=${submit}><label>Current password</label><input type="password" required value=${f.cur} onChange=${(e) => setF({ ...f, cur: e.target.value })} autoComplete="current-password" />
          <label>New password</label><input type="password" required minLength="8" value=${f.neu} onChange=${(e) => setF({ ...f, neu: e.target.value })} autoComplete="new-password" />
          <label>Confirm new password</label><input type="password" required value=${f.conf} onChange=${(e) => setF({ ...f, conf: e.target.value })} autoComplete="new-password" />
          <p className="muted">At least 8 characters, with a letter and a digit.</p>
          ${err ? html`<div className="badge b-bad" style=${{ whiteSpace: 'normal' }}>${err}</div>` : null}
          <div style=${{ marginTop: 12 }}><button className="btn" disabled=${busy}>${busy ? 'Saving...' : 'Update password'}</button></div></form></div>
    </div></div>`;
}
