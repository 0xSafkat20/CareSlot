import { useEffect, useState } from 'react';
import { api, type ReminderLog } from '../api/client';

export default function RemindersPage() {
  const [rows, setRows] = useState<ReminderLog[]>([]);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    api.reminders()
      .then(setRows)
      .catch((e: Error) => setError(e.message))
      .finally(() => setLoading(false));
  }, []);

  return (
    <main>
      <header className="page-head">
        <h1>Confirmation &amp; reminder log</h1>
        <p>
          Mock messages only — nothing is really sent. Confirming an appointment queues a
          confirmation now and a reminder 24 hours before the slot; cancelling a confirmed
          appointment queues a cancellation notice.
        </p>
      </header>
      {loading && <p className="empty" role="status">Loading messages…</p>}
      {error && <p className="error" role="alert">{error}</p>}
      {!loading && !error && rows.length === 0 && (
        <p className="empty">No messages yet. Confirm an appointment to queue a confirmation and reminder.</p>
      )}
      {rows.length > 0 && (
        <div className="table-wrap"><table>
          <thead><tr>
            <th>Kind</th><th>Doctor</th><th>Appointment</th><th>Recipient</th>
            <th>Message</th><th>Scheduled</th><th>Status</th>
          </tr></thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.id}>
                <td><span className="badge">{r.kind}</span></td>
                <td>{r.doctor ?? '—'}</td>
                <td>{r.appointmentStartsAt ? new Date(r.appointmentStartsAt).toLocaleString() : '—'}</td>
                <td>{r.recipient}</td>
                <td>{r.message}</td>
                <td>{new Date(r.scheduledFor).toLocaleString()}</td>
                <td><span className="badge">{r.status}</span></td>
              </tr>
            ))}
          </tbody>
        </table></div>
      )}
    </main>
  );
}
