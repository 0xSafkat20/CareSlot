import { useState } from 'react';
import { getToken, setToken, type Session } from './api/client';
import LoginPage from './pages/LoginPage';
import WeekCalendarPage from './pages/WeekCalendarPage';
import AuditPage from './pages/AuditPage';
import ReportsPage from './pages/ReportsPage';
import RemindersPage from './pages/RemindersPage';

type Tab = 'calendar' | 'reminders' | 'audit' | 'reports';

export default function App() {
  const [session, setSession] = useState<Session | null>(null);
  const [tab, setTab] = useState<Tab>('calendar');
  const signedIn = session !== null || getToken() !== null;

  if (!signedIn) return <LoginPage onLogin={setSession} />;

  return (
    <>
      <nav className="nav" aria-label="Primary">
        <span className="brand"><span className="brand-mark" aria-hidden="true">+</span><span>CareSlot<small>Appointment scheduling</small></span></span>
        <button className="btn-tab" aria-current={tab === 'calendar' ? 'page' : undefined} onClick={() => setTab('calendar')}>Week calendar</button>
        <button className="btn-tab" aria-current={tab === 'reminders' ? 'page' : undefined} onClick={() => setTab('reminders')}>Reminders</button>
        <button className="btn-tab" aria-current={tab === 'audit' ? 'page' : undefined} onClick={() => setTab('audit')}>Audit</button>
        <button className="btn-tab" aria-current={tab === 'reports' ? 'page' : undefined} onClick={() => setTab('reports')}>Reports</button>
        <span className="spacer" />
        {session && <span className="user-chip">{session.displayName} · {session.role}</span>}
        <button className="btn-ghost" onClick={() => { setToken(null); setSession(null); }}>Sign out</button>
      </nav>
      {tab === 'calendar' && <WeekCalendarPage />}
      {tab === 'reminders' && <RemindersPage />}
      {tab === 'audit' && <AuditPage />}
      {tab === 'reports' && <ReportsPage />}
    </>
  );
}
