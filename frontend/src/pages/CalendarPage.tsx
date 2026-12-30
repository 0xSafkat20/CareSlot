import { useEffect, useState } from 'react';
import { api, type Appointment, type Slot } from '../api/client';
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
      <h1>CareSlot</h1>
      <p>Available doctor slots for the next seven days. A held slot is reserved for ten minutes.</p>
      {loading && <p>Loading slots...</p>}
      {error && <p className="error" role="alert">{error}</p>}
      {!loading && !error && slots.length === 0 && <p>No available slots in this window.</p>}
      {slots.map((slot) => (
        <div className="slot" key={slot.id}>
          <span>
            <strong>{slot.doctorName}</strong> ({slot.speciality})<br />
            {new Date(slot.startsAt).toLocaleString()} - {new Date(slot.endsAt).toLocaleTimeString()}
          </span>
          <button onClick={() => setSelected(slot)}>Hold slot</button>
        </div>
      ))}
      {selected && (
        <BookingPanel
          slot={selected}
          appointment={appointment}
          onAppointment={setAppointment}
          onError={setError}
        />
      )}
    </main>
  );
}
