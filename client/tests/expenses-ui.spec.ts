import { expect, Page, Route, test } from '@playwright/test';

const trip = {
  id: 7, title: 'Кавказ 2026', start_date: '2026-11-01', end_date: '2026-11-10', currency: 'RUB',
  status: 'ACTIVE', role: 'OWNER', can_edit: true, can_close: true,
  members: [
    { user_id: 2, display_name: 'Иван Козлов', role: 'OWNER', status: 'ACTIVE' },
    { user_id: 5, display_name: 'Алексей', role: 'MEMBER', status: 'ACTIVE' },
    { user_id: 8, display_name: 'Шахзод', role: 'MEMBER', status: 'ACTIVE' },
  ],
};
const expense = {
  id: 1, trip_id: 7, title: 'Ужин', date: '2026-11-02', amount_cents: 10000, payer_id: 2,
  participant_ids: [2, 5, 8], splits: [{ user_id: 2, share_amount_cents: 3334 }, { user_id: 5, share_amount_cents: 3333 }, { user_id: 8, share_amount_cents: 3333 }],
  author_id: 2, version: 1, created_at: '2026-11-02T12:00:00Z', updated_at: '2026-11-02T12:00:00Z',
};
const feedItem = { kind: 'EXPENSE', id: 1, date: '2026-11-02', amount_cents: 10000, version: 1, permissions: { can_edit: true, can_delete: true }, expense };
const json = (route: Route, body: unknown, status = 200) => route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) });
const api = (page: Page, method: string, path: string, body: unknown, status = 200) => page.route(`**/api/${path}`, route => route.request().method() === method ? json(route, body, status) : route.fallback());
async function mockTrip(page: Page, items: unknown[] = [feedItem], status = 'ACTIVE') {
  await api(page, 'GET', 'trips/7', { ...trip, status });
  await api(page, 'GET', 'trips/7/feed**', { items, next_cursor: null });
}

test('C UI: лента показывает трату, действия автора и подтверждение удаления', async ({ page }) => {
  await mockTrip(page);
  await api(page, 'DELETE', 'trips/7/expenses/1', {}, 204);
  await page.goto('/trips/7');
  await expect(page.getByText('Ужин')).toBeVisible();
  await page.getByRole('button', { name: 'Удалить' }).click();
  await expect(page.getByRole('dialog')).toContainText('Ужин');
  await page.getByRole('dialog').getByRole('button', { name: 'Удалить' }).click();
  await expect(page.getByText('Операций пока нет. Добавьте первую трату или перевод')).toBeVisible();
});

test('C UI: чужие действия скрыты и ошибка ленты имеет повтор', async ({ page }) => {
  await mockTrip(page, [{ ...feedItem, permissions: { can_edit: false, can_delete: false } }]);
  await page.goto('/trips/7');
  await expect(page.getByRole('button', { name: 'Удалить' })).toHaveCount(0);
  await api(page, 'GET', 'trips/7/feed**', { error: { message: 'network' } }, 500);
  await page.reload();
  await page.getByRole('button', { name: 'Повторить' }).click();
  await expect(page.getByText('Не удалось загрузить операции')).toBeVisible();
});

test('C UI: создаёт трату с остатком и Idempotency-Key', async ({ page }) => {
  await mockTrip(page, []);
  await api(page, 'POST', 'trips/7/expenses', expense, 201);
  await page.goto('/trips/7');
  await page.getByRole('button', { name: '+ Трата' }).click();
  await expect(page.getByRole('dialog', { name: 'Новая трата' })).toBeVisible();
  await page.getByLabel('Название').fill('Ужин');
  await page.getByLabel('Сумма').fill('100,00');
  await page.getByLabel('Дата').fill('2026-11-02');
  await expect(page.getByText(/33,34/)).toBeVisible();
  const sent = page.waitForRequest('**/api/trips/7/expenses');
  await page.getByRole('button', { name: 'Сохранить трату' }).click();
  expect((await sent).headers()['idempotency-key']).toMatch(/^[0-9a-f-]{36}$/);
  await expect(page).toHaveURL(/\/trips\/7$/);
});

