'use client';

import { useRouter } from 'next/navigation';
import { useEffect, useRef, useState } from 'react';
import { request, Trip, User } from '@/lib/api/client';
import { BackLink, Spinner } from '@/components/ui';

export default function ProfilePage() {
  const router = useRouter();
  const [profile, setProfile] = useState<User | null>(null);
  const [name, setName] = useState('');
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');
  const [saving, setSaving] = useState(false);
  const [confirming, setConfirming] = useState(false);
  useEffect(() => { request<User>('/profile').then(data => { setProfile(data); setName(data.display_name); }).catch(() => setError('Не удалось загрузить профиль')); }, []);
  async function save() {
    setMessage(''); setError('');
    if (!name.trim() || name.trim().length > 50) { setError('Имя должно содержать от 1 до 50 непробельных символов'); return; }
    setSaving(true);
    try { const data = await request<User>('/profile', { method: 'PUT', body: JSON.stringify({ display_name: name.trim() }) }); setProfile(data); setMessage('Имя успешно обновлено'); }
    catch (cause) { setError((cause as { message: string }).message); } finally { setSaving(false); }
  }
  async function logout() { await request<void>('/auth/logout', { method: 'POST' }); router.push('/login'); }
  return <main className="page"><header><BackLink href="/trips" label="Назад к поездкам" /><h1>Профиль пользователя</h1></header>{profile && <><div className="card form"><label htmlFor="profile-email">Email</label><input id="profile-email" value={profile.email} disabled /><span className="hint">Привязано к аккаунту</span><label htmlFor="display-name">Отображаемое имя</label><input id="display-name" value={name} maxLength={51} onChange={event => setName(event.target.value)} />{error && <p className="error">{error}</p>}<button className="primary" onClick={save} disabled={saving}>{saving && <Spinner />}Сохранить</button></div>{message && <div className="toast" role="status">{message}</div>}<button className="danger-text" onClick={() => setConfirming(true)}>Выйти из аккаунта</button></>}{confirming && <div className="backdrop"><div className="dialog" role="dialog" aria-modal="true"><h2>Выйти из аккаунта?</h2><button className="danger" onClick={logout}>Выйти</button><button onClick={() => setConfirming(false)}>Отмена</button></div></div>}</main>;
}
