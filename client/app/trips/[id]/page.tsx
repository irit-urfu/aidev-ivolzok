'use client';

import Link from 'next/link';
import { useParams } from 'next/navigation';
import { useEffect, useState } from 'react';
import { request, Trip } from '@/lib/api/client';
import { BackLink } from '@/components/ui';

export default function TripPage() {
  const id = useParams<{ id: string }>().id;
  const [trip, setTrip] = useState<Trip | null>(null);
  const [error, setError] = useState('');
  useEffect(() => { request<Trip>(`/trips/${id}`).then(setTrip).catch(cause => setError(cause.message)); }, [id]);
  if (error) return <main className="page"><div className="banner danger-banner">{error}</div></main>;
  if (!trip) return <main className="page"><p>Загружаем поездку</p></main>;
  return <main className="page"><header className="title-row"><BackLink href="/trips" /><h1>{trip.title}</h1><Link className="icon-link" href={`/trips/${id}/settings`} aria-label="Настройки поездки">Настройки</Link></header><p>{trip.start_date} – {trip.end_date} <span className="badge">{trip.currency}</span></p>{trip.status === 'CLOSED' && <div className="banner closed">Поездка закрыта. Добавление и изменение операций заблокировано</div>}<nav className="tabs"><button className="active">Лента операций</button><button>Баланс и долги</button></nav><div className="banner info">Операций пока нет. Добавьте первую трату или перевод</div>{trip.status === 'ACTIVE' && <div className="action-bar"><button className="primary">+ Трата</button><button className="secondary">+ Перевод</button></div>}</main>;
}
