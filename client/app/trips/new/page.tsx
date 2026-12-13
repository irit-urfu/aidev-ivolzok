'use client';

import { FormEvent, useState } from 'react';
import { useRouter } from 'next/navigation';
import { Currency, request, Trip } from '@/lib/api/client';
import { BackLink, Spinner } from '@/components/ui';

const currencies: Currency[] = ['RUB', 'USD', 'EUR', 'KZT', 'GEL', 'AMD', 'BYN', 'TRY'];
export default function NewTripPage() {
  const router = useRouter();
  const [title, setTitle] = useState(''); const [start, setStart] = useState(''); const [end, setEnd] = useState(''); const [currency, setCurrency] = useState<Currency>('RUB');
  const [error, setError] = useState(''); const [titleError, setTitleError] = useState(''); const [saving, setSaving] = useState(false);
  async function submit(event: FormEvent) {
    event.preventDefault(); setError(''); setTitleError('');
    if (!title.trim() || title.trim().length > 100) { setTitleError('Введите название поездки'); return; }
    if (end < start) { setError('Дата окончания не может быть раньше даты начала'); return; }
    setSaving(true);
    try { const trip = await request<Trip>('/trips', { method: 'POST', body: JSON.stringify({ title: title.trim(), start_date: start, end_date: end, currency }) }); router.push(`/trips/${trip.id}`); }
    catch (cause) { setError((cause as { message: string }).message); } finally { setSaving(false); }
  }
  return <main className="page"><header><BackLink href="/trips" label="Отмена" /><h1>Новая поездка</h1></header><form className="card form" onSubmit={submit}><label htmlFor="title">Название</label><input id="title" value={title} onChange={event => setTitle(event.target.value)} maxLength={101} />{titleError && <p className="error">{titleError}</p>}<label htmlFor="start">Дата начала</label><input id="start" type="date" value={start} onChange={event => setStart(event.target.value)} /><label htmlFor="end">Дата окончания</label><input id="end" type="date" value={end} onChange={event => setEnd(event.target.value)} />{error && <p className="error">{error}</p>}<label htmlFor="currency">Валюта</label><select id="currency" value={currency} onChange={event => setCurrency(event.target.value as Currency)}>{currencies.map(value => <option key={value}>{value}</option>)}</select><div className="banner info">Валюту поездки нельзя изменить после создания</div><button className="primary" disabled={saving}>{saving && <Spinner />}Создать поездку</button></form></main>;
}
