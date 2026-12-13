'use client';

import Link from 'next/link';
import { useParams, useRouter } from 'next/navigation';
import { useCallback, useEffect, useState } from 'react';
import { ApiError, request } from '@/lib/api/client';

export default function JoinPage() {
  const token = useParams<{ token: string }>().token;
  const router = useRouter();
  const [error, setError] = useState<ApiError | null>(null);
  const join = useCallback(() => { setError(null); request<{ trip_id: number }>(`/invites/${encodeURIComponent(token)}/join`, { method: 'POST' }).then(data => router.push(`/trips/${data.trip_id}`)).catch((cause: ApiError) => setError(cause)); }, [token, router]);
  useEffect(join, [join]);
  if (!error) return <main className="invite-page"><p>Проверяем приглашение</p></main>;
  const full = error.status === 409;
  return <main className="invite-page"><span className="warning-icon" aria-hidden="true">!</span><h1>{full ? 'Не удалось присоединиться к поездке' : 'Не удалось открыть приглашение'}</h1><p>{full ? 'В поездке уже 50 участников. Попросите Владельца освободить место и отправить новую ссылку' : 'Ссылка приглашения недействительна'}</p>{!full && <p>Попросите Владельца отправить новую ссылку</p>}<Link className="button primary" href="/trips">Перейти к моим поездкам</Link><Link className="button secondary" href="/login">На экран входа</Link><button className="secondary" onClick={join}>Повторить</button></main>;
}
