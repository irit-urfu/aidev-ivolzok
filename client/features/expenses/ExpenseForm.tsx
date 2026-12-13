'use client';

import { FormEvent, useState } from 'react';
import { ApiError, Expense, request, Trip } from '@/lib/api/client';
import { Icon } from '@/components/Icon';
import { Spinner } from '@/components/ui';
import { formatMoney } from './ExpenseFeed';

export function ExpenseForm({ trip, expense, onSaved, onCancel }: {
  trip: Trip; expense?: Expense; onSaved: (expense: Expense) => void; onCancel: () => void;
}) {
  const activeMembers = trip.members.filter(member => member.status === 'ACTIVE');
  const [title, setTitle] = useState(expense?.title ?? '');
  const [amount, setAmount] = useState(expense ? (expense.amount_cents / 100).toString() : '0.00');
  const [date, setDate] = useState(expense?.date ?? trip.start_date);
  const [payer, setPayer] = useState(expense?.payer_id ?? activeMembers[0]?.user_id);
  const [participants, setParticipants] = useState<number[]>(expense?.participant_ids ?? activeMembers.map(member => member.user_id));
  const [error, setError] = useState('');
  const [saving, setSaving] = useState(false);
  const [conflict, setConflict] = useState(false);
  const cents = Math.round(Number(amount.replace(',', '.')) * 100);
  const shares = split(cents, participants);
  const heading = expense ? 'Редактирование траты' : 'Новая трата';
  async function submit(event: FormEvent) {
    event.preventDefault(); setError('');
    if (!title.trim()) { setError('Введите название'); return; }
    if (!Number.isFinite(cents) || cents <= 0) { setError('Сумма должна быть больше 0'); return; }
    if (!participants.length) { setError('Выберите хотя бы одного участника'); return; }
    if (date < trip.start_date || date > trip.end_date) { setError('Дата вне границ поездки'); return; }
    setSaving(true);
    try {
      const saved = await request<Expense>(expense ? `/trips/${trip.id}/expenses/${expense.id}` : `/trips/${trip.id}/expenses`, {
        method: expense ? 'PUT' : 'POST', headers: { 'Idempotency-Key': crypto.randomUUID() },
        body: JSON.stringify({ title, amount_cents: cents, date, payer_id: payer, participant_ids: participants, ...(expense ? { version: expense.version } : {}) }),
      });
      onSaved(saved);
    } catch (cause) {
      if ((cause as ApiError).status === 409) setConflict(true); else setError((cause as ApiError).message);
    } finally { setSaving(false); }
  }
  if (conflict) return <div className="backdrop"><div className="dialog" role="dialog" aria-modal="true" aria-labelledby="conflict-title"><h2 id="conflict-title">Конфликт версий</h2><p>Трата была изменена другим участником. Данные обновлены, проверьте изменения перед сохранением</p><button className="primary" onClick={onCancel}>Обновить</button></div></div>;
  return <div className="backdrop"><section className="dialog expense-sheet" role="dialog" aria-modal="true" aria-labelledby="expense-title-heading">
    <header className="sheet-header"><span className="sheet-handle" /><div><h2 id="expense-title-heading">{heading}</h2><button className="icon-button" aria-label="Закрыть" onClick={onCancel}><Icon name="close" size={24} /></button></div></header>
    <form className="form" onSubmit={submit}>
      <div className="field"><label htmlFor="expense-name">Название</label><input id="expense-name" value={title} onChange={event => setTitle(event.target.value)} maxLength={100} placeholder="Например, ужин" /></div>
      <div className="field"><label htmlFor="expense-amount">Сумма</label><div className="money-input"><input id="expense-amount" inputMode="decimal" value={amount} onChange={event => setAmount(event.target.value)} /><span>{trip.currency}</span></div></div>
      <div className="field"><label htmlFor="expense-date">Дата</label><input id="expense-date" type="date" value={date} onChange={event => setDate(event.target.value)} /></div>
      <div className="field"><label htmlFor="expense-payer">Кто оплатил</label><select id="expense-payer" value={payer} onChange={event => setPayer(Number(event.target.value))}>{activeMembers.map(member => <option key={member.user_id} value={member.user_id}>{member.display_name}</option>)}</select></div>
      <fieldset><legend>Участники деления</legend><button className="text-link select-all" type="button" onClick={() => setParticipants(participants.length === activeMembers.length ? [] : activeMembers.map(member => member.user_id))}>{participants.length === activeMembers.length ? 'Снять всех' : 'Выбрать всех'}</button>{activeMembers.map(member => <label className="checkbox-label" key={member.user_id}><input type="checkbox" checked={participants.includes(member.user_id)} onChange={event => setParticipants(event.target.checked ? [...participants, member.user_id] : participants.filter(id => id !== member.user_id))} /><span>{member.display_name}</span></label>)}</fieldset>
      {cents > 0 && participants.length > 0 && <div className="split-preview"><strong>Каждый платит по ~{formatMoney(Math.floor(cents / participants.length))} {trip.currency}</strong>{shares.map(share => <div key={share.userId}><span>{activeMembers.find(member => member.user_id === share.userId)?.display_name}</span><span>{formatMoney(share.amount)} {trip.currency}</span></div>)}<div className="split-total"><span>Сумма долей</span><strong>{formatMoney(cents)} {trip.currency}</strong></div></div>}
      <p className="hint">Сумма делится поровну между выбранными участниками. Неделимый остаток в копейках распределяется по ID</p>
      {error && <p className="error">{error}</p>}<button className="primary" disabled={saving}>{saving && <Spinner />}Сохранить трату</button>
    </form>
  </section></div>;
}

function split(amount: number, ids: number[]) {
  if (amount <= 0 || !ids.length) return [];
  const sorted = [...ids].sort((a, b) => a - b); const base = Math.floor(amount / sorted.length); const remainder = amount % sorted.length;
  return sorted.map((userId, index) => ({ userId, amount: base + (index < remainder ? 1 : 0) }));
}
