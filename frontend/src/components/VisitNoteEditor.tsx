import { useCallback, useEffect, useState } from 'react';
import { api, ApiError, type VisitNote, type VisitNoteHistory } from '../api/client';

interface Props {
  appointmentId: string;
  /** Session role. API is the real gate; UI mirrors it so users are not offered actions that will 403. */
  role: string;
}

const MAX = 2000;
const canView = (role: string) => role === 'Admin' || role === 'Receptionist' || role === 'Doctor';
const canWrite = (role: string) => role === 'Admin' || role === 'Doctor';

function message(e: unknown): string {
  if (e instanceof ApiError && e.status === 403)
    return 'You do not have access to this visit note. Doctors can only open notes for their own appointments.';
  return e instanceof Error ? e.message : 'Something went wrong.';
}

/**
 * View/edit/history for the structured visit note on one confirmed appointment.
 * Admin and the appointment's own Doctor may write; Receptionist reads only;
 * Viewer never calls the API (care-record data, excluded by CanViewNotes).
 */
export default function VisitNoteEditor({ appointmentId, role }: Props) {
  const [note, setNote] = useState<VisitNote | null>(null);
  const [history, setHistory] = useState<VisitNoteHistory[]>([]);
  const [summary, setSummary] = useState('');
  const [plan, setPlan] = useState('');
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true); setError(null); setSaved(null);
    try {
      const [loaded, rows] = await Promise.all([
        api.visitNote(appointmentId).catch((e: unknown) => {
          if (e instanceof ApiError && e.status === 404) return null; // no note yet
          throw e;
        }),
        api.visitNoteHistory(appointmentId),
      ]);
      setNote(loaded);
      setHistory(rows);
      setSummary(loaded?.summary ?? '');
      setPlan(loaded?.plan ?? '');
    } catch (e) {
      setError(message(e));
    } finally {
      setLoading(false);
    }
  }, [appointmentId]);

  useEffect(() => { if (canView(role)) void load(); else setLoading(false); }, [load, role]);

  if (!canView(role)) {
    return (
      <section className="visit-note" aria-label="Visit note">
        <h3>Visit note</h3>
        <p className="muted">Visit notes are care-record data and are not available to the {role} role.</p>
      </section>
    );
  }

  const dirty = summary !== (note?.summary ?? '') || plan !== (note?.plan ?? '');
  const invalid = summary.trim().length === 0 || summary.length > MAX || plan.length > MAX;

  async function save() {
    setSaving(true); setError(null); setSaved(null);
    try {
      const updated = await api.saveVisitNote(appointmentId, summary.trim(), plan.trim() || null);
      setNote(updated);
      setSummary(updated.summary);
      setPlan(updated.plan ?? '');
      setHistory(await api.visitNoteHistory(appointmentId));
      setSaved(`Saved as version ${updated.version}.`);
    } catch (e) {
      setError(message(e));
    } finally {
      setSaving(false);
    }
  }

  return (
    <section className="visit-note" aria-label="Visit note">
      <div className="visit-note-head">
        <h3>Visit note</h3>
        {note && <span className="badge">v{note.version}</span>}
        {note && <span className="muted">by {note.authorEmail} · {new Date(note.updatedAt).toLocaleString()}</span>}
        {!canWrite(role) && <span className="badge">Read only</span>}
      </div>

      {loading && <p className="muted" role="status">Loading visit note…</p>}
      {error && (
        <div className="error" role="alert">
          {error}{' '}
          <button className="btn-ghost" onClick={() => void load()} disabled={loading || saving}>Retry</button>
        </div>
      )}
      {saved && <p className="notice" role="status">{saved}</p>}

      {!loading && !error && !note && (
        <p className="muted">No visit note for this appointment yet.{canWrite(role) ? ' Write the first version below.' : ''}</p>
      )}

      {!loading && canWrite(role) && (
        <form className="visit-note-form" onSubmit={(e) => { e.preventDefault(); void save(); }}>
          <label>Summary (required)
            <textarea value={summary} maxLength={MAX} rows={4} required
              placeholder="What was discussed / observed (synthetic data only)"
              onChange={(e) => setSummary(e.target.value)} />
            <span className="muted">{summary.length}/{MAX}</span>
          </label>
          <label>Plan (optional)
            <textarea value={plan} maxLength={MAX} rows={3}
              placeholder="Follow-up, medication, next appointment…"
              onChange={(e) => setPlan(e.target.value)} />
            <span className="muted">{plan.length}/{MAX}</span>
          </label>
          <div className="booking-actions">
            <button type="submit" disabled={saving || invalid || !dirty}>
              {saving ? 'Saving…' : note ? 'Save new version' : 'Create visit note'}
            </button>
            {dirty && (
              <button type="button" className="btn-ghost" disabled={saving}
                onClick={() => { setSummary(note?.summary ?? ''); setPlan(note?.plan ?? ''); }}>
                Discard changes
              </button>
            )}
          </div>
        </form>
      )}

      {!loading && !canWrite(role) && note && (
        <dl className="visit-note-read">
          <dt>Summary</dt><dd>{note.summary}</dd>
          <dt>Plan</dt><dd>{note.plan ?? '—'}</dd>
        </dl>
      )}

      {!loading && history.length > 0 && (
        <>
          <h4>Version history</h4>
          <ol className="visit-history">
            {[...history].reverse().map((row) => (
              <li key={`${row.version}-${row.createdAt}`}>
                <span className="badge">v{row.version}</span>{' '}
                <strong>{row.action === 'VisitNoteCreated' ? 'Created' : 'Updated'}</strong>{' '}
                <span className="muted">by {row.actor} · {new Date(row.createdAt).toLocaleString()}</span>
                {row.oldValue && <p className="muted">Was: {row.oldValue}</p>}
                {row.newValue && <p>Now: {row.newValue}</p>}
              </li>
            ))}
          </ol>
        </>
      )}
    </section>
  );
}
