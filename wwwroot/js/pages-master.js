/* Master data pages: Students, Courses, Rooms, Invigilators */

function CrudPage({ title, subtitle, endpoint, name, columns, fields, blank, numeric = [], extra, extraHeader }) {
  const toast = useToast();
  const [{ loading, data }, reload] = useLoad(() => get(endpoint), [endpoint]);
  const [q, setQ] = useState('');
  const [modal, setModal] = useState(null);

  const rows = useMemo(() => {
    const all = data || [];
    if (!q.trim()) return all;
    const s = q.toLowerCase();
    return all.filter((r) => Object.values(r).some((v) => v != null && String(v).toLowerCase().includes(s)));
  }, [data, q]);

  const t = useTable(rows, 10, 'id');

  const payload = (v) => {
    const o = { ...v };
    numeric.forEach((k) => { o[k] = Number(o[k]); });
    Object.keys(o).forEach((k) => { if (o[k] === '') o[k] = null; });
    fields.filter((f) => f.required).forEach((f) => { if (o[f.key] == null) o[f.key] = ''; });
    return o;
  };

  return html`<div>
    <${PageHeader} title=${title} subtitle=${subtitle}>
      <input className="search" placeholder="Search..." value=${q} onChange=${(e) => setQ(e.target.value)} />
      ${extraHeader ? extraHeader(reload) : null}
      <button className="btn" onClick=${() => setModal({ type: 'add' })}>+ Add ${name}</button>
    </${PageHeader}>
    <div className="card"><div className="tablewrap">
      ${loading ? html`<${Spinner} />` : html`<table>
        <thead><tr><${SortTh} t=${t} k="id">#</${SortTh}>${columns.map((c) => html`<${SortTh} key=${c.key} t=${t} k=${c.key}>${c.label}</${SortTh}>`)}<th>Actions</th></tr></thead>
        <tbody>${rows.length === 0 ? html`<tr><td colSpan=${columns.length + 2} className="empty">No records found.</td></tr>` :
          t.rows.map((r) => html`<tr key=${r.id}><td>${r.id}</td>
            ${columns.map((c) => html`<td key=${c.key}>${c.render ? c.render(r) : r[c.key] ?? ''}</td>`)}
            <td>${extra ? extra(r, setModal) : null}
              <button className="btn sm sec" onClick=${() => setModal({ type: 'edit', row: r })}>Edit</button>
              <button className="btn sm danger" onClick=${() => setModal({ type: 'del', row: r })}>Delete</button></td></tr>`)}
        </tbody></table>`}
    </div>${!loading ? html`<${Pager} t=${t} />` : null}</div>

    ${modal && modal.type === 'add' ? html`<${FormModal} title=${'Add ' + name} fields=${fields} initial=${blank} submitLabel="Create"
      onClose=${() => setModal(null)} onSubmit=${async (v) => { await post(endpoint, payload(v)); toast('ok', name + ' created'); reload(); }} />` : null}
    ${modal && modal.type === 'edit' ? html`<${FormModal} title=${'Edit ' + name} fields=${fields} initial=${modal.row} submitLabel="Update"
      onClose=${() => setModal(null)} onSubmit=${async (v) => { await put(endpoint + '/' + modal.row.id, payload(v)); toast('ok', name + ' updated'); reload(); }} />` : null}
    ${modal && modal.type === 'del' ? html`<${ConfirmModal} danger=${true} title=${'Delete ' + name} message=${'Delete record #' + modal.row.id + '? This cannot be undone.'}
      onClose=${() => setModal(null)} onConfirm=${async () => { try { await del(endpoint + '/' + modal.row.id); toast('ok', name + ' deleted'); reload(); } catch (e) { toast('err', e.message, 'Delete blocked'); } }} />` : null}
    ${modal && modal.type === 'custom' ? modal.render(() => setModal(null), reload) : null}
  </div>`;
}

