import { expect, Page, Route, test } from '@playwright/test';

const trip = {
  id: 7, title: 'Кавказ 2026', start_date: '2026-11-01', end_date: '2026-11-10',
  currency: 'RUB', status: 'ACTIVE', role: 'OWNER', can_edit: true, can_close: true,
  members: [
    { user_id: 2, display_name: 'Иван Козлов', role: 'OWNER', status: 'ACTIVE' },
    { user_id: 5, display_name: 'Алексей', role: 'MEMBER', status: 'ACTIVE' },
  ],
};
const json = (route: Route, body: unknown, status = 200) => route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) });
const api = (page: Page, method: string, path: string, body: unknown, status = 200) => page.route(`**/api/${path}`, route => route.request().method() === method ? json(route, body, status) : route.fallback());

test('A UI: валидирует email, показывает лимит и отправляет код', async ({ page }) => {
  await page.goto('/login');
  await page.getByRole('button', { name: 'Получить код' }).click();
  await expect(page.getByText('Введите корректный email-адрес')).toBeVisible();
  await api(page, 'POST', 'auth/request-code', { error: { code: 'rate_limited', message: 'Слишком много запросов' } }, 429);
  await page.getByLabel('Email').fill('user@example.com');
  await page.getByRole('button', { name: 'Получить код' }).click();
  await expect(page.getByText(/Слишком много запросов/)).toBeVisible();
  await api(page, 'POST', 'auth/request-code', { message: 'Если адрес допустим, код отправлен' });
  await page.getByRole('button', { name: 'Получить код' }).click();
  await expect(page).toHaveURL(/\/login\/code\?email=user%40example.com/);
});

test('A UI: проверяет код и открывает отложенную поездку', async ({ page }) => {
  await api(page, 'POST', 'auth/verify-code', { user: { id: 1, email: 'user@example.com', display_name: 'Участник 1' }, pending_trip_id: 7 });
  await page.goto('/login/code?email=user%40example.com&invite=1');
  await expect(page.getByText('Мы отправили код на user@example.com')).toBeVisible();
  await page.getByLabel('Код из письма').fill('654321');
  await expect(page).toHaveURL(/\/trips\/7$/);
});

test('A UI: различает неверный код и блокировку, повторно отправляет код', async ({ page }) => {
  await api(page, 'POST', 'auth/verify-code', { error: { code: 'validation_failed', message: 'Неверный код. Осталось попыток: 3' } }, 422);
  await api(page, 'POST', 'auth/request-code', { message: 'Если адрес допустим, код отправлен' });
  await page.goto('/login/code?email=user%40example.com');
  await page.getByRole('button', { name: 'Отправить код повторно' }).click();
  await expect(page.getByText('Код отправлен повторно')).toBeVisible();
  await page.getByLabel('Код из письма').fill('111111');
  await expect(page.getByText('Неверный код. Осталось попыток: 3')).toBeVisible();
  await api(page, 'POST', 'auth/verify-code', { error: { code: 'rate_limited', message: 'Превышено число попыток ввода. Доступ заблокирован на 15 минут' } }, 429);
  await page.getByLabel('Код из письма').fill('222222');
  await expect(page.getByLabel('Код из письма')).toBeDisabled();
  await expect(page.getByText(/Доступ заблокирован на 15 минут/)).toBeVisible();
});

test('A UI: редактирует профиль и подтверждает выход', async ({ page }) => {
  await api(page, 'GET', 'profile', { id: 42, email: 'ivan@trip.ru', display_name: 'Участник 42' });
  await api(page, 'PUT', 'profile', { id: 42, email: 'ivan@trip.ru', display_name: 'Иван Тур' });
  await api(page, 'POST', 'auth/logout', {}, 204);
  await page.goto('/profile');
  await expect(page.getByLabel('Email')).toHaveValue('ivan@trip.ru');
  await expect(page.getByLabel('Email')).toBeDisabled();
  await page.getByLabel('Отображаемое имя').fill('Иван Тур');
  await page.getByRole('button', { name: 'Сохранить' }).click();
  await expect(page.getByText('Имя успешно обновлено')).toBeVisible();
  await page.getByRole('button', { name: 'Выйти из аккаунта' }).click();
  await expect(page.getByRole('heading', { name: 'Выйти из аккаунта?' })).toBeVisible();
  await page.getByRole('dialog').getByRole('button', { name: 'Выйти', exact: true }).click();
  await expect(page).toHaveURL(/\/login$/);
});

