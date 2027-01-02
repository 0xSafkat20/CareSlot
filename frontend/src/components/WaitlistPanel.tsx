import { useCallback, useEffect, useState } from 'react';
import {
  api, type Doctor, type Patient, type WaitlistEntry,
} from '../api/client';

/**
 * Waitlist queue: join a patient for a doctor (optional preferred date),
 * see who is waiting/offered, accept a live offer before its 10-minute
 * hold expires, or cancel an entry (declining an offer promotes the next
 * patient server-side). Doctors only see/manage their own list.
 */
export default function WaitlistPanel(
  { role, doctors }: { role: string; doctors: Doctor[] },
) {
  const [entries, setEntries] = useState<WaitlistEntry[]>([]);
  const [patients, setPatients] = useState<Patient[]>([]);
  const [patientId, setPatientId] = useState('');
  const [doctorId, setDoctorId] = useState('');
  const [preferredDate, setPreferredDate] = useState('');
  const [note, setNote] = useState('');
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true); setError(null);
    try {
      setEntries(await api.waitlist());
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Something went wrong.');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => { void load(); }, [load]);
  useEffect(() => {
    // Patient picker is Admin/Receptionist only; Doctors join via the API
    // scope but pick from patients already known to the clinic desk.
    if (role === 'Admin' || role === 'Receptionist') {
      api.patients().then(setPatients).catch(() => setPatients([]));
    }
  }, [role]);
  useEffect(() => {
    if (!doctorId && doctors.length === 1) setDoctorId(doctors[0].id);
  }, [doctors, doctorId]);

  async function run(action: () => Promise<string>) {
    setBusy(true); setError(null); setMessage(null);
    try {
      setMessage(await action());
      await load();
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Something went wrong.');
    } finally {
      setBusy(false);
    }
  }

  const active = entries.filter(
    (w) => w.status === 'Waiting' || w.status === 'Offered');

  return (
    <section className="booking" aria-label="Waitlist">
      <h2>Waitlist</h2>
      <p className="sub">
        When a confirmed appointment is cancelled or rescheduled, the freed
        slot is offered to the earliest matching patient and held for
        10 minutes.
        {role === 'Doctor' && ' You only see your own waitlist.'}
      </p>

      {(role === 'Admin' || role === 'Receptionist') && (
        <form
          className="filters"
          onSubmit={(e) => {
            e.preventDefault();
            void run(async () => {
              const entry = await api.joinWaitlist(
                patientId, doctorId, preferredDate || null, note.trim() || null);
              setNote('');
              return `${entry.patientName} added to ${entry.doctorName}'s waitlist.`;
            });
          }}
        >
          <label>Patient
            <select required value={patientId}
              onChange={(e) => setPatientId(e.target.value)}>
              <option value="">Select patient…</option>
              {patients.map((p) => (
                <option key={p.id} value={p.id}>{p.fullName} · {p.phone}</option>
              ))}
            </select>
          </label>
          <label>Doctor
            <select required value={doctorId}
              onChange={(e) => setDoctorId(e.target.value)}>
              <option value="">Select doctor…</option>
              {doctors.map((d) => (
                <option key={d.id} value={d.id}>{d.fullName} — {d.speciality}</option>
              ))}
            </select>
          </label>
          <label>Preferred date (optional)
            <input type="date" value={preferredDate}
              onChange={(e) => setPreferredDate(e.target.value)} />
          </label>
          <label>Note (optional)
            <input type="text" maxLength={500} value={note}
              placeholder="e.g. mornings only"
              onChange={(e) => setNote(e.target.value)} />
          </label>
          <button type="submit" disabled={busy || !patientId || !doctorId}>
            Add to waitlist
          </button>
        </form>
      )}

      {message && <p className="notice" role="status">{message}</p>}
      {error && (
        <div className="error" role="alert">{error}{' '}
          <button className="btn-ghost" onClick={() => void load()}>Retry</button>
        </div>
      )}
      {loading && <p className="empty" role="status">Loading waitlist…</p>}
      {!loading && active.length === 0 && (
        <p className="empty">Nobody is waiting right now.</p>
      )}

      {!loading && active.length > 0 && (
        <div className="table-wrap"><table>
          <caption>{active.length} waiting or offered</caption>
          <thead><tr>
            <th>#</th><th>Patient</th><th>Doctor</th><th>Preferred</th>
            <th>Status</th><th>Offer</th><th aria-label="Actions" />
          </tr></thead>
          <tbody>
            {active.map((w, i) => (
              <tr key={w.id}>
                <td>{i + 1}</td>
                <td>{w.patientName}<span className="muted"> · {w.patientPhone}</span></td>
                <td>{w.doctorName}</td>
                <td>{w.preferredDate ?? 'Any date'}</td>
                <td><span className="badge">{w.status}</span></td>
                <td>
                  {w.status === 'Offered' && w.offeredStartsAt
                    ? `${new Date(w.offeredStartsAt).toLocaleString()}`
                      + (w.offerExpiresAt
                        ? ` (accept by ${new Date(w.offerExpiresAt).toLocaleTimeString()})`
                        : '')
                    : '—'}
                </td>
                <td>
                  <div className="booking-actions">
                    {w.status === 'Offered' && (
                      <button type="button" disabled={busy}
                        onClick={() => void run(async () => {
                          await api.acceptWaitlist(w.id);
                          return `${w.patientName}'s appointment is confirmed.`;
                        })}>
                        Accept offer
                      </button>
                    )}
                    <button type="button" className="btn-danger-ghost" disabled={busy}
                      onClick={() => void run(async () => {
                        await api.cancelWaitlist(w.id);
                        return `${w.patientName} removed from the waitlist.`;
                      })}>
                      Remove
                    </button>
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table></div>
      )}
    </section>
  );
}
