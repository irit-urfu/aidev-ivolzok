'use client';

import { useRouter, useSearchParams } from 'next/navigation';
import { Suspense, useEffect, useRef, useState } from 'react';
import { request, ApiError, User } from '@/lib/api/client';
import { BackLink, Brand } from '@/components/ui';

function CodeForm() {
  const router = useRouter();
  const params = useSearchParams();
  const email = params.get('email') ?? '';
  const [code, setCode] = useState('');
  const [error, setError] = useState('');
  const [blocked, setBlocked] = useState(false);
  const [notice, setNotice] = useState('');
  const checking = useRef(false);
  useEffect(() => {
    if (!/^\d{6}$/.test(code) || checking.current || blocked) return;
    checking.current = true; setError(''); setNotice('');
    request<{ user: User; pending_trip_id: number | null }>('/auth/verify-code', { method: 'POST', body: JSON.stringify({ email, code }) })
      .then(data => router.push(data.pending_trip_id ? `/trips/${data.pending_trip_id}` : '/trips'))
      .catch((cause: ApiError) => { setError(cause.message); if (cause.status === 429) setBlocked(true); })
      .finally(() => { checking.current = false; });
  }, [code, email, blocked, router]);
  async function resend() { await request('/auth/request-code', { method: 'POST', body: JSON.stringify({ email }) }); setCode(''); setNotice('Код отправлен повторно'); }
  return <main className="auth-page"><Brand /><div className="heading-with-back"><BackLink href="/login" label="Назад" /><h1>Введите код из письма</h1></div><p>Мы отправили код на {email}</p><a className="text-link" href="/login">Изменить email</a><label className="sr-only" htmlFor="code">Код из письма</label><input id="code" className="code-input" inputMode="numeric" autoComplete="one-time-code" maxLength={6} value={code} onChange={event => setCode(event.target.value.replace(/\D/g, ''))} disabled={blocked} autoFocus placeholder="000000" />{error && <div className="banner danger-banner" role="alert">{error}</div>}{notice && <p className="success">{notice}</p>}<button className="resend" onClick={resend} disabled={blocked}>Отправить код повторно</button></main>;
}
export default function CodePage() { return <Suspense><CodeForm /></Suspense>; }
