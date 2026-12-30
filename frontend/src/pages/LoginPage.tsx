import { useState } from 'react';
import { api, setToken, type Session } from '../api/client';

export default function LoginPage({ onLogin }: { onLogin: (s: Session) => void }) {
  const [email, setEmail] = useState('reception@example.test');
  const [password, setPassword] = useState('CareSlotDemo123!');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(e: React.FormEvent) {
    e.preventDefault(); setBusy(true); setError(null);
    try {
      const session = await api.login(email, password);
      setToken(session.token);
      onLogin(session);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Login failed.');
    } finally { setBusy(false); }
  }

  return (
    <main>
      <h1>CareSlot sign in</h1>
      <p>Demo accounts (synthetic): admin@example.test, reception@example.test,
        doctor@example.test, viewer@example.test — password CareSlotDemo123!</p>
      <form onSubmit={submit} className="card">
        <label>Email <input value={email} onChange={(e) => setEmail(e.target.value)} required /></label>
        <label>Password <input type="password" value={password} onChange={(e) => setPassword(e.target.value)} required /></label>
        {error && <p className="error" role="alert">{error}</p>}
        <button disabled={busy} type="submit">Sign in</button>
      </form>
    </main>
  );
}
