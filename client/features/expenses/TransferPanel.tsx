'use client';
import { useEffect, useState } from 'react';
import { ApiError, FeedItem, request, Trip } from '@/lib/api/client';
import { formatMoney } from './ExpenseFeed';

export function TransferForm({ trip, actor, item, close, saved }: { trip: Trip; actor?: number; item?: FeedItem; close: () => void; saved: () => void }) {
  const members = trip.members.filter(m => m.status === 'ACTIVE' && m.user_id !== actor);
  const [receiver, setReceiver] = useState(item?.transfer?.receiver_id ?? 0);
  const [amount, setAmount] = useState(item ? String(item.amount_cents / 100) : '');
  const [date, setDate] = useState(item?.date ?? trip.start_date);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const [key, setKey] = useState(() => crypto.randomUUID());
  return <div className="backdrop"><form className="dialog" role="dialog" aria-label="Перевод"
    onChange={() => setKey(crypto.randomUUID())}
    onSubmit={async e => {
      e.preventDefault();
      if (busy) return;
      setBusy(true);
      try {
        await request(`/trips/${trip.id}/transfers${item ? '/' + item.id : ''}`, {
          method: item ? 'PUT' : 'POST', headers: {'Idempotency-Key':key},
          body: JSON.stringify({receiver_id:receiver, amount_cents:Math.round(Number(amount)*100), date, version:item?.version})
        });
        saved();
      } catch (cause) { setError((cause as ApiError).message); } finally { setBusy(false); }
    }}>
    <h2>{item ? 'Изменить перевод' : 'Новый перевод'}</h2>
    <p>Сначала отправьте деньги через свой банк. Здесь вы фиксируете перевод для получателя.</p>
    <label>Получатель<select required value={receiver || ''} onChange={e => setReceiver(Number(e.target.value))}>
      <option value="">Выберите участника</option>{members.map(m => <option key={m.user_id} value={m.user_id}>{m.display_name}</option>)}</select></label>
    <label>Сумма<input required type="number" step="0.01" min="0.01" max="10000000" value={amount} onChange={e => setAmount(e.target.value)} /></label>
    <label>Дата<input required type="date" min={trip.start_date} max={trip.end_date} value={date} onChange={e => setDate(e.target.value)} /></label>
    {error && <p role="alert">{error}</p>}
    <button className="primary" disabled={busy || !actor}>Сохранить перевод</button><button type="button" onClick={close}>Отмена</button>
  </form></div>;
}

type Debt = { debtor_id:number; creditor_id:number; debtor_name:string; creditor_name:string; amount_cents:number };
export function DebtPanel({trip}:{trip:Trip}) {
  const [filter,setFilter] = useState('all');
  const [page,setPage] = useState<{items:Debt[];personal_balance_cents:number}>();
  const [error,setError] = useState('');
  useEffect(() => {
    let active = true;
    setError(''); setPage(undefined);
    request<NonNullable<typeof page>>(`/trips/${trip.id}/debts?filter=${filter}`).then(p => { if(active) setPage(p); })
      .catch(e => { if(active) setError(e.message); });
    return () => {active=false;};
  },[trip.id,filter]);
  return <section><label>Показать<select value={filter} onChange={e=>setFilter(e.target.value)}><option value="all">Все долги</option><option value="my">Мои долги</option></select></label>
    {error && <p role="alert">{error}</p>}
    {page && <><p>Личный баланс: {formatMoney(page.personal_balance_cents)} {trip.currency}</p>
    {page.items.length === 0 && <p>Долгов нет</p>}
    {page.items.map(d=><div className="card" key={d.debtor_id+'-'+d.creditor_id}><span>{d.debtor_name} → {d.creditor_name}</span> <strong>{formatMoney(d.amount_cents)} {trip.currency}</strong></div>)}</>}</section>;
}
