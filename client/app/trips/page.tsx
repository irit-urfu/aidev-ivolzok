'use client';

import Link from 'next/link';
import { useCallback, useEffect, useState } from 'react';
import { request, TripSummary } from '@/lib/api/client';
import { Brand } from '@/components/ui';

const formatDate = (date: string) => new Intl.DateTimeFormat('ru-RU').format(new Date(`${date}T00:00:00Z`));
export default function TripsPage() {
  const [items, setItems] = useState<TripSummary[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(false);
  const load = useCallback(() => { setLoading(true); setError(false); request<{ items: TripSummary[] }>('/trips').then(data => setItems(data.items)).catch(() => setError(true)).finally(() => setLoading(false)); }, []);
  useEffect(load, [load]);
  return <main className="page"><Brand /><header className="title-row"><h1>Мои поездки</h1><Link className="icon-link" href="/profile" aria-label="Профиль">Профиль</Link></header>{loading && <div className="loading" role="status">Загружаем поездки<div className="skeleton" /><div className="skeleton" /><div className="skeleton" /></div>}{error && <div className="banner danger-banner">Не удалось загрузить список поездок<button onClick={load}>Повторить</button></div>}{!loading && !error && !items.length && <section className="empty"><span className="empty-icon" aria-hidden="true">▱</span><h2>У вас пока нет поездок</h2><p>Создайте новую или перейдите по ссылке-приглашению</p><Link className="button primary" href="/trips/new">Создать поездку</Link></section>}<div className="trip-list">{!loading && !error && items.map(trip => <Link className="card trip-card" href={`/trips/${trip.id}`} key={trip.id}><h2>{trip.title}</h2><p>{formatDate(trip.start_date)} – {formatDate(trip.end_date)}</p><div className="badges"><span className="badge">{trip.currency}</span><span className="badge soft">{trip.role === 'OWNER' ? 'Владелец' : 'Участник'}</span>{trip.status === 'CLOSED' && <span className="badge">Закрыта</span>}</div></Link>)}</div>{!loading && !error && items.length > 0 && <Link className="button primary new-trip" href="/trips/new">+ Новая поездка</Link>}</main>;
}
