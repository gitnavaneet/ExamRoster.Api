/* Exam scheduling, roster, reports, dashboard, tests, architecture */

function ExamsPage({ go }) {
  const toast = useToast();
  const [{ loading, data }, reload] = useLoad(async () => ({ exams: await get('/exams'), courses: await get('/courses'), rooms: await get('/rooms') }), []);
  const [modal, setModal] = useState(null);
  const exams = data ? data.exams : [];
  const free = data ? data.courses.filter((c) => !exams.some((e) => e.courseId === c.id)) : [];

  const run = async (fn, okMsg, errTitle) => { try { const r = await fn(); if (okMsg) toast('ok', okMsg(r)); reload(); return r; } catch (e) { toast('err', e.message, errTitle || 'Blocked by validation'); } };

  return html`<div>
    <${PageHeader} title="Exam Schedule" subtitle="Define exam dates and time slots, then generate conflict-free rosters">
      <button className="btn" onClick=${() => setModal({ type: 'add' })} disabled=${free.length === 0}>+ Schedule Exam</button>
    </${PageHeader}>
    <div className="card"><div className="tablewrap">${loading ? html`<${Spinner} />` : html`<table>
      <thead><tr><th>#</th><th>Course</th><th>Date</th><th>Slot</th><th>Students</th><th>Seated</th><th>Rooms</th><th>Status</th><th>Actions</th></tr></thead>
      <tbody>${exams.length === 0 ? html`<tr><td colSpan="9" className="empty">No exams scheduled.</td></tr>` : exams.map((e) => html`<tr key=${e.id}>
        <td>${e.id}</td><td><b>${e.courseCode}</b><div className="muted">${e.courseTitle}</div></td><td>${fmtDate(e.date)}</td>
        <td>${e.slot}<div className="muted">${e.slotTime}</div></td><td>${e.enrolledStudents}</td><td>${e.seatedStudents}</td><td>${e.roomCount}</td>
        <td><${StatusBadge} s=${e.status} /></td>
        <td style=${{ whiteSpace: 'nowrap' }}>
          ${e.status === 'Allocated'
            ? html`<button className="btn sm sec" onClick=${() => setModal({ type: 'gen', exam: e, regenerate: true })}>Regenerate</button>`
            : html`<button className="btn sm ok" onClick=${() => setModal({ type: 'gen', exam: e, regenerate: e.status === 'Partial' })}>Generate</button>`}
          <button className="btn sm" onClick=${() => go('roster', e.id)}>Roster</button>
          <button className="btn sm sec" onClick=${() => setModal({ type: 'edit', exam: e })}>Edit</button>
          <button className="btn sm sec" disabled=${e.roomCount === 0} onClick=${() => setModal({ type: 'clear', exam: e })}>Clear</button>
          <button className="btn sm danger" onClick=${() => setModal({ type: 'del', exam: e })}>Delete</button></td></tr>`)}
      </tbody></table>`}</div></div>

    ${modal && modal.type === 'add' ? html`<${FormModal} title="Schedule Exam" submitLabel="Schedule" onClose=${() => setModal(null)}
      fields=${[{ key: 'courseId', label: 'Course', required: true, options: free.map((c) => ({ value: c.id, label: `${c.code} - ${c.title}` })) },
        { key: 'date', label: 'Exam date', type: 'date', required: true }, { key: 'slot', label: 'Time slot', required: true, options: SLOTS.map((s) => ({ value: s, label: `${s} (${SLOT_TIME[s]})` })) }]}
      initial=${{ courseId: '', date: '', slot: 'Morning' }}
      onSubmit=${async (v) => { await post('/exams', { courseId: Number(v.courseId), date: v.date, slot: v.slot }); toast('ok', 'Exam scheduled - no student clash detected'); reload(); }} />` : null}
    ${modal && modal.type === 'edit' ? html`<${FormModal} title=${'Reschedule ' + modal.exam.courseCode} submitLabel="Update" onClose=${() => setModal(null)}
      fields=${[{ key: 'date', label: 'Exam date', type: 'date', required: true }, { key: 'slot', label: 'Time slot', required: true, options: SLOTS.map((s) => ({ value: s, label: `${s} (${SLOT_TIME[s]})` })) }]}
      initial=${{ date: modal.exam.date, slot: modal.exam.slot }}
      onSubmit=${async (v) => { await put('/exams/' + modal.exam.id, { courseId: modal.exam.courseId, date: v.date, slot: v.slot }); toast('ok', 'Exam rescheduled'); reload(); }} />` : null}
    ${modal && modal.type === 'gen' ? html`<${GenerateModal} exam=${modal.exam} rooms=${data.rooms} regenerate=${modal.regenerate} onClose=${() => setModal(null)}
      onRun=${(body) => run(() => post(`/roster/exams/${modal.exam.id}/generate`, body), (r) => r.message, 'Roster not generated')} />` : null}
    ${modal && modal.type === 'clear' ? html`<${ConfirmModal} title="Clear roster" message=${`Remove all room bookings, seats and invigilator duties for ${modal.exam.courseCode}?`} onClose=${() => setModal(null)}
      onConfirm=${() => run(() => del('/roster/exams/' + modal.exam.id), () => 'Roster cleared')} />` : null}
    ${modal && modal.type === 'del' ? html`<${ConfirmModal} danger=${true} title="Delete exam" message=${`Delete the exam for ${modal.exam.courseCode} together with its roster?`} onClose=${() => setModal(null)}
      onConfirm=${() => run(() => del('/exams/' + modal.exam.id), () => 'Exam deleted')} />` : null}
  </div>`;
}

