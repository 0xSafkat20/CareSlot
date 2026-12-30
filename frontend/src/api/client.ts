export interface Slot { id: string; doctorId: string; doctorName: string; speciality: string; startsAt: string; endsAt: string; }
export interface Appointment { id: string; slotId: string; patientId: string; status: string; holdExpiresAt: string | null; }

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(path, { headers: { 'Content-Type': 'application/json' }, ...init });
  if (!response.ok) {
    const body = await response.json().catch(() => ({}));
    throw new Error(body.error ?? `Request failed: ${response.status}`);
  }
  return response.json() as Promise<T>;
}

export const api = {
  searchSlots: (from: Date, to: Date) =>
    request<Slot[]>(`/api/appointments/slots?from=${from.toISOString()}&to=${to.toISOString()}`),
  hold: (slotId: string, patientId: string) =>
    request<Appointment>('/api/appointments/hold', { method: 'POST', body: JSON.stringify({ slotId, patientId }) }),
  confirm: (id: string, idempotencyKey: string) =>
    request<Appointment>(`/api/appointments/${id}/confirm`, { method: 'POST', body: JSON.stringify({ idempotencyKey }) }),
  cancel: (id: string) =>
    request<Appointment>(`/api/appointments/${id}/cancel`, { method: 'POST' }),
};
