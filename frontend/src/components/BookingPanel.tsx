import { useState } from 'react';
import { api, type Appointment, type Slot } from '../api/client';
import VisitNoteEditor from './VisitNoteEditor';

interface Props {
  slot: Slot;
  appointment: Appointment | null;
  role: string;
  onAppointment: (a: Appointment | null) => void;
  onError: (message: string | null) => void;
}

const DEMO_PATIENT_ID = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa';

export default function BookingPanel({ slot, appointment, role, onAppointment, onError }: Props) {
  const [busy, setBusy] = useState(false);

  async function run(action: () => Promise<Appointment>) {
    setBusy(true);
    onError(null);
    try {
      onAppointment(await action());
    } catch (e) {
      onError(e instanceof Error ? e.message : 'Something went wrong.');
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="booking" aria-label="Booking panel">
      <h2>Book with {slot.doctorName}</h2>
      <p className="sub">{slot.speciality} · {new Date(slot.startsAt).toLocaleString()} – {new Date(slot.endsAt).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}</p>
      {!appointment && (
        <div className="booking-actions">
          <button disabled={busy} onClick={() => run(() => api.hold(slot.id, DEMO_PATIENT_ID))}>
            {busy ? 'Holding…' : 'Hold for 10 minutes'}
          </button>
        </div>
      )}
      {appointment?.status === 'Held' && (
        <>
          <p className="notice">
            Held until {appointment.holdExpiresAt ? new Date(appointment.holdExpiresAt).toLocaleTimeString() : ''}.
            Confirm before the hold expires.
          </p>
          <div className="booking-actions">
            <button disabled={busy} onClick={() => run(() => api.confirm(appointment.id, crypto.randomUUID()))}>
              Confirm appointment
            </button>
            <button className="btn-danger-ghost" disabled={busy} onClick={() => run(() => api.cancel(appointment.id))}>
              Release hold
            </button>
          </div>
        </>
      )}
      {appointment?.status === 'Confirmed' && (
        <>
          <p className="notice" role="status"><span className="status-pill">Confirmed</span> Appointment confirmed.</p>
          <VisitNoteEditor appointmentId={appointment.id} role={role} />
        </>
      )}
      {appointment?.status === 'Cancelled' && (
        <p className="notice" role="status">Hold released. The slot is available again.</p>
      )}
    </section>
  );
}
