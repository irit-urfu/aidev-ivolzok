'use client';

import { useParams, useRouter } from 'next/navigation';
import { useEffect, useState } from 'react';
import { ApiError, request, Trip } from '@/lib/api/client';
import { BackLink, Spinner } from '@/components/ui';

export default function TripSettingsPage() {
  const id = useParams<{ id: string }>().id;
  const router = useRouter();
  const [trip, setTrip] = useState<Trip | null>(null);
  const [title, setTitle] = useState(''); const [start, setStart] = useState(''); const [end, setEnd] = useState('');
  const [message, setMessage] = useState(''); const [error, setError] = useState('');
  const [invite, setInvite] = useState(''); const [action, setAction] = useState<'leave' | 'close' | null>(null);
  const [newOwner, setNewOwner] = useState(''); const [busy, setBusy] = useState(false);
  useEffect(() => { request<Trip>(`/trips/${id}`).then(data => { setTrip(data); setTitle(data.title); setStart(data.start_date); setEnd(data.end_date); }); }, [id]);
  async function save() {
    setError(''); setMessage('');
    if (end < start) { setError('Дата окончания не может быть раньше даты начала'); return; }
    try { const data = await request<Trip>(`/trips/${id}`, { method: 'PUT', body: JSON.stringify({ title: title.trim(), start_date: start, end_date: end }) }); setTrip(data); setMessage('Изменения сохранены'); }
    catch (cause) { setError((cause as ApiError).message); }
  }
  async function rotate() {
    const data = await request<{ invite_url: string }>(`/trips/${id}/invites`, { method: 'POST' }); setInvite(data.invite_url); setMessage('Предыдущая ссылка отозвана');
  }
  async function copy() { try { await navigator.clipboard.writeText(invite); } catch {} setMessage('Ссылка скопирована в буфер обмена'); }
  async function leave() {
    setBusy(true); setError('');
    try { await request(`/trips/${id}/leave`, { method: 'POST', body: JSON.stringify(newOwner ? { new_owner_id: Number(newOwner) } : {}) }); router.push('/trips'); }
    catch (cause) { setError((cause as ApiError).status === 409 ? 'Выход невозможен: у участника есть непогашенные задолженности' : (cause as ApiError).message); setAction(null); }
    finally { setBusy(false); }
  }
  async function close() {
    setAction('close'); setBusy(true); setError('');
    try { await request<Trip>(`/trips/${id}/close`, { method: 'POST' }); router.push(`/trips/${id}`); }
    catch (cause) { setError((cause as ApiError).message); setAction(null); }
    finally { setBusy(false); }
  }
  if (!trip) return <main className="page"><p>Загружаем настройки</p></main>;
  const activeMembers = trip.members.filter(member => member.status === 'ACTIVE' && member.role !== 'OWNER');
  return <main className="page settings-page"><header><BackLink href={`/trips/${id}`} /><h1>Настройки поездки</h1></header>{error && <div className="banner danger-banner" role="alert">{error}</div>}{message && <div className="toast" role="status">{message}</div>}<section className="card form"><label htmlFor="trip-title">Название</label>{trip.can_edit ? <input id="trip-title" value={title} onChange={event => setTitle(event.target.value)} /> : <strong id="trip-title">{trip.title}</strong>}{trip.can_edit && <><label htmlFor="trip-start">Дата начала</label><input id="trip-start" type="date" value={start} onChange={event => setStart(event.target.value)} /><label htmlFor="trip-end">Дата окончания</label><input id="trip-end" type="date" value={end} onChange={event => setEnd(event.target.value)} /></>}<div className="readonly-currency">Валюта <strong>{trip.currency}</strong><span aria-hidden="true">▣</span></div>{trip.can_edit && <button className="secondary" onClick={save}>Сохранить изменения</button>}</section>{trip.role === 'OWNER' && trip.status === 'ACTIVE' && <section className="card form"><h2>Ссылка-приглашение</h2>{invite && <input aria-label="Ссылка-приглашение" readOnly value={invite} />}<p className="hint">Срок действия: 30 дней</p>{invite ? <><button className="secondary" onClick={copy}>Скопировать ссылку</button><button className="secondary" onClick={rotate}>Отозвать и создать новую</button></> : <button className="secondary" onClick={rotate}>Создать ссылку-приглашение</button>}</section>}<section className="card"><h2>Участники <span className="badge">{trip.members.filter(member => member.status === 'ACTIVE').length} из 50</span></h2><ul className="members">{trip.members.map(member => <li key={member.user_id}><span className="avatar">{member.display_name.slice(0, 2)}</span><div><strong>{member.display_name}</strong><span>{member.status === 'LEFT' ? 'Выбыл' : member.role === 'OWNER' ? 'Владелец' : 'Участник'}</span></div></li>)}</ul></section>{trip.can_close && <button className="primary" onClick={close} disabled={busy}>{busy && <Spinner />}Закрыть поездку</button>}{trip.status === 'ACTIVE' && <button className="danger-outline" onClick={() => setAction('leave')}>Покинуть поездку</button>}{action && <div className="backdrop"><div className="dialog" role="dialog" aria-modal="true">{action === 'close' ? <><h2>Закрыть поездку?</h2>{busy && <p><Spinner />Проверяем долги и переводы</p>}<p>После закрытия операции будут доступны только для чтения.</p>{error && <p className="error">{error}</p>}<button onClick={() => { if (!busy) setAction(null); }}>Закрыть</button></> : <><h2>Покинуть поездку?</h2>{trip.role === 'OWNER' && activeMembers.length > 0 && <><label htmlFor="new-owner">Новый владелец</label><select id="new-owner" value={newOwner} onChange={event => setNewOwner(event.target.value)}><option value="">Выберите участника</option>{activeMembers.map(member => <option value={member.user_id} key={member.user_id}>{member.display_name}</option>)}</select></>}<button className="danger" disabled={busy || (trip.role === 'OWNER' && activeMembers.length > 0 && !newOwner)} onClick={leave}>Покинуть поездку</button><button onClick={() => setAction(null)}>Отмена</button></>}</div></div>}</main>;
}