test('C UI: редактирование показывает конфликт версии и ошибки валидации', async ({ page }) => {
  await mockTrip(page);
  await api(page, 'PUT', 'trips/7/expenses/1', { error: { message: 'Конфликт версий' } }, 409);
  await page.goto('/trips/7');
  await page.getByRole('button', { name: 'Редактировать' }).click();
  await expect(page.getByLabel('Название')).toHaveValue('Ужин');
  await page.getByLabel('Сумма').fill('0');
  await page.getByRole('button', { name: 'Сохранить трату' }).click();
  await expect(page.getByText('Сумма должна быть больше 0')).toBeVisible();
  await page.getByLabel('Сумма').fill('100');
  await page.getByRole('button', { name: 'Сохранить трату' }).click();
  await expect(page.getByRole('dialog')).toContainText('Трата была изменена другим участником');
});

test('C UI: показывает серверную ошибку 422', async ({ page }) => {
  await mockTrip(page, []);
  await api(page, 'POST', 'trips/7/expenses', { error: { message: 'Проверьте поля запроса' } }, 422);
  await page.goto('/trips/7');
  await page.getByRole('button', { name: '+ Трата' }).click();
  await page.getByLabel('Название').fill('Ужин');
  await page.getByLabel('Сумма').fill('100');
  await page.getByRole('button', { name: 'Сохранить трату' }).click();
  await expect(page.getByText('Проверьте поля запроса')).toBeVisible();
});

for (const width of [360, 430]) test(`C UI: мобильная вёрстка ленты ${width}px`, async ({ page }) => {
  await page.setViewportSize({ width, height: 844 });
  await mockTrip(page);
  await page.goto('/trips/7');
  expect(await page.evaluate(() => document.documentElement.scrollWidth === document.documentElement.clientWidth)).toBe(true);
  const sizes = await page.locator('button, a, input, select').evaluateAll(elements => elements.map(el => ({ width: el.getBoundingClientRect().width, height: el.getBoundingClientRect().height })));
  for (const size of sizes) { expect(size.width).toBeGreaterThanOrEqual(44); expect(size.height).toBeGreaterThanOrEqual(44); }
  await page.getByRole('button', { name: '+ Трата' }).click();
  expect(await page.evaluate(() => document.documentElement.scrollWidth === document.documentElement.clientWidth)).toBe(true);
  const formSizes = await page.getByRole('dialog').locator('button, a, input, select').evaluateAll(elements => elements.map(el => ({ width: el.getBoundingClientRect().width, height: el.getBoundingClientRect().height })));
  for (const size of formSizes) { expect(size.width).toBeGreaterThanOrEqual(44); expect(size.height).toBeGreaterThanOrEqual(44); }
});

test('D UI: проверяет получателя, сумму в копейках и предупреждение о платеже', async ({page}) => {
  await mockTrip(page, []);
  await api(page, 'GET', 'profile', { id: 2, display_name: 'Иван' });
  await api(page, 'POST', 'trips/7/transfers', { id: 1 }, 201);
  await page.goto('/trips/7');
  await page.getByRole('button', {name:'Перевод', exact:true}).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog).toContainText('банк');
  await dialog.getByLabel('Получатель').selectOption('5');
  await dialog.getByLabel('Сумма').fill('0.01');
  const sent = page.waitForRequest('**/api/trips/7/transfers');
  await dialog.getByRole('button', {name:'Сохранить перевод'}).click();
  expect((await sent).postDataJSON()).toMatchObject({ receiver_id:5, amount_cents:1 });
  await expect(dialog).toHaveCount(0);
});

test('D UI: показывает строки долгов и личный баланс', async ({page}) => {
  await mockTrip(page, []);
  await api(page, 'GET', 'trips/7/debts**', {items:[{debtor_id:5,debtor_name:'Алексей',creditor_id:2,creditor_name:'Иван',amount_cents:750}],personal_balance_cents:750});
  await page.goto('/trips/7');
  await page.getByRole('button',{name:'Баланс и долги'}).click();
  await expect(page.getByText('Алексей → Иван')).toBeVisible();
  await expect(page.getByText(/Личный баланс/)).toContainText('7,50');
});

test('изменение траты использует CSRF cookie из контракта API', async ({page,context}) => {
  await context.addCookies([{name:'tripsplit_csrf',value:'test-csrf',url:'http://127.0.0.1:3000'}]);
  await mockTrip(page);
  await api(page,'DELETE','trips/7/expenses/1',{},204);
  await page.goto('/trips/7');
  await page.getByRole('button',{name:'Удалить'}).click();
  const sent=page.waitForRequest('**/api/trips/7/expenses/1');
  await page.getByRole('dialog').getByRole('button',{name:'Удалить'}).click();
  expect((await sent).headers()['x-csrf-token']).toBe('test-csrf');
});

