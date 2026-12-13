export type Currency = 'RUB' | 'USD' | 'EUR' | 'KZT' | 'GEL' | 'AMD' | 'BYN' | 'TRY';
export type TripSummary = {
  id: number; title: string; start_date: string; end_date: string; currency: Currency;
  status: 'ACTIVE' | 'CLOSED'; role: 'OWNER' | 'MEMBER'; joined_at?: string;
};
export type Member = { user_id: number; display_name: string; role: 'OWNER' | 'MEMBER'; status: 'ACTIVE' | 'LEFT' };
export type Trip = Omit<TripSummary, 'joined_at'> & { members: Member[]; can_edit: boolean; can_close: boolean };
export type User = { id: number; email: string; display_name: string };
export type ApiError = { message: string; status: number };

export async function request<T>(path: string, options: RequestInit = {}): Promise<T> {
  const method = (options.method ?? 'GET').toUpperCase();
  const csrf = typeof document === 'undefined' ? undefined : document.cookie.split('; ').find(value => value.startsWith('XSRF-TOKEN='))?.split('=')[1];
  const response = await fetch(`/api${path}`, {
    ...options,
    credentials: 'include',
    headers: {
      ...(options.body ? { 'Content-Type': 'application/json' } : {}),
      ...(csrf && method !== 'GET' ? { 'X-CSRF-Token': decodeURIComponent(csrf) } : {}),
      ...options.headers,
    },
  });
  if (!response.ok) {
    const body = await response.json().catch(() => ({ error: { message: 'Не удалось выполнить запрос' } }));
    throw { message: body.error?.message ?? 'Не удалось выполнить запрос', status: response.status } as ApiError;
  }
  return response.status === 204 ? undefined as T : response.json();
}
