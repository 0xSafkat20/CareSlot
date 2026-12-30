import { useState } from 'react';
import { getToken, setToken, type Session } from './api/client';
import LoginPage from './pages/LoginPage';
import WeekCalendarPage from './pages/WeekCalendarPage';
import AuditPage from './pages/AuditPage';
import ReportsPage from './pages/ReportsPage';

type Tab = 'calendar' | 'audit' | 'reports';

export default function App() {
  const [session, setSession] = useState<Session | null>(null);
  const [tab, setTab] = useState<Tab>('calendar');
  const signedIn = session !== null || getToken() !== null;

  if (!signedIn) return <LoginPage onLogin={setSession} />;

  return (
    <>
      <nav className="nav">
        <strong>CareSlot</strong>
        <button onClick={() => setTab('calendar')}>Week calendar</button>
        <button onClick={() => setTab('audit')}>Audit</button>
        <button onClick={() => setTab('reports')}>Reports</button>
        <span className="muted">{session ? `${session.displayName} (${session.role})` : ''}</span>
        <button onClick={() => { setToken(null); setSession(null); }}>Sign out</button>
      </nav>
      {tab === 'calendar' && <WeekCalendarPage />}
      {tab === 'audit' && <AuditPage />}
      {tab === 'reports' && <ReportsPage />}
    </>
  );
}