const transferFeedItem = {
  kind: 'TRANSFER', id: 9, date: '2026-11-03', amount_cents: 5000, version: 1,
  permissions: { can_edit: false, can_delete: false },
  transfer: { id: 9, trip_id: 7, sender_id: 5, receiver_id: 2, date: '2026-11-03', amount_cents: 5000, status: 'PENDING', version: 1 },
};

test('L11 UI: фильтрует ленту по типам Все, Траты и Переводы с пагинацией', async ({ page }) => {
  await api(page, 'GET', 'trips/7', trip);
  const transferPage2 = { ...transferFeedItem, id: 10, transfer: { ...transferFeedItem.transfer, id: 10, sender_id: 8, receiver_id: 2 } };
  await page.route('**/api/trips/7/feed**', route => {
    const url = new URL(route.request().url());
    const kind = url.searchParams.get('kind');
    const cursor = url.searchParams.get('cursor');
    if (kind === 'EXPENSE' && cursor === 'exp-p2') {
      return json(route, { items: [{ ...feedItem, id: 2, expense: { ...expense, id: 2, title: 'Завтрак' } }], next_cursor: null });
    }
    if (kind === 'EXPENSE') {
      return json(route, { items: [feedItem], next_cursor: 'exp-p2' });
    }
    if (kind === 'TRANSFER' && cursor === 'tr-p2') {
      return json(route, { items: [transferPage2], next_cursor: null });
    }
    if (kind === 'TRANSFER') {
      return json(route, { items: [transferFeedItem], next_cursor: 'tr-p2' });
    }
    return json(route, { items: [transferFeedItem, feedItem], next_cursor: null });
  });

  await page.goto('/trips/7');
  await expect(page.getByRole('button', { name: 'Все' })).toHaveAttribute('aria-pressed', 'true');
  await expect(page.getByText('Ужин')).toBeVisible();
  await expect(page.getByText('Алексей → Иван Козлов')).toBeVisible();

  await page.getByRole('button', { name: 'Траты' }).click();
  await expect(page.getByRole('button', { name: 'Траты' })).toHaveAttribute('aria-pressed', 'true');
  await expect(page.getByText('Ужин')).toBeVisible();
  await expect(page.getByText('Алексей → Иван Козлов')).toHaveCount(0);

  const loadMoreExp = page.waitForRequest(req => req.url().includes('/api/trips/7/feed') && req.url().includes('kind=EXPENSE') && req.url().includes('cursor=exp-p2'));
  await page.getByRole('button', { name: 'Загрузить ещё' }).click();
  await loadMoreExp;
  await expect(page.getByText('Завтрак')).toBeVisible();

  const trReq = page.waitForRequest(req => req.url().includes('/api/trips/7/feed') && req.url().includes('kind=TRANSFER') && !req.url().includes('cursor='));
  await page.getByRole('button', { name: 'Переводы' }).click();
  await trReq;
  await expect(page.getByRole('button', { name: 'Переводы' })).toHaveAttribute('aria-pressed', 'true');
  await expect(page.getByText('Алексей → Иван Козлов')).toBeVisible();
  await expect(page.getByText('Ужин')).toHaveCount(0);
  await expect(page.getByText('Завтрак')).toHaveCount(0);

  const loadMoreTr = page.waitForRequest(req => req.url().includes('/api/trips/7/feed') && req.url().includes('kind=TRANSFER') && req.url().includes('cursor=tr-p2'));
  await page.getByRole('button', { name: 'Загрузить ещё' }).click();
  await loadMoreTr;
  await expect(page.getByText('Шахзод → Иван Козлов')).toBeVisible();

  const allReq = page.waitForRequest(req => req.url().includes('/api/trips/7/feed') && !req.url().includes('kind=') && !req.url().includes('cursor='));
  await page.getByRole('button', { name: 'Все' }).click();
  await allReq;
  await expect(page.getByText('Ужин')).toBeVisible();
  await expect(page.getByText('Алексей → Иван Козлов')).toBeVisible();
});