function EnrollModal({ student, onClose, onChanged }) {
  const toast = useToast();
  const [{ loading, data }, reload] = useLoad(async () => ({ mine: await get(`/students/${student.id}/courses`), all: await get('/courses') }), [student.id]);
  const [sel, setSel] = useState('');
  const mine = data ? data.mine : [];
  const available = data ? data.all.filter((c) => !mine.some((m) => m.id === c.id)) : [];
  const act = async (fn, msg) => { try { await fn(); toast('ok', msg); await reload(); onChanged(); } catch (e) { toast('err', e.message, 'Not allowed'); } };
  return html`<${Modal} title=${'Enrollments - ' + student.name} subtitle=${student.rollNo} onClose=${onClose}>
    ${loading ? html`<${Spinner} />` : html`
      <table style=${{ marginTop: 12 }}><thead><tr><th>Code</th><th>Course</th><th></th></tr></thead><tbody>
        ${mine.length === 0 ? html`<tr><td colSpan="3" className="empty">Not enrolled in any course.</td></tr>` : mine.map((c) => html`<tr key=${c.id}><td>${c.code}</td><td>${c.title}</td>
          <td><button className="btn sm danger" onClick=${() => act(() => del(`/students/${student.id}/courses/${c.id}`), 'Enrollment removed')}>Remove</button></td></tr>`)}
      </tbody></table>
      <label>Enrol in another course</label>
      <div className="row"><select style=${{ width: 300 }} value=${sel} onChange=${(e) => setSel(e.target.value)}><option value="">-- select course --</option>
        ${available.map((c) => html`<option key=${c.id} value=${c.id}>${c.code} - ${c.title}</option>`)}</select>
        <button className="btn" disabled=${!sel} onClick=${() => act(() => post(`/students/${student.id}/courses/${sel}`), 'Enrolled').then(() => setSel(''))}>Enrol</button></div>`}
    <div className="actions"><button className="btn sec" onClick=${onClose}>Close</button></div></${Modal}>`;
}

function CourseStudentsModal({ course, onClose }) {
  const [{ loading, data }] = useLoad(() => get(`/courses/${course.id}/students`), [course.id]);
  return html`<${Modal} title=${'Enrolled students - ' + course.code} subtitle=${course.title} onClose=${onClose} wide=${true}>
    ${loading ? html`<${Spinner} />` : html`<div className="tablewrap" style=${{ maxHeight: 400, overflow: 'auto' }}><table><thead><tr><th>Roll No</th><th>Name</th><th>Batch</th></tr></thead>
      <tbody>${data.map((s) => html`<tr key=${s.id}><td>${s.rollNo}</td><td>${s.name}</td><td>${s.batch || ''}</td></tr>`)}</tbody></table></div>
      <div className="muted" style=${{ marginTop: 8 }}>${data.length} student(s)</div>`}
    <div className="actions"><button className="btn sec" onClick=${onClose}>Close</button></div></${Modal}>`;
}

function UnavailabilityModal({ inv, onClose }) {
  const toast = useToast();
  const [{ loading, data }, reload] = useLoad(() => get(`/invigilators/${inv.id}/unavailability`), [inv.id]);
  const [f, setF] = useState({ date: '', slot: 'Morning', reason: '' });
  const add = async (e) => {
    e.preventDefault();
    try { await post(`/invigilators/${inv.id}/unavailability`, { date: f.date, slot: f.slot, reason: f.reason || null }); toast('ok', 'Unavailability recorded'); setF({ ...f, date: '', reason: '' }); reload(); }
    catch (x) { toast('err', x.message, 'Not saved'); }
  };
  return html`<${Modal} title=${'Availability - ' + inv.name} subtitle="Dates/slots on which this invigilator cannot be assigned duty" onClose=${onClose}>
    ${loading ? html`<${Spinner} />` : html`<table style=${{ marginTop: 12 }}><thead><tr><th>Date</th><th>Slot</th><th>Reason</th><th></th></tr></thead><tbody>
      ${data.length === 0 ? html`<tr><td colSpan="4" className="empty">Available on all dates.</td></tr>` : data.map((u) => html`<tr key=${u.id}><td>${fmtDate(u.date)}</td><td>${u.slot}</td><td>${u.reason || ''}</td>
        <td><button className="btn sm danger" onClick=${async () => { await del('/invigilators/unavailability/' + u.id); reload(); }}>Remove</button></td></tr>`)}</tbody></table>`}
    <form onSubmit=${add}><div className="row" style=${{ alignItems: 'flex-end' }}>
      <div><label>Date</label><input type="date" required value=${f.date} onChange=${(e) => setF({ ...f, date: e.target.value })} /></div>
      <div><label>Slot</label><select value=${f.slot} onChange=${(e) => setF({ ...f, slot: e.target.value })}>${SLOTS.map((s) => html`<option key=${s}>${s}</option>`)}</select></div>
      <div><label>Reason</label><input value=${f.reason} onChange=${(e) => setF({ ...f, reason: e.target.value })} /></div>
      <button className="btn">Add</button></div></form>
    <div className="actions"><button className="btn sec" onClick=${onClose}>Close</button></div></${Modal}>`;
}

