import { expect, Page, Route, test } from '@playwright/test';

const trip = {
  id: 7,
  title: 'Кавказ 2026',
  start_date: '2026-11-01',
  end_date: '2026-11-10',
  currency: 'RUB',
  status: 'ACTIVE',
  role: 'OWNER',
  can_edit: true,
  can_close: true,
  members: [
    { user_id: 2, display_name: 'Иван Козлов', role: 'OWNER', status: 'ACTIVE' },
    { user_id: 5, display_name: 'Алексей', role: 'MEMBER', status: 'ACTIVE' },
    { user_id: 8, display_name: 'Шахзод', role: 'MEMBER', status: 'ACTIVE' },
  ],
};

function makeExpenseItem(id: number, title: string, date = '2026-11-02', amountCents = 10000) {
  return {
    kind: 'EXPENSE',
    id,
    date,
    amount_cents: amountCents,
    version: 1,
    permissions: { can_edit: true, can_delete: true },
    expense: {
      id,
      trip_id: 7,
      title,
      date,
      amount_cents: amountCents,
      payer_id: 2,
      participant_ids: [2, 5, 8],
      splits: [
        { user_id: 2, share_amount_cents: 3334 },
        { user_id: 5, share_amount_cents: 3333 },
        { user_id: 8, share_amount_cents: 3333 },
      ],
      author_id: 2,
      version: 1,
      created_at: '2026-11-02T12:00:00Z',
      updated_at: '2026-11-02T12:00:00Z',
    },
  };
}

function makeTransferItem(
  id: number,
  senderId: number,
  receiverId: number,
  amountCents: number,
  status = 'PENDING',
  version = 1,
  date = '2026-11-03',
) {
  return {
    kind: 'TRANSFER',
    id,
    date,
    amount_cents: amountCents,
    version,
    permissions: { can_edit: false, can_delete: false },
    transfer: {
      id,
      trip_id: 7,
      sender_id: senderId,
      receiver_id: receiverId,
      date,
      amount_cents: amountCents,
      status,
      version,
      created_at: '2026-11-03T12:00:00Z',
      updated_at: '2026-11-03T12:00:00Z',
    },
  };
}

const json = (route: Route, body: unknown, status = 200) =>
  route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) });

const api = (page: Page, method: string, path: string, body: unknown, status = 200) =>
  page.route(`**/api/${path}`, route =>
    route.request().method() === method ? json(route, body, status) : route.fallback(),
  );

async function mockBase(page: Page, status = 'ACTIVE') {
  await api(page, 'GET', 'profile', { id: 2, display_name: 'Иван Козлов', email: 'ivan@example.com' });
  await api(page, 'GET', 'trips/7', {
    ...trip,
    status,
    can_edit: status === 'ACTIVE',
    can_close: status === 'ACTIVE',
  });
}

