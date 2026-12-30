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
      <header className="page-head"><h1>Reports</h1><p>Appointment load and outcomes by doctor, from live booking data.</p></header>
      {error && <p className="error" role="alert">{error}</p>}
      <h2>Daily load by doctor</h2>
      {daily.length === 0 && <p className="empty">No appointments yet.</p>}
      <div className="table-wrap"><table>
        <thead><tr><th>Day</th><th>Doctor</th><th className="num">Confirmed</th><th className="num">Held</th><th className="num">Cancelled</th></tr></thead>
        <tbody>{daily.map((r, i) => (
          <tr key={i}><td>{r.day}</td><td>{r.doctor}</td><td className="num">{r.confirmed}</td><td className="num">{r.held}</td><td className="num">{r.cancelled}</td></tr>
        ))}</tbody>
      </table></div>
      <h2>Doctor summary</h2>
      <div className="table-wrap"><table>
        <thead><tr><th>Doctor</th><th className="num">Offered slots</th><th className="num">Confirmed</th><th className="num">Completed</th><th className="num">No-shows</th></tr></thead>
        <tbody>{doctors.map((r) => (
          <tr key={r.doctor}><td>{r.doctor}</td><td className="num">{r.offeredSlots}</td><td className="num">{r.confirmed}</td><td className="num">{r.completed}</td><td className="num">{r.noShows}</td></tr>
        ))}</tbody>
      </table></div>
    </main>
  );
}
