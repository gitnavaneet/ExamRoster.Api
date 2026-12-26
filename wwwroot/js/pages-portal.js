/* Sign-in, student portal and invigilator portal */

function LoginPage({ onLogin }) {
  const [u, setU] = useState('');
  const [p, setP] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const submit = async (e) => {
    e.preventDefault(); setErr(''); setBusy(true);
    try { onLogin(await post('/auth/login', { username: u, password: p })); }
    catch (x) { setErr(x.message || 'Sign-in failed'); } finally { setBusy(false); }
  };
  return html`<div className="login-wrap">
    <form className="login-card" onSubmit=${submit}>
    <h1>Academic Examination & Roster Management System</h1><p>Sign in to continue</p>
    <label>Username</label>
    <input value=${u} onChange=${(e) => setU(e.target.value)} placeholder="Roll number, email or admin username" autoFocus required />
    <label>Password</label>
    <input type="password" value=${p} onChange=${(e) => setP(e.target.value)} required />
    ${err ? html`<div className="badge b-bad" style=${{ marginTop: 14, whiteSpace: 'normal' }}>${err}</div>` : null}
    <button className="btn" disabled=${busy}>${busy ? 'Signing in...' : 'Sign in'}</button>
  </form></div>`;
}

/* ---------- Student ---------- */
function MyExamsPage() {
  const [{ loading, data }] = useLoad(async () => ({ exams: await get('/me/student/exams'), me: await get('/me/student/profile') }), []);
  if (loading || !data) return html`<${Spinner} />`;
  const { exams, me } = data;
  return html`<div>
    <${PageHeader} title="My Exams" subtitle=${`Examination timetable and seat allotment for ${me.name} (${me.rollNo})`} />
    <div className="card"><div className="tablewrap"><table><thead><tr><th>Course</th><th>Date</th><th>Time</th><th>Room</th><th>Seat</th><th>Status</th></tr></thead>
      <tbody>${exams.length === 0 ? html`<tr><td colSpan="6" className="empty">You are not enrolled in any scheduled exam.</td></tr>` :
        exams.map((x) => html`<tr key=${x.examId}><td><b>${x.courseCode}</b><div className="muted">${x.courseTitle}</div></td>
          <td>${fmtDate(x.date)}</td><td>${x.slot}<div className="muted">${x.time}</div></td>
          <td>${x.room ? html`${x.room}<div className="muted">${x.building || ''}</div>` : '-'}</td><td>${x.seatNo ?? '-'}</td>
          <td><span className=${'badge ' + (x.seatNo ? 'b-ok' : 'b-info')}>${x.status}</span></td></tr>`)}</tbody></table></div></div>
  </div>`;
}

function HallTicketPage() {
  const [{ loading, data }] = useLoad(async () => ({ exams: await get('/me/student/exams'), me: await get('/me/student/profile') }), []);
  if (loading || !data) return html`<${Spinner} />`;
  const { exams, me } = data;
  const allotted = exams.filter((x) => x.seatNo);
  return html`<div>
    <${PageHeader} title="Hall Ticket" subtitle="Carry a printed copy and a photo ID to every examination">
      <button className="btn" disabled=${allotted.length === 0} onClick=${() => exportPdf('Hall Ticket - ' + me.rollNo)}>Print / Save as PDF</button></${PageHeader}>
    ${allotted.length === 0 ? html`<div className="card empty">Your hall ticket will be available once seats are allotted.</div>` : html`<div className="ticket">
      <div className="th"><h3>Academic Examination & Roster Management System</h3><div>Examination Hall Ticket</div></div>
      <dl><dt>Name</dt><dd>${me.name}</dd><dt>Roll number</dt><dd>${me.rollNo}</dd><dt>Batch</dt><dd>${me.batch || '-'}</dd></dl>
      <table><thead><tr><th>Course</th><th>Date</th><th>Time</th><th>Room</th><th>Seat</th></tr></thead>
        <tbody>${allotted.map((x) => html`<tr key=${x.examId}><td><b>${x.courseCode}</b> ${x.courseTitle}</td><td>${fmtDate(x.date)}</td><td>${x.time}</td>
          <td>${x.room}${x.building ? ', ' + x.building : ''}</td><td><b>${x.seatNo}</b></td></tr>`)}</tbody></table>
      <ol><li>Report to the examination hall 20 minutes before the start time.</li><li>Carry this hall ticket and a valid photo ID.</li>
        <li>Mobile phones and electronic devices are not permitted in the hall.</li></ol>
      <div className="sign-row"><span>Student signature</span><span>Controller of Examinations</span></div></div>`}
  </div>`;
}

