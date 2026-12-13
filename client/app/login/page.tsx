'use client';

import { FormEvent, useState } from 'react';
import { useRouter, useSearchParams } from 'next/navigation';
import { Suspense } from 'react';
import { request, ApiError } from '@/lib/api/client';
import { Brand, Spinner } from '@/components/ui';

function LoginForm() {
  const router = useRouter();
  const invite = useSearchParams().has('invite');
  const [email, setEmail] = useState('');
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(false);
  async function submit(event: FormEvent) {
    event.preventDefault(); setError('');
    if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email.trim())) { setError('Введите корректный email-адрес'); return; }
    setLoading(true);
    try {
      await request('/auth/request-code', { method: 'POST', body: JSON.stringify({ email: email.trim() }) });
      router.push(`/login/code?email=${encodeURIComponent(email.trim())}${invite ? '&invite=1' : ''}`);
    } catch (cause) {
      const apiError = cause as ApiError;
      setError(apiError.status === 429 ? 'Слишком много запросов. Повторите попытку позже' : apiError.message);
    } finally { setLoading(false); }
  }
  return <main className="auth-page"><Brand />{invite && <div className="banner info">После входа вы автоматически присоединитесь к поездке</div>}<h1>Вход в аккаунт</h1><p>Введите email для получения одноразового кода входа</p><form onSubmit={submit} noValidate><label htmlFor="email">Email</label><input id="email" type="email" inputMode="email" autoComplete="email" value={email} onChange={event => setEmail(event.target.value)} disabled={loading} placeholder="user@example.com" />{error && <p className="error" role="alert">{error}</p>}<button className="primary" disabled={loading}>{loading && <Spinner />}Получить код</button></form><p className="hint">Пароль не нужен — мы пришлём 6-значный код</p></main>;
}

export default function LoginPage() { return <Suspense><LoginForm /></Suspense>; }
