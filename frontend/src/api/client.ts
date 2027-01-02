export interface Slot { id: string; doctorId: string; doctorName: string; speciality: string; startsAt: string; endsAt: string; }
export interface Appointment { id: string; slotId: string; patientId: string; status: string; holdExpiresAt: string | null; }
export interface Session { token: string; expiresAt: string; email: string; displayName: string; role: string; }
export interface AuditEntry { id: string; entityType: string; entityId: string; action: string; actor: string; oldValue: string | null; newValue: string | null; createdAt: string; }
export interface DailyLoad { doctor: string; day: string; confirmed: number; held: number; cancelled: number; }
export interface DoctorReport { doctor: string; offeredSlots: number; confirmed: number; noShows: number; completed: number; }
export interface ReminderLog { id: string; appointmentId: string; channel: string; kind: string; recipient: string; message: string; status: string; scheduledFor: string; createdAt: string; doctor: string | null; appointmentStartsAt: string | null; }
export interface Doctor { id: string; fullName: string; speciality: string; }
export interface AppointmentListItem {
  id: string; patientId: string; patientName: string; patientPhone: string;
  doctorId: string; doctorName: string; speciality: string;
  startsAt: string; endsAt: string; status: string;
  hasVisitNote: boolean; visitNoteVersion: number | null;
}
export interface PagedAppointments {
  items: AppointmentListItem[]; total: number; page: number;
  pageSize: number; totalPages: number;
}
export interface AppointmentFilters {
  search?: string; date?: string; doctorId?: string; status?: string;
  page?: number; pageSize?: number;
}
export interface Patient { id: string; fullName: string; phone: string; }
export interface WaitlistEntry {
  id: string; patientId: string; patientName: string; patientPhone: string;
  doctorId: string; doctorName: string; speciality: string;
  preferredDate: string | null; note: string | null; status: string;
  offeredSlotId: string | null; offeredStartsAt: string | null;
  promotedAppointmentId: string | null; offerExpiresAt: string | null;
  createdAt: string;
}
export interface BookingOutcome {
  appointment: Appointment; promotedWaitlist: WaitlistEntry | null;
}
export interface VisitNote { id: string; appointmentId: string; summary: string; plan: string | null; version: number; authorEmail: string; createdAt: string; updatedAt: string; }
export interface Patient { id: string; fullName: string; phone: string; }
export interface WaitlistEntry {
  id: string; patientId: string; patientName: string; patientPhone: string;
  doctorId: string; doctorName: string; speciality: string;
  preferredDate: string | null; note: string | null; status: string;
  offeredSlotId: string | null; offeredStartsAt: string | null;
  promotedAppointmentId: string | null; offerExpiresAt: string | null;
  createdAt: string;
}
export interface BookingOutcome {
  appointment: Appointment; promotedWaitlist: WaitlistEntry | null;
}
export interface VisitNoteHistory { version: number; action: string; actor: string; oldValue: string | null; newValue: string | null; createdAt: string; }

/** HTTP failure carrying its status, so callers can tell "no note yet" (404) from real errors. */
export class ApiError extends Error {
  constructor(message: string, public readonly status: number) { super(message); }
}

const TOKEN_KEY = 'careslot-token';
const SESSION_KEY = 'careslot-session';
export const getToken = () => localStorage.getItem(TOKEN_KEY);
export const setToken = (t: string | null) => t ? localStorage.setItem(TOKEN_KEY, t) : localStorage.removeItem(TOKEN_KEY);

/** Persist the whole session so a page refresh restores name/role and sign-out has state to clear. */
export function getSession(): Session | null {
  try {
    const raw = localStorage.getItem(SESSION_KEY);
    if (!raw) { setToken(null); return null; } // legacy token-only storage: force clean re-login
    const session = JSON.parse(raw) as Session;
    if (!session.token || new Date(session.expiresAt).getTime() <= Date.now()) {
      clearSession();
      return null;
    }
    return session;
  } catch { clearSession(); return null; }
}
export function saveSession(session: Session) {
  localStorage.setItem(SESSION_KEY, JSON.stringify(session));
  setToken(session.token);
}
export function clearSession() {
  localStorage.removeItem(SESSION_KEY);
  setToken(null);
}