/* ---------- Invigilator ---------- */
function MyDutiesPage({ go }) {
  const [{ loading, data }] = useLoad(() => get('/me/invigilator/duties'), []);
  if (loading || !data) return html`<${Spinner} />`;
  return html`<div>
    <${PageHeader} title="My Duties" subtitle="Your invigilation assignments" />
    <div className="card"><div className="tablewrap"><table><thead><tr><th>Date</th><th>Time</th><th>Course</th><th>Room</th><th>Students</th><th></th></tr></thead>
      <tbody>${data.length === 0 ? html`<tr><td colSpan="6" className="empty">No invigilation duties have been assigned to you yet.</td></tr>` :
        data.map((d) => html`<tr key=${d.examRoomId}><td>${fmtDate(d.date)}</td><td>${d.slot}<div className="muted">${d.time}</div></td>
          <td><b>${d.courseCode}</b><div className="muted">${d.courseTitle}</div></td><td>${d.room}<div className="muted">${d.building || ''}</div></td>
          <td>${d.students} / ${d.capacity}</td><td><button className="btn sm" onClick=${() => go('attendance', d.examRoomId)}>Seating & attendance</button></td></tr>`)}</tbody></table></div></div>
  </div>`;
}

function MyAvailabilityPage() {
  const toast = useToast();
  const [{ loading, data }, reload] = useLoad(() => get('/me/invigilator/unavailability'), []);
  const [f, setF] = useState({ date: '', slot: 'Morning', reason: '' });
  const add = async (e) => {
    e.preventDefault();
    try { await post('/me/invigilator/unavailability', { date: f.date, slot: f.slot, reason: f.reason || null }); toast('ok', 'You are marked unavailable for this slot'); setF({ ...f, date: '', reason: '' }); reload(); }
    catch (x) { toast('err', x.message, 'Not saved'); }
  };
  const remove = async (id) => {
    try { await del('/me/invigilator/unavailability/' + id); toast('ok', 'You are available again for this slot'); reload(); }
    catch (x) { toast('err', x.message, 'Not removed'); }
  };
  return html`<div>
    <${PageHeader} title="My Availability" subtitle="Tell the examination cell when you cannot invigilate. These slots are skipped during roster allocation" />
    <div className="card"><h3>Mark unavailable</h3>
      <form onSubmit=${add}><div className="row" style=${{ alignItems: 'flex-end' }}>
        <div><label>Date</label><input type="date" required value=${f.date} onChange=${(e) => setF({ ...f, date: e.target.value })} /></div>
        <div><label>Slot</label><select value=${f.slot} onChange=${(e) => setF({ ...f, slot: e.target.value })}>${SLOTS.map((s) => html`<option key=${s} value=${s}>${s} (${SLOT_TIME[s]})</option>`)}</select></div>
        <div><label>Reason</label><input value=${f.reason} maxLength="200" onChange=${(e) => setF({ ...f, reason: e.target.value })} /></div>
        <button className="btn">Mark unavailable</button></div></form></div>
    <div className="card"><h3>My unavailable slots</h3>
      ${loading || !data ? html`<${Spinner} />` : html`<div className="tablewrap"><table><thead><tr><th>Date</th><th>Slot</th><th>Reason</th><th></th></tr></thead><tbody>
        ${data.length === 0 ? html`<tr><td colSpan="4" className="empty">You are available on all dates.</td></tr>` : data.map((u) => html`<tr key=${u.id}>
          <td>${fmtDate(u.date)}</td><td>${u.slot}<div className="muted">${SLOT_TIME[u.slot]}</div></td><td>${u.reason || ''}</td>
          <td><button className="btn sm danger" onClick=${() => remove(u.id)}>Make available</button></td></tr>`)}</tbody></table></div>`}</div>
  </div>`;
}

