import { useEffect, useState } from 'react';
import {
  api, type AppointmentListItem, type BookingOutcome, type Slot,
} from '../api/client';

/**
 * Reschedule/cancel for a confirmed appointment. Rescheduling is
 * conflict-safe server-side and offers the freed slot to the waitlist;
 * cancelling does the same. The outcome message names the patient who
 * was offered the slot, if any.
 */
export default function ReschedulePanel(
  { appointment, onDone }: {
    appointment: AppointmentListItem;
    onDone: () => void;
  },
) {
  const [slots, setSlots] = useState<Slot[]>([]);
  const [newSlotId, setNewSlotId] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);

  useEffect(() => {
    const from = new Date();
    const to = new Date(Date.now() + 14 * 24 * 60 * 60 * 1000);
    api.searchSlots(from, to, appointment.doctorId)
      .then((found) => setSlots(found.filter(
        (s) => new Date(s.startsAt).getTime() !== new Date(appointment.startsAt).getTime())))
      .catch(() => setSlots([]));
  }, [appointment.doctorId, appointment.startsAt]);

  function describe(outcome: BookingOutcome, verb: string): string {
    const base = `Appointment ${verb}.`;
    return outcome.promotedWaitlist
      ? `${base} Freed slot offered to ${outcome.promotedWaitlist.patientName} `
        + `(held until ${outcome.promotedWaitlist.offerExpiresAt
          ? new Date(outcome.promotedWaitlist.offerExpiresAt).toLocaleTimeString()
          : 'soon'}).`
      : `${base} Nobody was waiting for the freed slot.`;
  }

  async function run(action: () => Promise<BookingOutcome>, verb: string) {
    setBusy(true); setError(null); setMessage(null);
    try {
      setMessage(describe(await action(), verb));
      onDone();
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Something went wrong.');
    } finally {
      setBusy(false);
    }
  }

  if (appointment.status !== 'Confirmed') return null;

  return (
    <div aria-label="Reschedule or cancel">
      <h3>Reschedule or cancel</h3>
      {message && <p className="notice" role="status">{message}</p>}
      {error && <div className="error" role="alert">{error}</div>}
      <div className="filters">
        <label>New slot with {appointment.doctorName} (next 14 days)
          <select value={newSlotId} onChange={(e) => setNewSlotId(e.target.value)}>
            <option value="">Select a free slot…</option>
            {slots.map((s) => (
              <option key={s.id} value={s.id}>
                {new Date(s.startsAt).toLocaleString()}
              </option>
            ))}
          </select>
        </label>
        <button type="button" disabled={busy || !newSlotId}
          onClick={() => void run(
            () => api.reschedule(appointment.id, newSlotId), 'rescheduled')}>
          Reschedule
        </button>
        <button type="button" className="btn-danger-ghost" disabled={busy}
          onClick={() => {
            if (window.confirm(
              `Cancel ${appointment.patientName}'s appointment? `
              + 'The slot will be offered to the waitlist.')) {
              void run(() => api.cancelWithOutcome(appointment.id), 'cancelled');
            }
          }}>
          Cancel appointment
        </button>
      </div>
      {slots.length === 0 && (
        <p className="muted">No free slots for this doctor in the next 14 days.</p>
      )}
    </div>
  );
}