function GenerateModal({ exam, rooms, regenerate, onClose, onRun }) {
  const [auto, setAuto] = useState(true);
  const [sel, setSel] = useState([]);
  const [busy, setBusy] = useState(false);
  const toggle = (id) => setSel((p) => p.includes(id) ? p.filter((x) => x !== id) : [...p, id]);
  const total = rooms.filter((r) => sel.includes(r.id)).reduce((a, r) => a + r.capacity, 0);
  return html`<${Modal} title=${(regenerate ? 'Regenerate roster - ' : 'Generate roster - ') + exam.courseCode} subtitle=${`${exam.enrolledStudents} students, ${fmtDate(exam.date)} ${exam.slot}`} onClose=${onClose}>
    <label><input type="checkbox" style=${{ width: 'auto', marginRight: 8 }} checked=${auto} onChange=${(e) => setAuto(e.target.checked)} />Automatic room selection (best-fit, free rooms only)</label>
    ${!auto ? html`<div style=${{ marginTop: 8 }}>${rooms.map((r) => html`<label key=${r.id} style=${{ fontWeight: 400 }}>
      <input type="checkbox" style=${{ width: 'auto', marginRight: 8 }} checked=${sel.includes(r.id)} onChange=${() => toggle(r.id)} />${r.name} (${r.capacity} seats)</label>`)}
      <div className="muted">Selected capacity: ${total} / ${exam.enrolledStudents} students</div></div>` : null}
    <p className="muted">Rules enforced: room capacity, student non-overlap, room non-overlap, invigilator availability. The operation is atomic.</p>
    <div className="actions"><button className="btn sec" onClick=${onClose}>Cancel</button>
      <button className="btn ok" disabled=${busy || (!auto && sel.length === 0)} onClick=${async () => {
        setBusy(true); await onRun({ roomIds: auto ? null : sel, regenerate }); setBusy(false); onClose(); }}>${busy ? 'Working...' : 'Generate'}</button></div>
  </${Modal}>`;
}

