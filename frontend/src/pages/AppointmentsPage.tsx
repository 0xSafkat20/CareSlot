import { useCallback, useEffect, useState } from 'react';
import {
  api, type AppointmentListItem, type Doctor, type PagedAppointments,
} from '../api/client';
import VisitNoteEditor from '../components/VisitNoteEditor';
import ReschedulePanel from '../components/ReschedulePanel';
import WaitlistPanel from '../components/WaitlistPanel';

const STATUSES = ['Held', 'Confirmed', 'Cancelled', 'Expired', 'Completed', 'NoShow'];
const PAGE_SIZE = 10;
const canView = (role: string) =>
  role === 'Admin' || role === 'Receptionist' || role === 'Doctor';

/**
 * Appointments list + search: find a patient by name/phone, filter by date,
 * doctor and status, page through results, and reopen the visit note for a
 * confirmed/completed appointment. The API scopes Doctors to their own
 * appointments and excludes Viewer (patient contact data); UI mirrors that.
 */
export default function AppointmentsPage({ role }: { role: string }) {
  const [search, setSearch] = useState('');
  const [date, setDate] = useState('');
  const [doctorId, setDoctorId] = useState('');
  const [status, setStatus] = useState('');
  const [page, setPage] = useState(1);
  const [doctors, setDoctors] = useState<Doctor[]>([]);
  const [result, setResult] = useState<PagedAppointments | null>(null);
  const [selected, setSelected] = useState<AppointmentListItem | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true); setError(null);
    try {
      setResult(await api.appointments({
        search: search.trim() || undefined,
        date: date || undefined,
        doctorId: doctorId || undefined,
        status: status || undefined,
        page, pageSize: PAGE_SIZE,
      }));
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Something went wrong.');
    } finally {
      setLoading(false);
    }
  }, [search, date, doctorId, status, page]);

  useEffect(() => { if (canView(role)) void load(); else setLoading(false); }, [load, role]);
  useEffect(() => {
    if (canView(role)) api.doctors().then(setDoctors).catch(() => setDoctors([]));
  }, [role]);

  if (!canView(role)) {
    return (
      <main>
        <header className="page-head"><h1>Appointments</h1></header>
        <p className="empty">
          The appointments list contains patient contact details and is not
          available to the {role} role.
        </p>
      </main>
    );
  }

  const resetPage = () => { setPage(1); setSelected(null); };
  const clear = () => {
    setSearch(''); setDate(''); setDoctorId(''); setStatus(''); resetPage();
  };

  return (
    <main>
      <header className="page-head">
        <h1>Appointments</h1>
        <p>
          Search by patient name or phone, filter by date, doctor and status.
          {role === 'Doctor' && ' You only see your own appointments.'}
          {' '}Select a confirmed appointment to open its visit note.
        </p>
      </header>

      <form className="filters" onSubmit={(e) => { e.preventDefault(); resetPage(); void load(); }}>
        <label>Patient name or phone
          <input type="search" value={search} placeholder="e.g. Rahman or 017…"
            onChange={(e) => { setSearch(e.target.value); resetPage(); }} />
        </label>
        <label>Date
          <input type="date" value={date}
            onChange={(e) => { setDate(e.target.value); resetPage(); }} />
        </label>
        <label>Doctor
          <select value={doctorId} onChange={(e) => { setDoctorId(e.target.value); resetPage(); }}>
            <option value="">All doctors</option>
            {doctors.map((d) => (
              <option key={d.id} value={d.id}>{d.fullName} — {d.speciality}</option>
            ))}
          </select>
        </label>
        <label>Status
          <select value={status} onChange={(e) => { setStatus(e.target.value); resetPage(); }}>
            <option value="">All statuses</option>
            {STATUSES.map((s) => <option key={s} value={s}>{s}</option>)}
          </select>
        </label>
        <button type="submit" disabled={loading}>Search</button>
        <button type="button" className="btn-ghost" onClick={clear}>Clear</button>
      </form>

      {loading && <p className="empty" role="status">Loading appointments…</p>}
      {error && (
        <div className="error" role="alert">{error}{' '}
          <button className="btn-ghost" onClick={() => void load()}>Retry</button>
        </div>
      )}
      {!loading && !error && result && result.total === 0 && (
        <p className="empty">No appointments match these filters.</p>
      )}

      {!loading && result && result.items.length > 0 && (
        <>
          <div className="table-wrap"><table>
            <caption>{result.total} appointment{result.total === 1 ? '' : 's'} found</caption>
            <thead><tr>
              <th>When</th><th>Patient</th><th>Phone</th><th>Doctor</th>
              <th>Status</th><th>Visit note</th><th aria-label="Action" />
            </tr></thead>
            <tbody>
              {result.items.map((a) => (
                <tr key={a.id} className={selected?.id === a.id ? 'is-selected' : undefined}>
                  <td>{new Date(a.startsAt).toLocaleString()}</td>
                  <td>{a.patientName}</td>
                  <td>{a.patientPhone}</td>
                  <td>{a.doctorName}<span className="muted"> · {a.speciality}</span></td>
                  <td><span className="badge">{a.status}</span></td>
                  <td>{a.hasVisitNote ? `v${a.visitNoteVersion}` : '—'}</td>
                  <td>
                    <button type="button" className="btn-ghost"
                      onClick={() => setSelected(selected?.id === a.id ? null : a)}>
                      {selected?.id === a.id ? 'Close' : 'Open'}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table></div>
          <div className="booking-actions">
            <button type="button" className="btn-ghost" disabled={page <= 1 || loading}
              onClick={() => setPage(page - 1)}>Previous</button>
            <span className="muted">Page {result.page} of {result.totalPages}</span>
            <button type="button" className="btn-ghost"
              disabled={page >= result.totalPages || loading}
              onClick={() => setPage(page + 1)}>Next</button>
          </div>
        </>
      )}

      {selected && (
        <section className="booking" aria-label="Selected appointment">
          <h2>{selected.patientName} — {selected.doctorName}</h2>
          <p className="sub">
            {new Date(selected.startsAt).toLocaleString()} · {selected.status}
            {' · '}{selected.patientPhone}
          </p>
          {selected.status === 'Confirmed' || selected.status === 'Completed'
            ? <VisitNoteEditor appointmentId={selected.id} role={role} />
            : <p className="muted">Visit notes need a confirmed or completed appointment.</p>}
          <ReschedulePanel appointment={selected}
            onDone={() => { void load(); }} />
        </section>
      )}

      <WaitlistPanel role={role} doctors={doctors} />
    </main>
  );
}
