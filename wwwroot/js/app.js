/* Application shell: role-based navigation and routing */
const NAV = {
  Admin: [
    { id: 'dashboard', label: 'Dashboard' },
    { id: 'calendar', label: 'Exam Calendar' },
    { grp: 'Master Data' },
    { id: 'students', label: 'Students' },
    { id: 'courses', label: 'Courses' },
    { id: 'rooms', label: 'Exam Rooms' },
    { id: 'invigilators', label: 'Invigilators' },
    { grp: 'Examination' },
    { id: 'exams', label: 'Exam Schedule' },
    { id: 'roster', label: 'Roster Allocation' },
    { id: 'simulator', label: 'What-if Simulator' },
    { grp: 'Insights' },
    { id: 'reports', label: 'Reports' },
    { id: 'conflicts', label: 'Conflict Report' },
    { grp: 'Administration' },
    { id: 'activity', label: 'Activity Log' },
  ],
  Student: [
    { id: 'myexams', label: 'My Exams' },
    { id: 'ticket', label: 'Hall Ticket' },
  ],
  Invigilator: [
    { id: 'duties', label: 'My Duties' },
    { id: 'availability', label: 'My Availability' },
    { id: 'attendance', label: 'Seating & Attendance' },
  ],
};
const HOME = { Admin: 'dashboard', Student: 'myexams', Invigilator: 'duties' };

const ACCOUNT = [{ grp: 'Account' }, { id: 'notifications', label: 'Notifications' }, { id: 'profile', label: 'My Profile' }];

function Shell({ auth, onSignOut }) {
  const items = [...(NAV[auth.role] || []), ...ACCOUNT];
  const allowed = items.filter((i) => i.id).map((i) => i.id);
  const fromHash = () => { const h = location.hash.replace('#', ''); return allowed.includes(h) ? h : HOME[auth.role]; };
  const [page, setPage] = useState(fromHash);
  const [examId, setExamId] = useState(null);
  const [dutyId, setDutyId] = useState(null);
  const [toasts, setToasts] = useState([]);
  const [unread, setUnread] = useState(0);

  const refreshUnread = useCallback(() => get('/notifications').then((r) => setUnread(r.unread)).catch(() => {}), []);
  useEffect(() => { refreshUnread(); const t = setInterval(refreshUnread, 30000); return () => clearInterval(t); }, [refreshUnread]);
  useEffect(() => { refreshUnread(); }, [page]);

  const toast = useCallback((type, msg, title) => {
    const id = Math.random();
    setToasts((t) => [...t, { id, type, msg, title }]);
    setTimeout(() => setToasts((t) => t.filter((x) => x.id !== id)), 5000);
  }, []);

  const go = (p, ref) => {
    if (p === 'attendance') setDutyId(ref ?? null); else if (ref !== undefined) setExamId(ref);
    setPage(p); location.hash = p;
  };
  useEffect(() => {
    const h = () => setPage(fromHash());
    window.addEventListener('hashchange', h);
    return () => window.removeEventListener('hashchange', h);
  }, []);

  const views = {
    dashboard: () => html`<${DashboardPage} go=${go} />`,
    students: () => html`<${StudentsPage} />`,
    courses: () => html`<${CoursesPage} />`,
    rooms: () => html`<${RoomsPage} />`,
    invigilators: () => html`<${InvigilatorsPage} />`,
    exams: () => html`<${ExamsPage} go=${go} />`,
    roster: () => html`<${RosterPage} examId=${examId} setExamId=${setExamId} />`,
    reports: () => html`<${ReportsPage} />`,
    calendar: () => html`<${CalendarPage} go=${go} />`,
    conflicts: () => html`<${ConflictsPage} go=${go} />`,
    simulator: () => html`<${SimulatorPage} go=${go} />`,
    activity: () => html`<${ActivityPage} />`,
    notifications: () => html`<${NotificationsPage} onChanged=${refreshUnread} />`,
    profile: () => html`<${ProfilePage} />`,
    myexams: () => html`<${MyExamsPage} />`,
    ticket: () => html`<${HallTicketPage} />`,
    duties: () => html`<${MyDutiesPage} go=${go} />`,
    availability: () => html`<${MyAvailabilityPage} />`,
    attendance: () => html`<${AttendancePage} dutyId=${dutyId} go=${go} />`,
  };

  return html`<${ToastCtx.Provider} value=${toast}>
    <div className="layout">
      <aside className="sidebar">
        <div className="brand"><h1>Academic Examination & Roster Management System</h1></div>
        <nav className="nav">
          ${items.map((i, n) => i.grp
            ? html`<div key=${'g' + n} className="grp">${i.grp}</div>`
            : html`<button key=${i.id} className=${page === i.id ? 'active' : ''} onClick=${() => go(i.id)}>${i.label}</button>`)}
        </nav>
        <div className="sidefoot"><b>${auth.name}</b>${auth.subtitle}<br /><button onClick=${onSignOut}>Sign out</button></div>
      </aside>
      <div className="content">
        <header className="appbar no-print">
          ${auth.role === 'Admin' ? html`<${GlobalSearch} go=${go} />` : html`<div className="appbar-title">${auth.role} Portal</div>`}
          <div className="appbar-right"><${NotificationBell} count=${unread} onClick=${() => go('notifications')} />
            <button className="userchip" onClick=${() => go('profile')}><span className="avatar sm">${auth.name.split(' ').filter((w) => /^[A-Za-z]/.test(w)).slice(0, 2).map((w) => w[0]).join('').toUpperCase()}</span>
              <span>${auth.name}<small>${auth.role}</small></span></button></div></header>
        <main className="main">${(views[page] || views[HOME[auth.role]])()}</main>
      </div>
    </div>
    <${Toasts} items=${toasts} />
  <//>`;
}

function App() {
  const [auth, setAuth] = useState(Auth.get());
  useEffect(() => {
    const h = () => setAuth(null);
    window.addEventListener('ers-signout', h);
    return () => window.removeEventListener('ers-signout', h);
  }, []);
  const signOut = () => { Auth.clear(); location.hash = ''; setAuth(null); };
  if (!auth) return html`<${LoginPage} onLogin=${(a) => { Auth.set(a); location.hash = ''; setAuth(a); }} />`;
  return html`<${Shell} key=${auth.token} auth=${auth} onSignOut=${signOut} />`;
}

ReactDOM.createRoot(document.getElementById('root')).render(html`<${App} />`);