test('A UI: показывает ошибку имени без сохранения', async ({ page }) => {
  await api(page, 'GET', 'profile', { id: 42, email: 'ivan@trip.ru', display_name: 'Участник 42' });
  await page.goto('/profile');
  await page.getByLabel('Отображаемое имя').fill('   ');
  await page.getByRole('button', { name: 'Сохранить' }).click();
  await expect(page.getByText('Имя должно содержать от 1 до 50 непробельных символов')).toBeVisible();
});

test('B22: список поездок имеет загрузку, пустое состояние и повтор ошибки', async ({ page }) => {
  let release: (() => void) | undefined;
  await page.route('**/api/trips', async route => { await new Promise<void>(resolve => { release = resolve; }); return json(route, { items: [] }); });
  await page.goto('/trips');
  await expect(page.getByText('Загружаем поездки')).toBeVisible();
  release!();
  await expect(page.getByText('У вас пока нет поездок')).toBeVisible();
  await page.unroute('**/api/trips');
  await api(page, 'GET', 'trips', { error: { message: 'network' } }, 500);
  await page.reload();
  await expect(page.getByText('Не удалось загрузить список поездок')).toBeVisible();
  await api(page, 'GET', 'trips', { items: [{ ...trip, joined_at: '2026-10-15T12:00:00Z' }] });
  await page.getByRole('button', { name: 'Повторить' }).click();
  await expect(page.getByRole('link', { name: /Кавказ 2026/ })).toBeVisible();
  await expect(page.getByText('Владелец')).toBeVisible();
});

test('B22: создаёт поездку, валидирует даты и открывает ленту', async ({ page }) => {
  await api(page, 'POST', 'trips', trip, 201);
  await page.goto('/trips/new');
  await page.getByRole('button', { name: 'Создать поездку' }).click();
  await expect(page.getByText('Введите название поездки')).toBeVisible();
  await page.getByLabel('Название').fill('  Кавказ 2026  ');
  await page.getByLabel('Дата начала').fill('2026-11-10');
  await page.getByLabel('Дата окончания').fill('2026-11-01');
  await page.getByRole('button', { name: 'Создать поездку' }).click();
  await expect(page.getByText('Дата окончания не может быть раньше даты начала')).toBeVisible();
  await page.getByLabel('Дата начала').fill('2026-11-01');
  await page.getByLabel('Дата окончания').fill('2026-11-10');
  await page.getByLabel('Валюта').selectOption('RUB');
  await page.getByRole('button', { name: 'Создать поездку' }).click();
  await expect(page).toHaveURL(/\/trips\/7$/);
});

test('B23: владелец обновляет поездку и ротирует ссылку без смены валюты', async ({ page }) => {
  await api(page, 'GET', 'trips/7', trip);
  await api(page, 'PUT', 'trips/7', trip);
  await api(page, 'POST', 'trips/7/invites', { invite_url: 'http://localhost/join/test-invite', expires_at: '2026-12-10T12:00:00Z' }, 201);
  await page.goto('/trips/7/settings');
  await expect(page.getByText('Валюта')).toBeVisible();
  await expect(page.getByLabel('Валюта')).toHaveCount(0);
  await page.getByLabel('Название').fill('Большой Кавказ');
  await page.getByRole('button', { name: 'Сохранить изменения' }).click();
  await expect(page.getByText('Изменения сохранены')).toBeVisible();
  await page.getByRole('button', { name: 'Создать ссылку-приглашение' }).click();
  await expect(page.getByLabel('Ссылка-приглашение')).toHaveValue('http://localhost/join/test-invite');
  await page.getByRole('button', { name: 'Скопировать ссылку' }).click();
  await expect(page.getByText('Ссылка скопирована в буфер обмена')).toBeVisible();
});