function RosterPage({ examId, setExamId }) {
  const toast = useToast();
  const [{ loading, data }, reloadExams] = useLoad(async () => ({ exams: await get('/exams'), rooms: await get('/rooms'), invs: await get('/invigilators') }), []);
  const [roster, setRoster] = useState(null);
  const [rl, setRl] = useState(false);
  const [students, setStudents] = useState([]);
  const [tool, setTool] = useState({ bookRoom: '', bookInv: '', stuRoom: '', stu: '', invRoom: '', inv: '' });

  const loadRoster = useCallback(async () => {
    if (!examId) { setRoster(null); return; }
    setRl(true);
    try {
      const r = await get('/roster/exams/' + examId); setRoster(r);
      const exam = data && data.exams.find((e) => e.id === Number(examId));
      if (exam) setStudents(await get(`/courses/${exam.courseId}/students`));
    } catch (e) { toast('err', e.message); setRoster(null); } finally { setRl(false); }
  }, [examId, data]);
  useEffect(() => { loadRoster(); }, [loadRoster]);

  const act = async (fn, msg) => { try { await fn(); toast('ok', msg); await loadRoster(); reloadExams(); } catch (e) { toast('err', e.message, 'Blocked by validation'); } };
  const seated = roster ? new Set(roster.rooms.flatMap((r) => r.seats.map((s) => s.studentId))) : new Set();
  const unseated = students.filter((s) => !seated.has(s.id));

  return html`<div>
    <${PageHeader} title="Roster & Seating" subtitle="Seating plan and invigilation duty for a scheduled exam">
      ${roster ? html`<${DownloadButton} url=${`/reports/seating/${examId}.csv`} name=${`seating-exam-${examId}.csv`}>Download CSV</${DownloadButton}>
        <${PdfButton} title=${`Seating plan exam ${examId}`}>Print / PDF</${PdfButton}>` : null}
    </${PageHeader}>
    <div className="card"><label style=${{ marginTop: 0 }}>Select exam</label>
      <select style=${{ maxWidth: 480 }} value=${examId || ''} onChange=${(e) => setExamId(e.target.value ? Number(e.target.value) : null)}>
        <option value="">-- choose an exam --</option>${(data ? data.exams : []).map((e) => html`<option key=${e.id} value=${e.id}>${e.courseCode} - ${e.courseTitle} (${e.date}, ${e.slot}) [${e.status}]</option>`)}</select></div>
    ${loading || rl ? html`<${Spinner} />` : !roster ? html`<div className="card empty">Select an exam to view its roster.</div>` : html`
      <div className="grid stats" style=${{ marginBottom: 18 }}>
        <div className="stat"><div className="n">${roster.enrolledStudents}</div><div className="l">Enrolled</div></div>
        <div className="stat"><div className="n">${roster.seatedStudents}</div><div className="l">Seated</div></div>
        <div className="stat"><div className="n">${roster.rooms.length}</div><div className="l">Rooms</div></div>
        <div className="stat"><div className="n">${roster.date}</div><div className="l">${roster.slot} (${roster.slotTime})</div></div></div>
      ${roster.rooms.length === 0 ? html`<div className="card empty">No rooms allocated yet. Use <b>Generate</b> on the Exam Schedule page, or book rooms manually below.</div>` :
        roster.rooms.map((r) => html`<div className="roomcard" key=${r.examRoomId}>
          <header><div><b style=${{ fontSize: 16 }}>${r.roomName}</b> <span className="muted">${r.building || ''} - ${r.allocated}/${r.capacity} seats</span>
            <div>Invigilator: ${r.invigilatorName ? html`<b>${r.invigilatorName}</b>` : html`<span className="badge b-warn">Unassigned</span>`}</div></div>
            <${UtilBar} pct=${r.utilizationPercent} /></header>
          <${SeatMap} capacity=${r.capacity} seats=${r.seats} />
          <div className="legend-row"><span><i className="sw allocated"></i> Allocated</span><span><i className="sw empty"></i> Empty</span><span className="muted">Hover a seat for the student</span></div>
          <details style=${{ marginTop: 10 }}><summary className="muted" style=${{ cursor: 'pointer' }}>Seating list (${r.seats.length})</summary>
            <div className="tablewrap" style=${{ maxHeight: 260, overflow: 'auto' }}><table><thead><tr><th>Seat</th><th>Roll No</th><th>Name</th></tr></thead>
              <tbody>${r.seats.map((s) => html`<tr key=${s.seatNo}><td>${s.seatNo}</td><td>${s.rollNo}</td><td>${s.studentName}</td></tr>`)}</tbody></table></div></details>
        </div>`)}

      <div className="card no-print"><h3>Manual allocation tools</h3>
        <div className="grid two">
          <div><b>1. Book a room</b>
            <label>Room</label><select value=${tool.bookRoom} onChange=${(e) => setTool({ ...tool, bookRoom: e.target.value })}><option value="">-- room --</option>
              ${data.rooms.map((r) => html`<option key=${r.id} value=${r.id}>${r.name} (${r.capacity})</option>`)}</select>
            <label>Invigilator (optional)</label><select value=${tool.bookInv} onChange=${(e) => setTool({ ...tool, bookInv: e.target.value })}><option value="">-- none --</option>
              ${data.invs.map((i) => html`<option key=${i.id} value=${i.id}>${i.name}</option>`)}</select>
            <div style=${{ marginTop: 10 }}><button className="btn" disabled=${!tool.bookRoom} onClick=${() => act(() => post(`/roster/exams/${examId}/rooms`, { roomId: Number(tool.bookRoom), invigilatorId: tool.bookInv ? Number(tool.bookInv) : null }), 'Room booked')}>Book room</button></div></div>
          <div><b>2. Assign a student to a seat</b>
            <label>Booked room</label><select value=${tool.stuRoom} onChange=${(e) => setTool({ ...tool, stuRoom: e.target.value })}><option value="">-- room --</option>
              ${roster.rooms.map((r) => html`<option key=${r.roomId} value=${r.roomId}>${r.roomName} (${r.allocated}/${r.capacity})</option>`)}</select>
            <label>Unseated student</label><select value=${tool.stu} onChange=${(e) => setTool({ ...tool, stu: e.target.value })}><option value="">-- student --</option>
              ${unseated.map((s) => html`<option key=${s.id} value=${s.id}>${s.rollNo} - ${s.name}</option>`)}</select>
            <div style=${{ marginTop: 10 }}><button className="btn" disabled=${!tool.stuRoom || !tool.stu} onClick=${() => act(() => post(`/roster/exams/${examId}/students`, { studentId: Number(tool.stu), roomId: Number(tool.stuRoom) }), 'Student seated')}>Assign seat</button></div></div>
          <div><b>3. Assign / change invigilator</b>
            <label>Booked room</label><select value=${tool.invRoom} onChange=${(e) => setTool({ ...tool, invRoom: e.target.value })}><option value="">-- room --</option>
              ${roster.rooms.map((r) => html`<option key=${r.roomId} value=${r.roomId}>${r.roomName}</option>`)}</select>
            <label>Invigilator</label><select value=${tool.inv} onChange=${(e) => setTool({ ...tool, inv: e.target.value })}><option value="">-- invigilator --</option>
              ${data.invs.map((i) => html`<option key=${i.id} value=${i.id}>${i.name}</option>`)}</select>
            <div style=${{ marginTop: 10 }}><button className="btn" disabled=${!tool.invRoom || !tool.inv} onClick=${() => act(() => put(`/roster/exams/${examId}/invigilator`, { roomId: Number(tool.invRoom), invigilatorId: Number(tool.inv) }), 'Invigilator assigned')}>Assign invigilator</button></div></div>
        </div></div>`}
  </div>`;
}