function StudentsPage() {
  return html`<${CrudPage} title="Students" subtitle="Student master records and course enrollments" endpoint="/students" name="Student"
    columns=${[{ key: 'rollNo', label: 'Roll No' }, { key: 'name', label: 'Name' }, { key: 'email', label: 'Email' }, { key: 'batch', label: 'Batch' }]}
    fields=${[{ key: 'rollNo', label: 'Roll No', required: true, maxLength: 30 }, { key: 'name', label: 'Full name', required: true, maxLength: 100 },
      { key: 'email', label: 'Email', type: 'email', maxLength: 150 }, { key: 'batch', label: 'Batch', maxLength: 60 }]}
    blank=${{ rollNo: '', name: '', email: '', batch: '' }}
    extra=${(r, setModal) => html`<button className="btn sm" onClick=${() => setModal({ type: 'custom', render: (close, reload) => html`<${EnrollModal} student=${r} onClose=${close} onChanged=${reload} />` })}>Courses</button>`} />`;
}

function CoursesPage() {
  return html`<${CrudPage} title="Courses" subtitle="Course catalogue" endpoint="/courses" name="Course"
    columns=${[{ key: 'code', label: 'Code' }, { key: 'title', label: 'Title' }, { key: 'credits', label: 'Credits' }]}
    fields=${[{ key: 'code', label: 'Course code', required: true, maxLength: 20 }, { key: 'title', label: 'Title', required: true, maxLength: 150 },
      { key: 'credits', label: 'Credits', type: 'number', min: 1, max: 10, required: true }]}
    blank=${{ code: '', title: '', credits: 3 }} numeric=${['credits']}
    extra=${(r, setModal) => html`<button className="btn sm" onClick=${() => setModal({ type: 'custom', render: (close) => html`<${CourseStudentsModal} course=${r} onClose=${close} />` })}>Students</button>`} />`;
}

function RoomsPage() {
  return html`<${CrudPage} title="Rooms" subtitle="Examination halls and seating capacity" endpoint="/rooms" name="Room"
    columns=${[{ key: 'name', label: 'Room' }, { key: 'building', label: 'Building' }, { key: 'capacity', label: 'Capacity (seats)' }]}
    fields=${[{ key: 'name', label: 'Room name', required: true, maxLength: 40 }, { key: 'building', label: 'Building', maxLength: 60 },
      { key: 'capacity', label: 'Capacity', type: 'number', min: 1, max: 2000, required: true }]}
    blank=${{ name: '', building: '', capacity: 30 }} numeric=${['capacity']} />`;
}

function InvigilatorsPage() {
  return html`<${CrudPage} title="Invigilators" subtitle="Faculty available for invigilation duty" endpoint="/invigilators" name="Invigilator"
    columns=${[{ key: 'name', label: 'Name' }, { key: 'email', label: 'Email' }, { key: 'department', label: 'Department' }]}
    fields=${[{ key: 'name', label: 'Name', required: true, maxLength: 100 }, { key: 'email', label: 'Email', type: 'email', maxLength: 150 }, { key: 'department', label: 'Department', maxLength: 80 }]}
    blank=${{ name: '', email: '', department: '' }}
    extra=${(r, setModal) => html`<button className="btn sm" onClick=${() => setModal({ type: 'custom', render: (close) => html`<${UnavailabilityModal} inv=${r} onClose=${close} />` })}>Availability</button>`} />`;
}
