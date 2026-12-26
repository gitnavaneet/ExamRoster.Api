/* Invigilator attendance marking */

function AttendancePage({ dutyId, go }) {
  const toast = useToast();
  const [{ loading, data }, , setData] = useLoadable(() => (dutyId ? get('/me/invigilator/duties/' + dutyId) : Promise.resolve(null)), [dutyId]);
  const [view, setView] = useState('map');
  const [busy, setBusy] = useState(false);
  if (!dutyId) return html`<div className="card empty">Select a duty from <a href="#duties" onClick=${() => go('duties')}>My Duties</a>.</div>`;
  if (loading || !data) return html`<${Spinner} />`;
  const { duty: d, students } = data;
  const count = (s) => students.filter((x) => x.status === s).length;
  const present = count('Present'), absent = count('Absent'), pending = count('Pending');
  const mark = async (studentId, status) => {
    setBusy(true);
    try { setData(await post(`/me/invigilator/duties/${dutyId}/attendance`, { studentId, status })); }
    catch (e) { toast('err', e.message, 'Not saved'); } finally { setBusy(false); }
  };
  const next = (s) => (s.status === 'Present' ? 'Absent' : 'Present');
  return html`<div>
    <${PageHeader} title="Seating & Attendance" subtitle=${`${d.courseCode} - ${d.courseTitle}`}>
      <button className="btn sec" onClick=${() => go('duties')}>Back</button>
      <${PdfButton} title=${`Attendance sheet ${d.courseCode} ${d.room}`}>Print / PDF</${PdfButton}></${PageHeader}>
    <div className="grid stats" style=${{ marginBottom: 18 }}>
      <div className="stat"><div className="n">${students.length}</div><div className="l">Allotted</div></div>
      <div className="stat" style=${{ borderTopColor: '#2f9e8f' }}><div className="n">${present}</div><div className="l">Present</div></div>
      <div className="stat" style=${{ borderTopColor: '#c8554f' }}><div className="n">${absent}</div><div className="l">Absent</div></div>
      <div className="stat" style=${{ borderTopColor: '#9fb3c8' }}><div className="n">${pending}</div><div className="l">Not marked</div></div></div>
    <div className="card"><div className="ticket" style=${{ border: 0, padding: 0, marginBottom: 12 }}><dl>
      <dt>Date</dt><dd>${fmtDate(d.date)}</dd><dt>Time</dt><dd>${d.slot} (${d.time})</dd><dt>Room</dt><dd>${d.room}${d.building ? ', ' + d.building : ''}</dd></dl></div>
      <div className="row no-print" style=${{ marginBottom: 12 }}>
        <button className=${'btn sm ' + (view === 'map' ? '' : 'sec')} onClick=${() => setView('map')}>Seat map</button>
        <button className=${'btn sm ' + (view === 'list' ? '' : 'sec')} onClick=${() => setView('list')}>List</button>
        <span style=${{ flex: 1 }}></span>
        <button className="btn sm ok" disabled=${busy} onClick=${() => mark(null, 'Present')}>Mark all present</button>
        <button className="btn sm danger" disabled=${busy} onClick=${() => mark(null, 'Absent')}>Mark all absent</button></div>
      ${view === 'map' ? html`<div className="no-print"><p className="muted">Click a seat to toggle Present / Absent.</p>
        <${SeatMap} capacity=${d.capacity} seats=${students.map((s) => ({ ...s, studentName: s.name }))} onSeat=${(s) => mark(s.studentId, next(s))} />
        <div className="legend-row"><span><i className="sw allocated"></i> Not marked</span><span><i className="sw present"></i> Present</span><span><i className="sw absent"></i> Absent</span><span><i className="sw empty"></i> Empty</span></div></div>` : null}
      <div className=${view === 'map' ? 'print-only' : ''}><table><thead><tr><th>Seat</th><th>Roll no</th><th>Name</th><th>Batch</th><th>Status</th><th className="no-print"></th><th className="print-only">Signature</th></tr></thead>
        <tbody>${students.map((s) => html`<tr key=${s.rollNo}><td><b>${s.seatNo}</b></td><td>${s.rollNo}</td><td>${s.name}</td><td>${s.batch || ''}</td>
          <td><span className=${'badge ' + (s.status === 'Present' ? 'b-ok' : s.status === 'Absent' ? 'b-bad' : 'b-info')}>${s.status === 'Pending' ? 'Not marked' : s.status}</span></td>
          <td className="no-print"><button className="btn sm ok" disabled=${busy || s.status === 'Present'} onClick=${() => mark(s.studentId, 'Present')}>Present</button>
            <button className="btn sm danger" disabled=${busy || s.status === 'Absent'} onClick=${() => mark(s.studentId, 'Absent')}>Absent</button></td>
          <td className="print-only" style=${{ width: 150 }}></td></tr>`)}</tbody></table></div>
      <div className="sign-row"><span>Invigilator signature</span><span>Date</span></div></div>
  </div>`;
}
