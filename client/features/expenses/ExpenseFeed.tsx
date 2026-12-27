'use client';

import { useEffect, useState } from 'react';
import { ApiError, Expense, FeedItem, request, Trip } from '@/lib/api/client';
import { Icon } from '@/components/Icon';

export type FeedKindFilter = 'ALL' | 'EXPENSE' | 'TRANSFER';

const filterLabels: { value: FeedKindFilter; label: string }[] = [
  { value: 'ALL', label: 'Все' },
  { value: 'EXPENSE', label: 'Траты' },
  { value: 'TRANSFER', label: 'Переводы' },
];

export function ExpenseFeed({
  trip, items, nextCursor, loading, loadingMore, loadError, moreError, onLoadMore, onDeleted, onEdit, actor, onTransfer, reload, kind, onKindChange,
}: {
  actor?: number; kind: FeedKindFilter; onKindChange: (kind: FeedKindFilter) => void;
  onTransfer: (item: FeedItem) => void; reload: () => void;
  trip: Trip; items: FeedItem[]; nextCursor: string | null; loading: boolean; loadingMore: boolean; loadError: boolean; moreError: string;
  onLoadMore: () => void; onDeleted: (item: FeedItem) => void; onEdit: (expense: Expense) => void;
}) {
  const [deleting, setDeleting] = useState<FeedItem | null>(null);
  const [expandedExpenseIds, setExpandedExpenseIds] = useState<Set<number>>(new Set());
  const [error, setError] = useState('');
  useEffect(() => { setError(''); }, [kind]);
  const names = new Map(trip.members.map(member => [member.user_id, member.display_name]));
  const emptyMessage = kind === 'EXPENSE'
    ? 'Трат пока нет'
    : kind === 'TRANSFER'
      ? 'Переводов пока нет'
      : 'Операций пока нет. Добавьте первую трату или перевод';
  async function remove() {
    if (!deleting) return;
    setError('');
    try {
      await request<void>(`/trips/${trip.id}/${deleting.kind === 'EXPENSE' ? 'expenses' : 'transfers'}/${deleting.id}`, { method: 'DELETE' });
      onDeleted(deleting);
      setDeleting(null);
    } catch (cause) { setError((cause as ApiError).message); }
  }
  return <>
    <div className="filter-tabs" role="group" aria-label="Фильтр операций">
      {filterLabels.map(option => (
        <button key={option.value} type="button" className={kind === option.value ? 'active' : ''} aria-pressed={kind === option.value} onClick={() => onKindChange(option.value)}>{option.label}</button>
      ))}
    </div>
    {error && <div className="banner danger-banner">{error}</div>}
    {loading && items.length === 0 ? <p>Загружаем операции</p> : items.length === 0 ? (!loadError && <div className="empty"><span className="empty-icon"><Icon name="receipt" size={24} /></span><p>{emptyMessage}</p></div>) :
      <div className="trip-list">{items.map(item => <article className="card operation-card" key={`${item.kind}-${item.id}`}>
        <div className="operation-heading"><span className="operation-icon"><Icon name={item.kind === 'EXPENSE' ? 'receipt' : 'transfer'} /></span><div>{item.kind === 'EXPENSE' ? <h2>{item.expense?.title}</h2> : <h2>{names.get(item.transfer?.sender_id ?? 0)} → {names.get(item.transfer?.receiver_id ?? 0)}</h2>}<p>{formatDate(item.date)}</p></div><strong>{formatMoney(item.amount_cents)} {trip.currency}</strong></div>
        {item.kind === 'EXPENSE' && item.expense && <>
          <p className="operation-meta">Оплатил: {names.get(item.expense.payer_id)} · Участников: {item.expense.participant_ids.length}</p>
          <button
            type="button"
            className="text-link expense-shares-toggle"
            aria-expanded={expandedExpenseIds.has(item.expense.id)}
            aria-controls={`expense-shares-${item.expense.id}`}
            onClick={() => setExpandedExpenseIds(current => {
              const next = new Set(current);
              if (next.has(item.expense!.id)) next.delete(item.expense!.id);
              else next.add(item.expense!.id);
              return next;
            })}
          >{expandedExpenseIds.has(item.expense.id) ? 'Скрыть доли' : 'Показать доли'}</button>
          {expandedExpenseIds.has(item.expense.id) && <div className="split-preview expense-shares" id={`expense-shares-${item.expense.id}`} role="table" aria-label="Доли участников">
            {item.expense.splits.map(split => <div key={split.user_id} role="row">
              <span>{names.get(split.user_id)}</span>
              <span>{formatMoney(split.share_amount_cents)} {trip.currency}</span>
            </div>)}
            <div className="split-total" role="row"><span>Сумма долей</span><strong>{formatMoney(item.expense.splits.reduce((sum, split) => sum + split.share_amount_cents, 0))} {trip.currency}</strong></div>
          </div>}
        </>}
        {item.transfer && <span className={`badge status-${item.transfer.status.toLowerCase()}`}>{({ PENDING: 'Ожидает подтверждения', CONFIRMED: 'Подтверждён', REJECTED: 'Отклонён' })[item.transfer.status]}</span>}
        {trip.status === 'ACTIVE' && item.transfer?.status === 'PENDING' && item.transfer.receiver_id === actor &&
          ['CONFIRMED','REJECTED'].map(decision => <button key={decision} onClick={async () => {
            setError('');
            try { await request(`/trips/${trip.id}/transfers/${item.id}/decision`, {method:'POST',body:JSON.stringify({decision,version:item.version})}); reload(); }
            catch (e) {setError((e as ApiError).message);}
          }}>{decision === 'CONFIRMED' ? 'Подтвердить' : 'Отклонить'}</button>)}
        {(item.permissions.can_edit || item.permissions.can_delete) && <div className="operation-actions">{item.permissions.can_edit && <button className="icon-button secondary" aria-label="Редактировать" onClick={() => item.expense ? onEdit(item.expense) : onTransfer(item)}><Icon name="pencil" /></button>}{item.permissions.can_delete && <button className="icon-button danger" aria-label="Удалить" onClick={() => setDeleting(item)}><Icon name="trash" /></button>}</div>}
      </article>)}</div>}
    {moreError && <div className="banner danger-banner">{moreError}<button type="button" disabled={loadingMore} onClick={onLoadMore}>Повторить</button></div>}
    {loadingMore && <p>Загружаем следующие операции</p>}
    {nextCursor && <button className="secondary" disabled={loadingMore} onClick={onLoadMore}>Загрузить ещё</button>}
    {deleting && <div className="backdrop"><div className="dialog" role="dialog" aria-modal="true" aria-labelledby="delete-title"><h2 id="delete-title">Удалить операцию?</h2><p>{deleting.expense?.title}</p><button className="danger" onClick={remove}><Icon name="trash" />Удалить</button><button onClick={() => setDeleting(null)}>Отмена</button></div></div>}
  </>;
}

export function formatMoney(cents: number) {
  return (cents / 100).toLocaleString('ru-RU', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}
function formatDate(value: string) {
  return new Intl.DateTimeFormat('ru-RU', { day: '2-digit', month: '2-digit', year: 'numeric', timeZone: 'UTC' }).format(new Date(`${value}T00:00:00Z`));
}
