import { useEffect, useMemo, useState } from 'react';
import { api, type Appointment, type Slot } from '../api/client';
import BookingPanel from '../components/BookingPanel';

function startOfWeek(d: Date) {
  const x = new Date(d); x.setHours(0, 0, 0, 0);
  const day = (x.getDay() + 6) % 7; // Monday = 0
  x.setDate(x.getDate() - day);
  return x;
}

export default function WeekCalendarPage() {
  const [weekStart, setWeekStart] = useState(() => startOfWeek(new Date()));
  const [slots, setSlots] = useState<Slot[]>([]);
  const [selected, setSelected] = useState<Slot | null>(null);
  const [appointment, setAppointment] = useState<Appointment | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);

  const days = useMemo(() => Array.from({ length: 7 }, (_, i) => {
    const d = new Date(weekStart); d.setDate(d.getDate() + i); return d;
  }), [weekStart]);

  useEffect(() => {
    setLoading(true); setError(null);
    const to = new Date(weekStart); to.setDate(to.getDate() + 7);
    api.searchSlots(weekStart, to)
      .then(setSlots)
      .catch((e: Error) => setError(e.message))
      .finally(() => setLoading(false));
  }, [weekStart]);

  const move = (weeks: number) => {
    const d = new Date(weekStart); d.setDate(d.getDate() + weeks * 7); setWeekStart(d);
  };

  return (
    <main>
      <header className="page-head">
        <h1>Week calendar</h1>
        <p>Available doctor slots. A held slot is reserved for ten minutes and cannot be double-promised.</p>
      </header>
      <div className="toolbar">
        <button className="btn-ghost" onClick={() => move(-1)}>← Previous week</button>
        <strong className="range">{days[0].toLocaleDateString()} – {days[6].toLocaleDateString()}</strong>
        <button className="btn-ghost" onClick={() => move(1)}>Next week →</button>
      </div>
      {loading && <p className="empty" role="status">Loading slots…</p>}
      {error && <p className="error" role="alert">{error}</p>}
      <div className="week">
        {days.map((day) => {
          const daySlots = slots.filter((s) => new Date(s.startsAt).toDateString() === day.toDateString());
          return (
            <section key={day.toISOString()} className={day.toDateString() === new Date().toDateString() ? 'day is-today' : 'day'}>
              <div className="day-head">
                <h2>{day.toLocaleDateString(undefined, { weekday: 'short', day: 'numeric', month: 'short' })}</h2>
                {daySlots.length > 0 && <span className="day-count">{daySlots.length} open</span>}
              </div>
              {daySlots.length === 0 && <p className="muted">No slots</p>}
              {daySlots.map((slot) => (
                <button key={slot.id} className={selected?.id === slot.id ? 'slotbtn is-selected' : 'slotbtn'} aria-pressed={selected?.id === slot.id} onClick={() => setSelected(slot)}>
                  <span className="slot-time">{new Date(slot.startsAt).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}</span>
                  <span className="slot-doctor">{slot.doctorName}</span>
                  <span className="slot-spec">{slot.speciality}</span>
                </button>
              ))}
            </section>
          );
        })}
      </div>
      {selected && (
        <BookingPanel slot={selected} appointment={appointment}
          onAppointment={setAppointment} onError={setError} />
      )}
    </main>
  );
}