test('П-6: переключение фильтров Все/Траты/Переводы, aria-pressed, пагинация с kind и сброс cursor', async ({ page }) => {
  await mockBase(page);
  const recordedRequests: URL[] = [];

  await page.route('**/api/trips/7/feed**', route => {
    const url = new URL(route.request().url());
    recordedRequests.push(url);
    const kind = url.searchParams.get('kind');
    const cursor = url.searchParams.get('cursor');

    if (kind === 'EXPENSE') {
      if (cursor === 'exp-cursor-1') {
        return json(route, { items: [makeExpenseItem(3, 'Завтрак')], next_cursor: null });
      }
      return json(route, { items: [makeExpenseItem(2, 'Обед')], next_cursor: 'exp-cursor-1' });
    }

    if (kind === 'TRANSFER') {
      if (cursor === 'tr-cursor-1') {
        return json(route, { items: [makeTransferItem(12, 5, 2, 2500)], next_cursor: null });
      }
      return json(route, { items: [makeTransferItem(11, 5, 2, 7500)], next_cursor: 'tr-cursor-1' });
    }

    return json(route, {
      items: [makeExpenseItem(1, 'Ужин'), makeTransferItem(10, 5, 2, 5000)],
      next_cursor: 'all-cursor-1',
    });
  });

  await page.goto('/trips/7');

  const btnAll = page.getByRole('button', { name: 'Все', exact: true });
  const btnExpenses = page.getByRole('button', { name: 'Траты', exact: true });
  const btnTransfers = page.getByRole('button', { name: 'Переводы', exact: true });

  await expect(btnAll).toHaveAttribute('aria-pressed', 'true');
  await expect(btnExpenses).toHaveAttribute('aria-pressed', 'false');
  await expect(btnTransfers).toHaveAttribute('aria-pressed', 'false');
  await expect(page.getByText('Ужин')).toBeVisible();
  await expect(page.getByText(/50,00/)).toBeVisible();

  await btnExpenses.click();
  await expect(btnExpenses).toHaveAttribute('aria-pressed', 'true');
  await expect(btnAll).toHaveAttribute('aria-pressed', 'false');
  await expect(page.getByText('Обед')).toBeVisible();
  await expect(page.getByText('Ужин')).toHaveCount(0);
  await expect(page.getByText(/50,00/)).toHaveCount(0);

  const firstExpenseReq = recordedRequests.at(-1)!;
  expect(firstExpenseReq.searchParams.get('kind')).toBe('EXPENSE');
  expect(firstExpenseReq.searchParams.has('cursor')).toBe(false);

  await page.getByRole('button', { name: 'Загрузить ещё' }).click();
  await expect(page.getByText('Обед')).toBeVisible();
  await expect(page.getByText('Завтрак')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Загрузить ещё' })).toHaveCount(0);

  const loadMoreExpenseReq = recordedRequests.at(-1)!;
  expect(loadMoreExpenseReq.searchParams.get('kind')).toBe('EXPENSE');
  expect(loadMoreExpenseReq.searchParams.get('cursor')).toBe('exp-cursor-1');

  await btnTransfers.click();
  await expect(btnTransfers).toHaveAttribute('aria-pressed', 'true');
  await expect(btnExpenses).toHaveAttribute('aria-pressed', 'false');
  await expect(page.getByText(/75,00/)).toBeVisible();
  await expect(page.getByText('Обед')).toHaveCount(0);
  await expect(page.getByText('Завтрак')).toHaveCount(0);

  const firstTransferReq = recordedRequests.at(-1)!;
  expect(firstTransferReq.searchParams.get('kind')).toBe('TRANSFER');
  expect(firstTransferReq.searchParams.has('cursor')).toBe(false);

  await page.getByRole('button', { name: 'Загрузить ещё' }).click();
  await expect(page.getByText(/75,00/)).toBeVisible();
  await expect(page.getByText(/25,00/)).toBeVisible();

  const loadMoreTransferReq = recordedRequests.at(-1)!;
  expect(loadMoreTransferReq.searchParams.get('kind')).toBe('TRANSFER');
  expect(loadMoreTransferReq.searchParams.get('cursor')).toBe('tr-cursor-1');

  await btnAll.click();
  await expect(btnAll).toHaveAttribute('aria-pressed', 'true');
  await expect(btnTransfers).toHaveAttribute('aria-pressed', 'false');
  await expect(page.getByText('Ужин')).toBeVisible();

  const backToAllReq = recordedRequests.at(-1)!;
  expect(backToAllReq.searchParams.has('kind')).toBe(false);
  expect(backToAllReq.searchParams.has('cursor')).toBe(false);
});

test('П-6: пустые состояния Трат пока нет и Переводов пока нет в ACTIVE и CLOSED поездке', async ({ page }) => {
  await mockBase(page, 'ACTIVE');
  await page.route('**/api/trips/7/feed**', route => json(route, { items: [], next_cursor: null }));

  await page.goto('/trips/7');

  await page.getByRole('button', { name: 'Траты', exact: true }).click();
  await expect(page.getByText('Трат пока нет')).toBeVisible();
  await expect(page.getByRole('button', { name: '+ Трата' })).toBeVisible();

  await page.getByRole('button', { name: 'Переводы', exact: true }).click();
  await expect(page.getByText('Переводов пока нет')).toBeVisible();

  await mockBase(page, 'CLOSED');
  await page.goto('/trips/7');

  await page.getByRole('button', { name: 'Траты', exact: true }).click();
  await expect(page.getByText('Трат пока нет')).toBeVisible();
  await expect(page.getByRole('button', { name: '+ Трата' })).toHaveCount(0);

  await page.getByRole('button', { name: 'Переводы', exact: true }).click();
  await expect(page.getByText('Переводов пока нет')).toBeVisible();
  await expect(page.getByRole('button', { name: '+ Трата' })).toHaveCount(0);
});

test('П-7: при 500 на смене фильтра скрывает прежние карточки и Повторить шлёт kind=TRANSFER', async ({ page }) => {
  await mockBase(page);
  let transferAttempts = 0;
  const retryRequests: URL[] = [];

  await page.route('**/api/trips/7/feed**', route => {
    const url = new URL(route.request().url());
    const kind = url.searchParams.get('kind');
    if (kind === 'TRANSFER') {
      transferAttempts += 1;
      retryRequests.push(url);
      if (transferAttempts === 1) {
        return json(route, { error: { message: 'Ошибка сервера' } }, 500);
      }
      return json(route, { items: [makeTransferItem(10, 5, 2, 5000)], next_cursor: null });
    }
    return json(route, { items: [makeExpenseItem(1, 'Ужин')], next_cursor: null });
  });

  await page.goto('/trips/7');
  await expect(page.getByText('Ужин')).toBeVisible();

  await page.getByRole('button', { name: 'Переводы', exact: true }).click();
  await expect(page.getByText('Ужин')).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Повторить' })).toBeVisible();

  await page.getByRole('button', { name: 'Повторить' }).click();
  await expect(page.getByText(/50,00/)).toBeVisible();
  expect(retryRequests).toHaveLength(2);
  expect(retryRequests[1].searchParams.get('kind')).toBe('TRANSFER');
});

test('П-7: медленный старый ответ фильтра не перезаписывает новый выбор', async ({ page }) => {
  await mockBase(page);
  let resolveSlowExpense!: () => void;
  const slowExpenseGate = new Promise<void>(resolve => {
    resolveSlowExpense = resolve;
  });

  await page.route('**/api/trips/7/feed**', async route => {
    const url = new URL(route.request().url());
    const kind = url.searchParams.get('kind');
    if (kind === 'EXPENSE') {
      await slowExpenseGate;
      return json(route, { items: [makeExpenseItem(2, 'Медленная трата')], next_cursor: null });
    }
    if (kind === 'TRANSFER') {
      return json(route, { items: [makeTransferItem(11, 5, 2, 8800)], next_cursor: null });
    }
    return json(route, { items: [makeExpenseItem(1, 'Начальная')], next_cursor: null });
  });

  await page.goto('/trips/7');
  await expect(page.getByText('Начальная')).toBeVisible();

  const slowExpenseReq = page.waitForRequest(
    req => req.url().includes('/api/trips/7/feed') && req.url().includes('kind=EXPENSE'),
  );
  const slowExpenseRes = page.waitForResponse(
    res => res.url().includes('/api/trips/7/feed') && res.url().includes('kind=EXPENSE'),
  );
  await page.getByRole('button', { name: 'Траты', exact: true }).click();
  await slowExpenseReq;

  const fastTransferRes = page.waitForResponse(
    res => res.url().includes('/api/trips/7/feed') && res.url().includes('kind=TRANSFER'),
  );
  await page.getByRole('button', { name: 'Переводы', exact: true }).click();
  await fastTransferRes;

  await expect(page.getByText(/88,00/)).toBeVisible();
  await expect(page.getByRole('button', { name: 'Переводы', exact: true })).toHaveAttribute('aria-pressed', 'true');

  resolveSlowExpense();
  await slowExpenseRes;

  await expect(page.getByText('Медленная трата')).toHaveCount(0);
  await expect(page.getByText(/88,00/)).toBeVisible();
  await expect(page.getByRole('button', { name: 'Переводы', exact: true })).toHaveAttribute('aria-pressed', 'true');
});

test('П-7: после Загрузить ещё и подтверждения перевода reload восстанавливает курсор для Загрузить ещё', async ({ page }) => {
  await mockBase(page);
  let confirmed = false;
  const feedRequests: URL[] = [];

  await page.route('**/api/trips/7/transfers/10/decision', route => {
    confirmed = true;
    return json(route, makeTransferItem(10, 5, 2, 5000, 'CONFIRMED', 2).transfer);
  });

  await page.route('**/api/trips/7/feed**', route => {
    const url = new URL(route.request().url());
    feedRequests.push(url);
    const cursor = url.searchParams.get('cursor');

    if (!confirmed) {
      if (cursor === 'cursor-page-1') {
        return json(route, { items: [makeTransferItem(11, 8, 5, 3000, 'CONFIRMED')], next_cursor: null });
      }
      return json(route, { items: [makeTransferItem(10, 5, 2, 5000, 'PENDING')], next_cursor: 'cursor-page-1' });
    }

    if (cursor === 'cursor-restored-1') {
      return json(route, { items: [makeTransferItem(11, 8, 5, 3000, 'CONFIRMED')], next_cursor: null });
    }
    return json(route, {
      items: [makeTransferItem(10, 5, 2, 5000, 'CONFIRMED', 2)],
      next_cursor: 'cursor-restored-1',
    });
  });

  await page.goto('/trips/7');
  await expect(page.getByText(/50,00/)).toBeVisible();

  await page.getByRole('button', { name: 'Загрузить ещё' }).click();
  await expect(page.getByText(/30,00/)).toBeVisible();
  await expect(page.getByRole('button', { name: 'Загрузить ещё' })).toHaveCount(0);

  const reloadFeedPromise = page.waitForResponse(res => {
    const u = new URL(res.url());
    return u.pathname.endsWith('/api/trips/7/feed') && !u.searchParams.has('cursor');
  });

  await page.getByRole('button', { name: 'Подтвердить' }).first().click();
  if ((await page.getByRole('dialog').count()) > 0) {
    await page.getByRole('dialog').getByRole('button', { name: 'Подтвердить' }).click();
  }

  await reloadFeedPromise;
  await expect(page.getByRole('button', { name: 'Загрузить ещё' })).toBeVisible();

  await page.getByRole('button', { name: 'Загрузить ещё' }).click();
  await expect(page.getByText(/30,00/)).toBeVisible();

  const lastReq = feedRequests.at(-1)!;
  expect(lastReq.searchParams.get('cursor')).toBe('cursor-restored-1');
});

test('П-7: создание траты на вкладке Переводы и перевода на вкладке Траты сбрасывает фильтр на Все без старого курсора', async ({ page }) => {
  await mockBase(page);
  let createdExpense = false;
  let createdTransfer = false;
  const feedRequests: URL[] = [];

  await api(page, 'POST', 'trips/7/expenses', makeExpenseItem(20, 'Такси', '2026-11-02', 20000).expense, 201);
  await api(page, 'POST', 'trips/7/transfers', makeTransferItem(30, 2, 5, 5000).transfer, 201);

  await page.route('**/api/trips/7/feed**', route => {
    const url = new URL(route.request().url());
    feedRequests.push(url);
    const kind = url.searchParams.get('kind');

    if (kind === 'TRANSFER') {
      return json(route, {
        items: [makeTransferItem(10, 5, 2, 5000)],
        next_cursor: 'old-transfer-cursor',
      });
    }
    if (kind === 'EXPENSE') {
      return json(route, {
        items: [makeExpenseItem(1, 'Ужин')],
        next_cursor: 'old-expense-cursor',
      });
    }
    const items = [makeExpenseItem(1, 'Ужин')];
    if (createdExpense) {
      items.unshift(makeExpenseItem(20, 'Такси', '2026-11-02', 20000));
    }
    if (createdTransfer) {
      items.unshift(makeTransferItem(30, 2, 5, 5000));
    }
    return json(route, { items, next_cursor: null });
  });

  await page.goto('/trips/7');
  await page.getByRole('button', { name: 'Переводы', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Переводы', exact: true })).toHaveAttribute('aria-pressed', 'true');

  await page.getByRole('button', { name: '+ Трата' }).click();
  await page.getByLabel('Название').fill('Такси');
  await page.getByLabel('Сумма').fill('200');
  await page.getByLabel('Дата').fill('2026-11-02');
  createdExpense = true;
  const resetAfterExpense = page.waitForRequest(
    req => req.url().includes('/api/trips/7/feed') && req.method() === 'GET',
  );
  await page.getByRole('button', { name: 'Сохранить трату' }).click();
  const afterExpenseUrl = new URL((await resetAfterExpense).url());
  expect(afterExpenseUrl.searchParams.has('kind')).toBe(false);
  expect(afterExpenseUrl.searchParams.has('cursor')).toBe(false);
  await expect(page.getByRole('button', { name: 'Все', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await expect(page.getByRole('button', { name: 'Переводы', exact: true })).toHaveAttribute('aria-pressed', 'false');
  await expect(page.getByText('Такси')).toBeVisible();

  await page.getByRole('button', { name: 'Траты', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Траты', exact: true })).toHaveAttribute('aria-pressed', 'true');

  await page.getByRole('button', { name: 'Перевод', exact: true }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Получатель').selectOption('5');
  await dialog.getByLabel('Сумма').fill('50');
  createdTransfer = true;
  const resetAfterTransfer = page.waitForRequest(
    req => req.url().includes('/api/trips/7/feed') && req.method() === 'GET',
  );
  await dialog.getByRole('button', { name: 'Сохранить перевод' }).click();
  const afterTransferUrl = new URL((await resetAfterTransfer).url());
  expect(afterTransferUrl.searchParams.has('kind')).toBe(false);
  expect(afterTransferUrl.searchParams.has('cursor')).toBe(false);
  await expect(page.getByRole('button', { name: 'Все', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await expect(page.getByRole('button', { name: 'Траты', exact: true })).toHaveAttribute('aria-pressed', 'false');
});

for (const width of [360, 430]) {
  test(`П-8: мобильная вёрстка ленты с фильтром и Загрузить ещё на ${width}px`, async ({ page }) => {
    await page.setViewportSize({ width, height: 844 });
    await mockBase(page);

    await page.route('**/api/trips/7/feed**', route => {
      const url = new URL(route.request().url());
      if (url.searchParams.get('kind') === 'EXPENSE') {
        return json(route, { items: [makeExpenseItem(1, 'Ужин')], next_cursor: 'more-exp' });
      }
      return json(route, {
        items: [makeExpenseItem(1, 'Ужин'), makeTransferItem(10, 5, 2, 5000)],
        next_cursor: 'more-all',
      });
    });

    await page.goto('/trips/7');
    await expect(page.getByText('Ужин')).toBeVisible();
    await expect(page.getByText(/50,00/)).toBeVisible();
    await expect(page.getByRole('button', { name: 'Загрузить ещё' })).toBeVisible();

    expect(
      await page.evaluate(() => document.documentElement.scrollWidth === document.documentElement.clientWidth),
    ).toBe(true);
    const allSizes = await page
      .locator('button, a, input, select')
      .evaluateAll(elements =>
        elements.map(el => ({
          width: el.getBoundingClientRect().width,
          height: el.getBoundingClientRect().height,
        })),
      );
    for (const size of allSizes) {
      expect(size.width).toBeGreaterThanOrEqual(44);
      expect(size.height).toBeGreaterThanOrEqual(44);
    }

    await page.getByRole('button', { name: 'Траты', exact: true }).click();
    await expect(page.getByRole('button', { name: 'Траты', exact: true })).toHaveAttribute('aria-pressed', 'true');
    await expect(page.getByRole('button', { name: 'Загрузить ещё' })).toBeVisible();

    expect(
      await page.evaluate(() => document.documentElement.scrollWidth === document.documentElement.clientWidth),
    ).toBe(true);
    const filteredSizes = await page
      .locator('button, a, input, select')
      .evaluateAll(elements =>
        elements.map(el => ({
          width: el.getBoundingClientRect().width,
          height: el.getBoundingClientRect().height,
        })),
      );
    for (const size of filteredSizes) {
      expect(size.width).toBeGreaterThanOrEqual(44);
      expect(size.height).toBeGreaterThanOrEqual(44);
    }
  });
}
