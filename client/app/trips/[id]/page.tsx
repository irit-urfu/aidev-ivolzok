'use client';

import Link from 'next/link';
import { useParams } from 'next/navigation';
import { useCallback, useEffect, useRef, useState } from 'react';
import { Expense, FeedItem, request, Trip } from '@/lib/api/client';
import { BackLink } from '@/components/ui';
import { Icon } from '@/components/Icon';
import { ExpenseFeed, FeedKindFilter } from '@/features/expenses/ExpenseFeed';
import { ExpenseForm } from '@/features/expenses/ExpenseForm';

import { DebtPanel, TransferForm } from '@/features/expenses/TransferPanel';

export default function TripPage() {
  const id = useParams<{ id: string }>().id;
  const [balance,setBalance] = useState(false);
  const [kind, setKind] = useState<FeedKindFilter>('ALL');
  const [transfer,setTransfer] = useState<{item?:FeedItem} | null>(null);
  const [actor,setActor] = useState<number>();
  useEffect(() => { request<{id:number}>('/profile').then(p=>setActor(p.id)).catch(()=>{}); },[]);
  const [trip, setTrip] = useState<Trip | null>(null);
  const [items, setItems] = useState<FeedItem[]>([]);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [error, setError] = useState('');
  const [feedError, setFeedError] = useState('');
  const [form, setForm] = useState<{ expense?: Expense } | null>(null);
  const loadSeq = useRef(0);
  const load = useCallback(async (targetKind: FeedKindFilter = kind) => {
    const seq = ++loadSeq.current;
    setFeedError('');
    try {
      const query = targetKind === 'ALL' ? '' : `&kind=${targetKind}`;
      const feed = await request<{ items: FeedItem[]; next_cursor: string | null }>(`/trips/${id}/feed?limit=50${query}`);
      if (seq !== loadSeq.current) return;
      setItems(feed.items); setNextCursor(feed.next_cursor);
    } catch {
      if (seq === loadSeq.current) setFeedError('Не удалось загрузить операции');
    }
  }, [id, kind]);
  useEffect(() => { request<Trip>(`/trips/${id}`).then(setTrip).catch(cause => setError(cause.message)); }, [id]);
  useEffect(() => { load(kind); }, [load, kind]);
  function selectKind(nextKind: FeedKindFilter) {
    if (nextKind === kind) return;
    setNextCursor(null);
    setKind(nextKind);
  }
  function saved(expense: Expense) {
    if (kind === 'TRANSFER') {
      setKind('ALL');
    } else {
      setItems([...items.filter(item => !(item.kind === 'EXPENSE' && item.id === expense.id)), { kind: 'EXPENSE', id: expense.id, date: expense.date, amount_cents: expense.amount_cents, version: expense.version, permissions: { can_edit: true, can_delete: true }, expense }]);
    }
    setForm(null);
  }
  if (error) return <main className="page"><div className="banner danger-banner">{error}</div></main>;
  if (!trip) return <main className="page"><p>Загружаем поездку</p><div className="skeleton" /><div className="skeleton" /></main>;
  return <main className="page"><header className="title-row"><BackLink href="/trips" /><h1>{trip.title}</h1><Link className="icon-button" href={`/trips/${id}/settings`} aria-label="Настройки поездки"><Icon name="settings" size={24} /></Link></header><div className="trip-meta"><span>{trip.start_date} – {trip.end_date}</span><span className="badge">{trip.currency}</span></div>{trip.status === 'CLOSED' && <div className="banner closed">Поездка закрыта. Добавление и изменение операций заблокировано</div>}<nav className="tabs"><button className={balance ? "" : "active"} onClick={()=>setBalance(false)}>Лента операций</button><button className={balance ? "active" : ""} onClick={()=>setBalance(true)}>Баланс и долги</button></nav>{feedError && <div className="banner danger-banner">Не удалось загрузить операции<button onClick={() => load(kind)}>Повторить</button></div>}<>{balance ? <DebtPanel trip={trip}/> : <ExpenseFeed actor={actor} kind={kind} onKindChange={selectKind} onTransfer={item=>setTransfer({item})} reload={() => load(kind)} trip={trip} items={items} setItems={setItems} nextCursor={nextCursor} onEdit={expense => setForm({ expense })} />}</>{trip.status === 'ACTIVE' && <div className="action-bar"><button className="primary" aria-label="+ Трата" onClick={() => setForm({})}><Icon name="plus" />Трата</button><button className="secondary" onClick={()=>setTransfer({})}><Icon name="plus" />Перевод</button></div>}{transfer && <TransferForm trip={trip} actor={actor} item={transfer.item} close={()=>setTransfer(null)} saved={()=>{setTransfer(null);setBalance(false);if (kind === 'EXPENSE') setKind('ALL'); else load(kind);}}/>}{form && <ExpenseForm trip={trip} expense={form.expense} onSaved={saved} onCancel={() => setForm(null)} />}</main>;
}
