'use client';

import { useState } from 'react';
import { ApiError, Expense, FeedItem, request, Trip } from '@/lib/api/client';
import { Icon } from '@/components/Icon';

export function ExpenseFeed({ trip, items, setItems, nextCursor, onEdit, actor, onTransfer, reload }: {
  actor?: number; onTransfer: (item: FeedItem) => void; reload: () => void;
  trip: Trip; items: FeedItem[]; setItems: (items: FeedItem[]) => void; nextCursor: string | null; onEdit: (expense: Expense) => void;
}) {
  const [deleting, setDeleting] = useState<FeedItem | null>(null);
  const [error, setError] = useState('');
  const [cursor, setCursor] = useState(nextCursor);
  const [loadingMore, setLoadingMore] = useState(false);
  const names = new Map(trip.members.map(member => [member.user_id, member.display_name]));
  async function remove() {
    if (!deleting) return;
    try {
      await request<void>(`/trips/${trip.id}/${deleting.kind === 'EXPENSE' ? 'expenses' : 'transfers'}/${deleting.id}`, { method: 'DELETE' });
      setItems(items.filter(item => !(item.kind === deleting.kind && item.id === deleting.id)));
      setDeleting(null);
    } catch (cause) { setError((cause as ApiError).message); }
  }
  async function more() {
    setLoadingMore(true);
    try {
      const page = await request<{ items: FeedItem[]; next_cursor: string | null }>(`/trips/${trip.id}/feed?cursor=${encodeURIComponent(cursor ?? '')}`);
      setItems([...items, ...page.items]); setCursor(page.next_cursor);
    } catch { setError('Не удалось загрузить операции'); }
    finally { setLoadingMore(false); }
  }
  return <>
    {error && <div className="banner danger-banner">{error}</div>}
    {items.length === 0 ? <div className="empty"><span className="empty-icon"><Icon name="receipt" size={24} /></span><p>Операций пока нет. Добавьте первую трату или перевод</p></div> :
      <div className="trip-list">{items.map(item => <article className="card operation-card" key={`${item.kind}-${item.id}`}>
        <div className="operation-heading"><span className="operation-icon"><Icon name={item.kind === 'EXPENSE' ? 'receipt' : 'transfer'} /></span><div>{item.kind === 'EXPENSE' ? <h2>{item.expense?.title}</h2> : <h2>{names.get(item.transfer?.sender_id ?? 0)} → {names.get(item.transfer?.receiver_id ?? 0)}</h2>}<p>{formatDate(item.date)}</p></div><strong>{formatMoney(item.amount_cents)} {trip.currency}</strong></div>
        {item.kind === 'EXPENSE' && item.expense && <p className="operation-meta">Оплатил: {names.get(item.expense.payer_id)} · Участников: {item.expense.participant_ids.length}</p>}
        {item.transfer && <span className={`badge status-${item.transfer.status.toLowerCase()}`}>{({ PENDING: 'Ожидает подтверждения', CONFIRMED: 'Подтверждён', REJECTED: 'Отклонён' })[item.transfer.status]}</span>}
        {trip.status === 'ACTIVE' && item.transfer?.status === 'PENDING' && item.transfer.receiver_id === actor &&
          ['CONFIRMED','REJECTED'].map(decision => <button key={decision} onClick={async () => {
            try { await request(`/trips/${trip.id}/transfers/${item.id}/decision`, {method:'POST',body:JSON.stringify({decision,version:item.version})}); reload(); }
            catch (e) {setError((e as ApiError).message);}
          }}>{decision === 'CONFIRMED' ? 'Подтвердить' : 'Отклонить'}</button>)}
        {(item.permissions.can_edit || item.permissions.can_delete) && <div className="operation-actions">{item.permissions.can_edit && <button className="icon-button secondary" aria-label="Редактировать" onClick={() => item.expense ? onEdit(item.expense) : onTransfer(item)}><Icon name="pencil" /></button>}{item.permissions.can_delete && <button className="icon-button danger" aria-label="Удалить" onClick={() => setDeleting(item)}><Icon name="trash" /></button>}</div>}
      </article>)}</div>}
    {loadingMore && <p>Загружаем следующие операции</p>}
    {cursor && <button className="secondary" onClick={more}>Загрузить ещё</button>}
    {deleting && <div className="backdrop"><div className="dialog" role="dialog" aria-modal="true" aria-labelledby="delete-title"><h2 id="delete-title">Удалить операцию?</h2><p>{deleting.expense?.title}</p><button className="danger" onClick={remove}><Icon name="trash" />Удалить</button><button onClick={() => setDeleting(null)}>Отмена</button></div></div>}
  </>;
}

export function formatMoney(cents: number) {
  return (cents / 100).toLocaleString('ru-RU', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}
function formatDate(value: string) {
  return new Intl.DateTimeFormat('ru-RU', { day: '2-digit', month: '2-digit', year: 'numeric', timeZone: 'UTC' }).format(new Date(`${value}T00:00:00Z`));
}