test('L11 UI: пустое состояние и повтор ошибки сохраняют активный фильтр в CLOSED-поездке', async ({ page }) => {
  await api(page, 'GET', 'trips/7', { ...trip, status: 'CLOSED', can_edit: false, can_close: false });
  let transferAttempt = 0;
  await page.route('**/api/trips/7/feed**', route => {
    const kind = new URL(route.request().url()).searchParams.get('kind');
    if (kind === 'TRANSFER') {
      transferAttempt++;
      if (transferAttempt === 1) return json(route, { error: { message: 'network' } }, 500);
      return json(route, { items: [], next_cursor: null });
    }
    if (kind === 'EXPENSE') {
      return json(route, { items: [], next_cursor: null });
    }
    return json(route, { items: [feedItem], next_cursor: null });
  });

  await page.goto('/trips/7');
  await expect(page.getByText('Ужин')).toBeVisible();
  await expect(page.getByRole('button', { name: '+ Трата' })).toHaveCount(0);

  await page.getByRole('button', { name: 'Переводы' }).click();
  await expect(page.getByText('Не удалось загрузить операции')).toBeVisible();
  await expect(page.getByText('Ужин')).toHaveCount(0);

  const retryReq = page.waitForRequest(req => req.url().includes('/api/trips/7/feed') && req.url().includes('kind=TRANSFER') && !req.url().includes('cursor='));
  await page.getByRole('button', { name: 'Повторить' }).click();
  await retryReq;
  await expect(page.getByText('Переводов пока нет')).toBeVisible();

  await page.getByRole('button', { name: 'Траты' }).click();
  await expect(page.getByText('Трат пока нет')).toBeVisible();
});

test('L11 UI: медленный старый ответ фильтра не перезаписывает новый выбор', async ({ page }) => {
  await api(page, 'GET', 'trips/7', trip);
  let releaseExpense!: () => void;
  const expenseHold = new Promise<void>(resolve => { releaseExpense = resolve; });
  await page.route('**/api/trips/7/feed**', async route => {
    const kind = new URL(route.request().url()).searchParams.get('kind');
    if (kind === 'EXPENSE') {
      await expenseHold;
      return json(route, { items: [feedItem], next_cursor: null });
    }
    if (kind === 'TRANSFER') {
      return json(route, { items: [transferFeedItem], next_cursor: null });
    }
    return json(route, { items: [feedItem], next_cursor: null });
  });

  await page.goto('/trips/7');
  const expReq = page.waitForRequest(req => req.url().includes('kind=EXPENSE'));
  await page.getByRole('button', { name: 'Траты' }).click();
  await expReq;
  const expRes = page.waitForResponse(res => res.url().includes('kind=EXPENSE'));
  await page.getByRole('button', { name: 'Переводы' }).click();
  await expect(page.getByText('Алексей → Иван Козлов')).toBeVisible();
  releaseExpense();
  await expRes;
  await expect(page.getByText('Алексей → Иван Козлов')).toBeVisible();
  await expect(page.getByText('Ужин')).toHaveCount(0);
});

test('L11 UI: reload после Загрузить ещё восстанавливает курсор и мобильная вёрстка 360px с переводом валидна', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 844 });
  await api(page, 'GET', 'trips/7', trip);
  await api(page, 'GET', 'profile', { id: 2, display_name: 'Иван Козлов' });
  await api(page, 'POST', 'trips/7/transfers/9/decision', { ...transferFeedItem.transfer, status: 'CONFIRMED', version: 2 });
  await page.route('**/api/trips/7/feed**', route => {
    const cursor = new URL(route.request().url()).searchParams.get('cursor');
    if (cursor === 'p2') {
      return json(route, { items: [{ ...feedItem, id: 2, expense: { ...expense, id: 2, title: 'Завтрак' } }], next_cursor: null });
    }
    return json(route, { items: [transferFeedItem, feedItem], next_cursor: 'p2' });
  });

  await page.goto('/trips/7');
  await page.getByRole('button', { name: 'Загрузить ещё' }).click();
  await expect(page.getByText('Завтрак')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Загрузить ещё' })).toHaveCount(0);

  await page.getByRole('button', { name: 'Подтвердить' }).click();
  await expect(page.getByRole('button', { name: 'Загрузить ещё' })).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth === document.documentElement.clientWidth)).toBe(true);
  const sizes = await page.locator('button, a, input, select').evaluateAll(elements => elements.map(el => ({ width: el.getBoundingClientRect().width, height: el.getBoundingClientRect().height })));
  for (const size of sizes) { expect(size.width).toBeGreaterThanOrEqual(44); expect(size.height).toBeGreaterThanOrEqual(44); }
});
