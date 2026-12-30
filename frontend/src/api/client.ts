export interface Slot { id: string; doctorId: string; doctorName: string; speciality: string; startsAt: string; endsAt: string; }
export interface Appointment { id: string; slotId: string; patientId: string; status: string; holdExpiresAt: string | null; }
export interface Session { token: string; expiresAt: string; email: string; displayName: string; role: string; }
export interface AuditEntry { id: string; entityType: string; entityId: string; action: string; actor: string; oldValue: string | null; newValue: string | null; createdAt: string; }
export interface DailyLoad { doctor: string; day: string; confirmed: number; held: number; cancelled: number; }
export interface DoctorReport { doctor: string; offeredSlots: number; confirmed: number; noShows: number; completed: number; }
export interface ReminderLog { id: string; appointmentId: string; channel: string; kind: string; recipient: string; message: string; status: string; scheduledFor: string; createdAt: string; doctor: string | null; appointmentStartsAt: string | null; }

const TOKEN_KEY = 'careslot-token';
export const getToken = () => localStorage.getItem(TOKEN_KEY);
export const setToken = (t: string | null) => t ? localStorage.setItem(TOKEN_KEY, t) : localStorage.removeItem(TOKEN_KEY);

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const token = getToken();
  const response = await fetch(path, {
    headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) },
    ...init,
  });
  if (!response.ok) {
    const body = await response.json().catch(() => ({}));
    throw new Error(body.error ?? `Request failed: ${response.status}`);
  }
  return response.json() as Promise<T>;
}

export const api = {
  login: (email: string, password: string) =>
    request<Session>('/api/auth/login', { method: 'POST', body: JSON.stringify({ email, password }) }),
  searchSlots: (from: Date, to: Date) =>
    request<Slot[]>(`/api/appointments/slots?from=${encodeURIComponent(from.toISOString())}&to=${encodeURIComponent(to.toISOString())}`),
  hold: (slotId: string, patientId: string) =>
    request<Appointment>('/api/appointments/hold', { method: 'POST', body: JSON.stringify({ slotId, patientId }) }),
  confirm: (id: string, idempotencyKey: string) =>
    request<Appointment>(`/api/appointments/${id}/confirm`, { method: 'POST', body: JSON.stringify({ idempotencyKey }) }),
  cancel: (id: string) =>
    request<Appointment>(`/api/appointments/${id}/cancel`, { method: 'POST' }),
  audit: () => request<AuditEntry[]>('/api/insights/audit?take=100'),
  reminders: () => request<ReminderLog[]>('/api/insights/reminders?take=100'),
  dailyLoad: () => request<DailyLoad[]>('/api/insights/reports/daily-load'),
  doctorReports: () => request<DoctorReport[]>('/api/insights/reports/doctors'),
};