test('B23: показывает ошибки дат, выхода и закрытия, выбирает преемника', async ({ page }) => {
  await api(page, 'GET', 'trips/7', trip);
  await api(page, 'PUT', 'trips/7', { error: { message: 'Новые даты не охватывают существующие операции от 2026-11-08' } }, 422);
  await api(page, 'POST', 'trips/7/leave', { status: 'LEFT', new_owner_id: 5 });
  await page.route('**/api/trips/7/close', async route => { await new Promise(resolve => setTimeout(resolve, 250)); return json(route, { error: { message: 'Для закрытия поездки все попарные долги должны быть сведены к 0,00 ₽ и подтверждены все переводы' } }, 409); });
  await page.goto('/trips/7/settings');
  await page.getByRole('button', { name: 'Сохранить изменения' }).click();
  await expect(page.getByText(/Новые даты не охватывают/)).toBeVisible();
  await page.getByRole('button', { name: 'Закрыть поездку' }).click();
  await expect(page.getByRole('dialog')).toContainText('Проверяем долги и переводы');
  await expect(page.getByText(/Для закрытия поездки все попарные долги/)).toBeVisible();
  await page.getByRole('button', { name: 'Покинуть поездку' }).click();
  await page.getByLabel('Новый владелец').selectOption('5');
  await page.getByRole('dialog').getByRole('button', { name: 'Покинуть поездку' }).click();
  await expect(page).toHaveURL(/\/trips$/);
});

test('B23/B24: участнику скрыты действия владельца, закрытая поездка только для чтения', async ({ page }) => {
  const closed = { ...trip, role: 'MEMBER', status: 'CLOSED', can_edit: false, can_close: false };
  await api(page, 'GET', 'trips/7', closed);
  await page.goto('/trips/7');
  await expect(page.getByText('Поездка закрыта. Добавление и изменение операций заблокировано')).toBeVisible();
  await expect(page.getByRole('button', { name: '+ Трата' })).toHaveCount(0);
  await expect(page.getByRole('button', { name: '+ Перевод' })).toHaveCount(0);
  await page.goto('/trips/7/settings');
  await expect(page.getByRole('button', { name: 'Закрыть поездку' })).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Создать ссылку-приглашение' })).toHaveCount(0);
});

test('B21: приглашение различает лимит и нейтральную ошибку без утечки токена', async ({ page }) => {
  await api(page, 'POST', 'invites/test-invite/join', { error: { message: 'limit' } }, 409);
  await page.goto('/join/test-invite');
  await expect(page.getByText('В поездке уже 50 участников. Попросите Владельца освободить место и отправить новую ссылку')).toBeVisible();
  await api(page, 'POST', 'invites/test-invite/join', { error: { message: 'Ссылка приглашения недействительна' } }, 404);
  await page.getByRole('button', { name: 'Повторить' }).click();
  await expect(page.getByText('Ссылка приглашения недействительна', { exact: true })).toBeVisible();
  await expect(page.getByRole('main')).not.toContainText('test-invite');
});

test('B12: успешное приглашение открывает поездку', async ({ page }) => {
  await api(page, 'POST', 'invites/test-invite/join', { trip_id: 7, already_member: false });
  await page.goto('/join/test-invite');
  await expect(page).toHaveURL(/\/trips\/7$/);
});

for (const width of [360, 430]) test(`B25: мобильная вёрстка ${width}px без горизонтальной прокрутки`, async ({ page }) => {
  await page.setViewportSize({ width, height: 844 });
  await api(page, 'GET', 'trips', { items: [{ ...trip, joined_at: '2026-10-15T12:00:00Z' }] });
  await page.goto('/trips');
  expect(await page.evaluate(() => document.documentElement.scrollWidth === document.documentElement.clientWidth)).toBe(true);
  const controls = await page.locator('button, a, input, select').evaluateAll(elements => elements.filter(el => {
    const style = getComputedStyle(el); const rect = el.getBoundingClientRect();
    return style.display !== 'none' && style.visibility !== 'hidden' && rect.width > 0 && rect.height > 0;
  }).map(el => ({ width: el.getBoundingClientRect().width, height: el.getBoundingClientRect().height })));
  for (const control of controls) {
    expect(control.width).toBeGreaterThanOrEqual(44);
    expect(control.height).toBeGreaterThanOrEqual(44);
  }
});
