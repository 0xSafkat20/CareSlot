import { useEffect, useState } from 'react';
import { api, getSession, type Appointment, type Slot } from '../api/client';
import BookingPanel from '../components/BookingPanel';

export default function CalendarPage() {
  const [slots, setSlots] = useState<Slot[]>([]);
  const [selected, setSelected] = useState<Slot | null>(null);
  const [appointment, setAppointment] = useState<Appointment | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    const from = new Date();
    const to = new Date(from.getTime() + 7 * 24 * 60 * 60 * 1000);
    api.searchSlots(from, to)
      .then(setSlots)
      .catch((e: Error) => setError(e.message))
      .finally(() => setLoading(false));
  }, []);

  return (
    <main>
      <header className="page-head">
        <h1>Available slots</h1>
        <p>Doctor slots for the next seven days. A held slot is reserved for ten minutes.</p>
      </header>
      {loading && <p className="empty" role="status">Loading slots…</p>}
      {error && <p className="error" role="alert">{error}</p>}
      {!loading && !error && slots.length === 0 && <p className="empty">No available slots in this window.</p>}
      {slots.map((slot) => (
        <div className="slot" key={slot.id}>
          <span className="slot-meta">
            <strong>{slot.doctorName}</strong>
            <span>{slot.speciality} · {new Date(slot.startsAt).toLocaleString()} – {new Date(slot.endsAt).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}</span>
          </span>
          <button onClick={() => setSelected(slot)}>Hold slot</button>
        </div>
      ))}
      {selected && (
        <BookingPanel
          slot={selected}
          appointment={appointment}
          role={getSession()?.role ?? 'Viewer'}
          onAppointment={setAppointment}
          onError={setError}
        />
      )}
    </main>
  );
}
