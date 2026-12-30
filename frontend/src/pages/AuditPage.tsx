import { useEffect, useState } from 'react';
import { api, type AuditEntry } from '../api/client';

export default function AuditPage() {
  const [rows, setRows] = useState<AuditEntry[]>([]);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => { api.audit().then(setRows).catch((e: Error) => setError(e.message)); }, []);
  return (
    <main>
      <header className="page-head">
        <h1>Audit trail</h1>
        <p>Every hold, confirmation, cancellation and expiry, with actor and old/new values.</p>
      </header>
      {error && <p className="error" role="alert">{error}</p>}
      {rows.length === 0 && !error && <p className="empty">No audit entries yet. Hold a slot to create one.</p>}
      <div className="table-wrap"><table>
        <thead><tr><th>When</th><th>Action</th><th>Actor</th><th>Entity</th><th>Change</th></tr></thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.id}>
              <td>{new Date(r.createdAt).toLocaleString()}</td>
              <td><span className="badge">{r.action}</span></td><td>{r.actor}</td>
              <td>{r.entityType} {r.entityId.slice(0, 8)}</td>
              <td>{r.oldValue ?? '—'} → {r.newValue ?? '—'}</td>
            </tr>
          ))}
        </tbody>
      </table></div>
    </main>
  );
}