/** Fired when the API rejects the token (expired/revoked) so App can return to login. */
export const UNAUTHORIZED_EVENT = 'careslot:unauthorized';

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const token = getToken();
  const response = await fetch(path, {
    headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) },
    ...init,
  });
  if (!response.ok) {
    if (response.status === 401 && token) {
      clearSession();
      window.dispatchEvent(new Event(UNAUTHORIZED_EVENT));
    }
    const body = await response.json().catch(() => ({}));
    throw new ApiError(body.error ?? `Request failed: ${response.status}`, response.status);
  }
  return response.json() as Promise<T>;
}

export const api = {
  login: (email: string, password: string) =>
    request<Session>('/api/auth/login', { method: 'POST', body: JSON.stringify({ email, password }) }),
  searchSlots: (from: Date, to: Date, doctorId?: string) =>
    request<Slot[]>(`/api/appointments/slots?from=${encodeURIComponent(from.toISOString())}&to=${encodeURIComponent(to.toISOString())}${doctorId ? `&doctorId=${doctorId}` : ''}`),
  hold: (slotId: string, patientId: string) =>
    request<Appointment>('/api/appointments/hold', { method: 'POST', body: JSON.stringify({ slotId, patientId }) }),
  confirm: (id: string, idempotencyKey: string) =>
    request<Appointment>(`/api/appointments/${id}/confirm`, { method: 'POST', body: JSON.stringify({ idempotencyKey }) }),
  cancel: async (id: string) =>
    (await request<BookingOutcome>(`/api/appointments/${id}/cancel`, { method: 'POST' })).appointment,
  cancelWithOutcome: (id: string) =>
    request<BookingOutcome>(`/api/appointments/${id}/cancel`, { method: 'POST' }),
  reschedule: (id: string, newSlotId: string) =>
    request<BookingOutcome>(`/api/appointments/${id}/reschedule`, {
      method: 'POST', body: JSON.stringify({ newSlotId }),
    }),
  patients: (search?: string) =>
    request<Patient[]>(`/api/appointments/patients${search ? `?search=${encodeURIComponent(search)}` : ''}`),
  waitlist: (doctorId?: string) =>
    request<WaitlistEntry[]>(`/api/waitlist${doctorId ? `?doctorId=${doctorId}` : ''}`),
  joinWaitlist: (patientId: string, doctorId: string, preferredDate: string | null, note: string | null) =>
    request<WaitlistEntry>('/api/waitlist', {
      method: 'POST', body: JSON.stringify({ patientId, doctorId, preferredDate, note }),
    }),
  cancelWaitlist: (id: string) =>
    request<WaitlistEntry>(`/api/waitlist/${id}/cancel`, { method: 'POST' }),
  acceptWaitlist: (id: string) =>
    request<BookingOutcome>(`/api/waitlist/${id}/accept`, { method: 'POST' }),
  audit: () => request<AuditEntry[]>('/api/insights/audit?take=100'),
  reminders: () => request<ReminderLog[]>('/api/insights/reminders?take=100'),
  dailyLoad: () => request<DailyLoad[]>('/api/insights/reports/daily-load'),
  doctorReports: () => request<DoctorReport[]>('/api/insights/reports/doctors'),
  appointments: (filters: AppointmentFilters) => {
    const params = new URLSearchParams();
    if (filters.search) params.set('search', filters.search);
    if (filters.date) params.set('date', filters.date);
    if (filters.doctorId) params.set('doctorId', filters.doctorId);
    if (filters.status) params.set('status', filters.status);
    params.set('page', String(filters.page ?? 1));
    params.set('pageSize', String(filters.pageSize ?? 10));
    return request<PagedAppointments>(`/api/appointments?${params.toString()}`);
  },
  doctors: () => request<Doctor[]>('/api/appointments/doctors'),
  // Visit notes: 404 means "no note yet" (or appointment gone); 403 = role/ownership.
  visitNote: (appointmentId: string) =>
    request<VisitNote>(`/api/appointments/${appointmentId}/visit-note`),
  saveVisitNote: (appointmentId: string, summary: string, plan: string | null) =>
    request<VisitNote>(`/api/appointments/${appointmentId}/visit-note`, {
      method: 'PUT', body: JSON.stringify({ summary, plan }),
    }),
  visitNoteHistory: (appointmentId: string) =>
    request<VisitNoteHistory[]>(`/api/appointments/${appointmentId}/visit-note/history`),
};