function ReportsPage() {
  const [{ loading, data }] = useLoad(async () => ({ util: await get('/reports/utilization'), duties: await get('/reports/invigilation-duties') }), []);
  if (loading || !data) return html`<${Spinner} />`;
  const { util, duties } = data;
  return html`<div>
    <${PageHeader} title="Reports" subtitle="Room utilization and invigilation duty sheets">
      <${PdfButton} title="Examination reports">Export PDF</${PdfButton}>
      <${DownloadButton} url="/reports/utilization.csv" name="room-utilization.csv">Utilization CSV</${DownloadButton}>
      <${DownloadButton} url="/reports/invigilation-duties.csv" name="invigilation-duties.csv">Duty sheet CSV</${DownloadButton}>
    </${PageHeader}>
    <div className="card"><h3>Room utilization</h3><div className="formula">${util.formula}</div>
      <p>Overall: <b>${util.totalAllocated}</b> allocated / <b>${util.totalCapacity}</b> booked capacity = <b>${util.overallUtilizationPercent.toFixed(2)}%</b></p>
      <div className="tablewrap"><table><thead><tr><th>Date</th><th>Slot</th><th>Room</th><th>Course</th><th>Capacity</th><th>Allocated</th><th>Utilization</th></tr></thead>
        <tbody>${util.rows.length === 0 ? html`<tr><td colSpan="7" className="empty">No rosters generated yet.</td></tr>` : util.rows.map((r) => html`<tr key=${r.examRoomId}>
          <td>${fmtDate(r.date)}</td><td>${r.slot}</td><td>${r.roomName}</td><td>${r.courseCode}</td><td>${r.capacity}</td><td>${r.allocated}</td><td><${UtilBar} pct=${r.utilizationPercent} /></td></tr>`)}</tbody></table></div></div>
    <div className="card"><h3>Slot load</h3><div className="tablewrap"><table><thead><tr><th>Date</th><th>Slot</th><th>Rooms used</th><th>Allocated</th><th>Booked capacity</th><th>Booked util.</th><th>Campus capacity</th><th>Campus util.</th></tr></thead>
      <tbody>${util.slots.length === 0 ? html`<tr><td colSpan="8" className="empty">No data.</td></tr>` : util.slots.map((s, i) => html`<tr key=${i}><td>${fmtDate(s.date)}</td><td>${s.slot}</td><td>${s.roomsUsed}</td>
        <td>${s.allocated}</td><td>${s.bookedCapacity}</td><td>${s.bookedUtilizationPercent.toFixed(2)}%</td><td>${s.campusCapacity}</td><td>${s.campusUtilizationPercent.toFixed(2)}%</td></tr>`)}</tbody></table></div></div>
    <div className="card"><h3>Invigilation duty sheet</h3><div className="tablewrap"><table><thead><tr><th>Invigilator</th><th>Department</th><th>Date</th><th>Slot</th><th>Time</th><th>Room</th><th>Course</th></tr></thead>
      <tbody>${duties.length === 0 ? html`<tr><td colSpan="7" className="empty">No duties assigned yet.</td></tr>` : duties.map((d, i) => html`<tr key=${i}><td>${d.invigilatorName}</td><td>${d.department || ''}</td>
        <td>${fmtDate(d.date)}</td><td>${d.slot}</td><td>${d.slotTime}</td><td>${d.roomName}</td><td>${d.courseCode}</td></tr>`)}</tbody></table></div></div>
  </div>`;
}

