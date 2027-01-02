import { useCallback, useEffect, useState } from 'react';
import { clearSession, getSession, UNAUTHORIZED_EVENT, type Session } from './api/client';
import LoginPage from './pages/LoginPage';
import WeekCalendarPage from './pages/WeekCalendarPage';
import AuditPage from './pages/AuditPage';
import ReportsPage from './pages/ReportsPage';
import RemindersPage from './pages/RemindersPage';
import AppointmentsPage from './pages/AppointmentsPage';

type Tab = 'calendar' | 'appointments' | 'reminders' | 'audit' | 'reports';

export default function App() {
  // Restore from storage on refresh. Previously session started null while a
  // token existed in localStorage, so sign-out called setSession(null) with no
  // state change, React skipped the re-render, and the page never changed.
  const [session, setSession] = useState<Session | null>(() => getSession());
  const [tab, setTab] = useState<Tab>('calendar');

  const signOut = useCallback(() => {
    clearSession();
    setSession(null);
    setTab('calendar');
  }, []);

  useEffect(() => {
    window.addEventListener(UNAUTHORIZED_EVENT, signOut);
    return () => window.removeEventListener(UNAUTHORIZED_EVENT, signOut);
  }, [signOut]);

  if (!session) return <LoginPage onLogin={setSession} />;

  return (
    <>
      <nav className="nav" aria-label="Primary">
        <span className="brand"><span className="brand-mark" aria-hidden="true">+</span><span>CareSlot<small>Appointment scheduling</small></span></span>
        <button className="btn-tab" aria-current={tab === 'calendar' ? 'page' : undefined} onClick={() => setTab('calendar')}>Week calendar</button>
        <button className="btn-tab" aria-current={tab === 'appointments' ? 'page' : undefined} onClick={() => setTab('appointments')}>Appointments</button>
        <button className="btn-tab" aria-current={tab === 'reminders' ? 'page' : undefined} onClick={() => setTab('reminders')}>Reminders</button>
        <button className="btn-tab" aria-current={tab === 'audit' ? 'page' : undefined} onClick={() => setTab('audit')}>Audit</button>
        <button className="btn-tab" aria-current={tab === 'reports' ? 'page' : undefined} onClick={() => setTab('reports')}>Reports</button>
        <span className="spacer" />
        <span className="user-chip">{session.displayName} · {session.role}</span>
        <button className="btn-ghost" onClick={signOut}>Sign out</button>
      </nav>
      {tab === 'calendar' && <WeekCalendarPage role={session.role} />}
      {tab === 'appointments' && <AppointmentsPage role={session.role} />}
      {tab === 'reminders' && <RemindersPage />}
      {tab === 'audit' && <AuditPage />}
      {tab === 'reports' && <ReportsPage />}
    </>
  );
}
