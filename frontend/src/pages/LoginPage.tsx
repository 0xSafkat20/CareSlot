import { useState } from 'react';
import { api, saveSession, type Session } from '../api/client';

export default function LoginPage({ onLogin }: { onLogin: (s: Session) => void }) {
  const [email, setEmail] = useState('reception@example.test');
  const [password, setPassword] = useState('CareSlotDemo123!');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(e: React.FormEvent) {
    e.preventDefault(); setBusy(true); setError(null);
    try {
      const session = await api.login(email, password);
      saveSession(session);
      onLogin(session);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Login failed.');
    } finally { setBusy(false); }
  }

  return (
    <main className="login-wrap">
      <section className="card login-card">
      <span className="brand"><span className="brand-mark" aria-hidden="true">+</span><span>CareSlot<small>Appointment scheduling</small></span></span>
      <h1>Sign in</h1>
      <p className="lede">Book doctor appointments without double-promising a slot. Held slots stay reserved for ten minutes.</p>
      <form onSubmit={submit}>
        <label>Email<input type="email" autoComplete="username" value={email} onChange={(e) => setEmail(e.target.value)} required /></label>
        <label>Password<input type="password" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} required /></label>
        {error && <p className="error" role="alert">{error}</p>}
        <button className="btn-block" disabled={busy} type="submit">{busy ? 'Signing in…' : 'Sign in'}</button>
      </form>
      <p className="demo-note"><strong>Demo accounts</strong> (synthetic data): admin@example.test, reception@example.test, doctor@example.test, viewer@example.test — password <strong>CareSlotDemo123!</strong></p>
      </section>
    </main>
  );
}
