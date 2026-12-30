import { useEffect, useState } from 'react';
import { api, type DailyLoad, type DoctorReport } from '../api/client';

export default function ReportsPage() {
  const [daily, setDaily] = useState<DailyLoad[]>([]);
  const [doctors, setDoctors] = useState<DoctorReport[]>([]);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    Promise.all([api.dailyLoad(), api.doctorReports()])
      .then(([d, r]) => { setDaily(d); setDoctors(r); })
      .catch((e: Error) => setError(e.message));
  }, []);
  return (
    <main>
      <h1>Reports</h1>
      {error && <p className="error" role="alert">{error}</p>}
      <h2>Daily load by doctor</h2>
      {daily.length === 0 && <p>No appointments yet.</p>}
      <table>
        <thead><tr><th>Day</th><th>Doctor</th><th>Confirmed</th><th>Held</th><th>Cancelled</th></tr></thead>
        <tbody>{daily.map((r, i) => (
          <tr key={i}><td>{r.day}</td><td>{r.doctor}</td><td>{r.confirmed}</td><td>{r.held}</td><td>{r.cancelled}</td></tr>
        ))}</tbody>
      </table>
      <h2>Doctor summary</h2>
      <table>
        <thead><tr><th>Doctor</th><th>Offered slots</th><th>Confirmed</th><th>Completed</th><th>No-shows</th></tr></thead>
        <tbody>{doctors.map((r) => (
          <tr key={r.doctor}><td>{r.doctor}</td><td>{r.offeredSlots}</td><td>{r.confirmed}</td><td>{r.completed}</td><td>{r.noShows}</td></tr>
        ))}</tbody>
      </table>
    </main>
  );
}
