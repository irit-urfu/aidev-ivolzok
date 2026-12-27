import { expect, test, type Page } from '@playwright/test';

const trip = {
  id: 7,
  title: 'Кавказ 2026',
  start_date: '2026-11-01',
  end_date: '2026-11-10',
  currency: 'RUB',
  status: 'ACTIVE',
  role: 'MEMBER',
  can_edit: false,
  can_close: false,
  members: [
    { user_id: 2, display_name: 'Иван Козлов', role: 'OWNER', status: 'ACTIVE' },
    { user_id: 5, display_name: 'Алексей', role: 'MEMBER', status: 'ACTIVE' },
    { user_id: 8, display_name: 'Шахзод', role: 'MEMBER', status: 'ACTIVE' },
  ],
};

const expense = {
  id: 1,
  trip_id: 7,
  title: 'Ужин',
  date: '2026-11-02',
  amount_cents: 10000,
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
};

function feedItem(item = expense) {
  return {
    kind: 'EXPENSE',
    id: item.id,
    date: item.date,
    amount_cents: item.amount_cents,
    version: item.version,
    permissions: { can_edit: false, can_delete: false },
    expense: item,
  };
}

async function mockTrip(page: Page, items = [feedItem()], members = trip.members) {
  await page.route('**/api/trips/7', async (route) => {
    expect(route.request().method()).toBe('GET');
    await route.fulfill({ json: { ...trip, members } });
  });
  await page.route('**/api/trips/7/feed**', async (route) => {
    expect(route.request().method()).toBe('GET');
    await route.fulfill({ json: { items, next_cursor: null } });
  });
}

function expenseCard(page: Page, title = 'Ужин') {
  return page.getByRole('article').filter({ hasText: title });
}

test('доли раскрываются и скрываются без перезагрузки ленты и фильтра', async ({ page }) => {
  let feedRequests = 0;
  await mockTrip(page);
  await page.route('**/api/trips/7/feed**', async (route) => {
    expect(route.request().method()).toBe('GET');
    feedRequests += 1;
    await route.fulfill({ json: { items: [feedItem()], next_cursor: null } });
  });

  await page.goto('/trips/7');
  const expensesFilter = page.getByRole('button', { name: 'Траты', exact: true });
  await expensesFilter.click();
  await expect(expensesFilter).toHaveAttribute('aria-pressed', 'true');
  const card = expenseCard(page);
  await expect(card).toBeVisible();
  const initialFeedRequests = feedRequests;

  await card.getByRole('button', { name: 'Показать доли' }).click();
  await expect(card.getByRole('button', { name: 'Скрыть доли' })).toBeVisible();
  await expect(card).toContainText('Иван Козлов');
  await expect(card).toContainText('33,34 RUB');
  await expect(card).toContainText('Алексей');
  await expect(card.getByText('33,33 RUB').first()).toBeVisible();
  await expect(card.getByText('33,33 RUB').nth(1)).toBeVisible();
  await expect(card).toContainText('Шахзод');
  await expect(expensesFilter).toHaveAttribute('aria-pressed', 'true');
  await expect(card).toBeVisible();
  expect(feedRequests).toBe(initialFeedRequests);

  await card.getByRole('button', { name: 'Скрыть доли' }).click();
  await expect(card.getByRole('button', { name: 'Показать доли' })).toBeVisible();
  await expect(card.getByText('Иван Козлов', { exact: true })).toBeHidden();
  await expect(card.getByText('Алексей', { exact: true })).toBeHidden();
  await expect(card.getByText('Шахзод', { exact: true })).toBeHidden();
  await expect(expensesFilter).toHaveAttribute('aria-pressed', 'true');
  await expect(card).toBeVisible();
  expect(feedRequests).toBe(initialFeedRequests);
});

test('просмотр доступен без прав редактирования и не вызывает изменяющих запросов', async ({ page }) => {
  const mutatingRequests: string[] = [];
  page.on('request', (request) => {
    if (['POST', 'PUT', 'DELETE'].includes(request.method())) {
      mutatingRequests.push(`${request.method()} ${request.url()}`);
    }
  });
  await mockTrip(page);
  await page.goto('/trips/7');

  const card = expenseCard(page);
  await expect(card).toBeVisible();
  await expect(card.getByRole('button', { name: 'Редактировать' })).toHaveCount(0);
  await expect(card.getByRole('button', { name: 'Удалить' })).toHaveCount(0);
  await card.getByRole('button', { name: 'Показать доли' }).click();
  await expect(card).toContainText('Иван Козлов');
  expect(mutatingRequests).toEqual([]);
});

test('две траты раскрываются независимо и показывают собственные доли', async ({ page }) => {
  const breakfast = {
    ...expense,
    id: 2,
    title: 'Завтрак',
    splits: [
      { user_id: 2, share_amount_cents: 7000 },
      { user_id: 5, share_amount_cents: 2000 },
      { user_id: 8, share_amount_cents: 1000 },
    ],
  };
  await mockTrip(page, [feedItem(), feedItem(breakfast)]);
  await page.goto('/trips/7');

  const dinner = expenseCard(page);
  const breakfastCard = expenseCard(page, 'Завтрак');
  await dinner.getByRole('button', { name: 'Показать доли' }).click();
  await expect(dinner).toContainText('33,34 RUB');
  await expect(breakfastCard).not.toContainText('70,00 RUB');

  await breakfastCard.getByRole('button', { name: 'Показать доли' }).click();
  await expect(breakfastCard).toContainText('70,00 RUB');
  await expect(breakfastCard).toContainText('20,00 RUB');
  await expect(breakfastCard).toContainText('10,00 RUB');
  await expect(dinner).toContainText('33,34 RUB');

  await dinner.getByRole('button', { name: 'Скрыть доли' }).click();
  await expect(dinner).not.toContainText('33,34 RUB');
  await expect(breakfastCard).toContainText('70,00 RUB');
});

for (const width of [360, 430]) {
  test(`раскрытые доли помещаются на viewport ${width}px, а элементы управления имеют размер минимум 44x44`, async ({ page }) => {
    await page.setViewportSize({ width, height: 800 });
    await mockTrip(page);
    await page.goto('/trips/7');
    await expenseCard(page).getByRole('button', { name: 'Показать доли' }).click();

    const hasHorizontalOverflow = await page.evaluate(() =>
      document.documentElement.scrollWidth > document.documentElement.clientWidth,
    );
    expect(hasHorizontalOverflow).toBe(false);

    const controls = page.locator('button, a, input, select');
    for (const control of await controls.all()) {
      if (!(await control.isVisible())) continue;
      const box = await control.boundingBox();
      expect(box).not.toBeNull();
      expect(box!.width).toBeGreaterThanOrEqual(44);
      expect(box!.height).toBeGreaterThanOrEqual(44);
    }
  });
}

test('HTML в имени участника отображается текстом, а сумма долей равна 100,00 RUB', async ({ page }) => {
  const unsafeName = '<img src=x onerror=alert(1)>';
  const members = trip.members.map((member) =>
    member.user_id === 5 ? { ...member, display_name: unsafeName } : member,
  );
  await mockTrip(page, [feedItem()], members);
  await page.goto('/trips/7');

  const card = expenseCard(page);
  await card.getByRole('button', { name: 'Показать доли' }).click();
  await expect(card.getByText(unsafeName, { exact: true })).toBeVisible();
  await expect(card.locator('img[src="x"]')).toHaveCount(0);
  const totalRow = card
    .locator('#expense-shares-1')
    .getByRole('row')
    .filter({ hasText: 'Сумма долей' });
  await expect(totalRow).toContainText('100,00 RUB');
});
