# Контракт REST API: «СплитПоездка»

Версия 1.0. Контракт реализует `spec.md` FR-001 — FR-030. Изменения — только через архитектора и с согласия владельца продукта.

## 1. Общие соглашения

- Базовый путь: `/api`; JSON UTF-8, поля `snake_case`, даты `YYYY-MM-DD`, метки времени — UTC ISO 8601.
- Идентификаторы — положительные целые числа; денежные суммы в API — **целые** `amount_cents` (`int64`), не числа с плавающей точкой. Валюта — ISO-код из перечня FR-008.
- Кроме публичных auth/invite-маршрутов требуется сессионная cookie. CSRF-токен обязателен для POST/PUT/DELETE; повторяющиеся POST/PUT трат и переводов требуют UUIDv4 в `Idempotency-Key`.
- PUT траты/перевода и решение по переводу содержат `version`. Успешное создание — 201, обновление — 200, удаление — 204 без тела.
- Ошибка всегда имеет вид:
```json
{"error":{"code":"validation_failed","message":"Проверьте поля запроса","fields":[{"field":"title","message":"Введите название"}]}}
```
- Стандартные коды: 400 `bad_request`; 401 `unauthorized`; 403 `forbidden`; 404 `not_found` / `invite_invalid`; 409 `conflict`; 422 `validation_failed` / `idempotency_payload_mismatch`; 429 `rate_limited`; 500 `internal_error` без внутренних деталей.
- Курсор ленты — непрозрачная подписанная строка; клиент не формирует его сам. Предельный `limit=50`.

## 2. Аутентификация и профиль

| Метод и путь | ФТ | Тело / параметры | Успешный ответ | Основные ошибки |
|---|---|---|---|---|
| `POST /auth/request-code` | FR-001 | `email` | 200 `{"message":"Если адрес допустим, код отправлен"}` — одинаково для любого email | 400 невалидный email; 429 лимит email/IP/блокировка |
| `POST /auth/verify-code` | FR-002, FR-003, FR-013 | `email`, `code` (6 цифр) | 200 `{"user":User,"pending_trip_id":number|null}` + session cookie | 400/422 неверный или истёкший код; 429 5 ошибок или блокировка |
| `POST /auth/logout` | FR-004 | Пусто | 204 + очищенная cookie | 401 |
| `GET /profile` | FR-005 | — | 200 `User` | 401 |
| `PUT /profile` | FR-006 | `display_name` | 200 `User` | 401; 422 пусто или >50 символов |

`User`: `{"id":42,"email":"ivan@trip.ru","display_name":"Участник 42"}`. Email нельзя изменить. Пароли и OAuth отсутствуют.

Веб-маршрут `GET /join/{token}` не возвращает данные поездки: при валидном токене неавторизованному гостю ставит временную invite-cookie на 15 минут и ведёт на вход; недействительный токен даёт нейтральный экран 404. После `verify-code` сервер вызывает ту же доменную операцию вступления, что и `POST /invites/{token}/join`.

### 2.1. Детализация фичи A

Реализуются только пять маршрутов таблицы выше и связь `verify-code` с уже согласованным join-контрактом B. `GET /join/{token}` и собственная реализация join в задачу не входят.

- `request-code`: `email` — обязательная строка до 320 символов; края обрезаются, для поиска и лимита адрес приводится к нижнему регистру. Успешный ответ всегда ровно `{"message":"Если адрес допустим, код отправлен"}`. Невалидный email — 400 `bad_request`; повтор для адреса раньше 60 секунд, шестой запрос с IP за 15 минут или активная блокировка — 429 `rate_limited`.
- `verify-code`: обязательные `email` и строка `code` ровно из 6 цифр. При успехе `user` соответствует `User`, а `pending_trip_id` равен ID поездки из обработанного приглашения либо `null`. Неверный/истёкший/аннулированный код — 422 `validation_failed`; пятая ошибка или обращение во время блокировки — 429 `rate_limited`. Успешный ответ устанавливает сессионную cookie на 30 дней с атрибутами из общих правил.
- `logout`: требует сессию и CSRF; успешный 204 не содержит тела, очищает cookie через `Max-Age=0` и удаляет серверную сессию.
- `GET /profile`: возвращает только `id`, `email`, `display_name` текущего пользователя.
- `PUT /profile`: принимает только обязательный `display_name`; края обрезаются, итоговая длина 1–50 символов. Сохраняется экранированная HTML-сущностями строка, email не изменяется. Пустая/пробельная или более длинная строка — 422 `validation_failed` с полем `display_name`.
- Отсутствующая/недействительная сессия для logout/profile — 401 `unauthorized`; отсутствующий/неверный CSRF у защищённых POST/PUT — 403 `forbidden`. Тела ошибок используют общий формат раздела 1, без кодов, токенов, хешей и сведений о существовании email в request-code.

## 3. Поездки и участники

| Метод и путь | ФТ | Тело / параметры | Успешный ответ | Основные ошибки |
|---|---|---|---|---|
| `GET /trips` | FR-007 | — | 200 `{"items":[TripSummary]}` по `joined_at DESC` | 401 |
| `POST /trips` | FR-008 | `title`, `start_date`, `end_date`, `currency` | 201 `Trip` | 401; 422 поля/даты/валюта |
| `GET /trips/{id}` | FR-015 | — | 200 `Trip` | 401; 403 неучастник; 404 |
| `PUT /trips/{id}` | FR-009, FR-010, FR-015 | `title`, `start_date`, `end_date`; `currency` запрещена | 200 `Trip` | 401; 403 не OWNER; 404; 422 даты не охватывают операции или передана валюта |
| `POST /trips/{id}/invites` | FR-011, FR-015 | Пусто; ротация и отзыв предыдущей ссылки | 201 `{"invite_url":"...","expires_at":"..."}` | 401; 403 не OWNER; 404 |
| `POST /invites/{token}/join` | FR-012 — FR-015 | Пусто | 200 `{"trip_id":number,"already_member":boolean}` | 401; 404 нейтральное «Ссылка приглашения недействительна»; 409 лимит 50 |
| `POST /trips/{id}/leave` | FR-016, FR-017, FR-015 | `new_owner_id` обязателен OWNER при наличии других активных участников | 200 `{"status":"LEFT","new_owner_id":number|null}` | 401; 403; 409 ненулевой долг/PENDING; 422 нет/неверен преемник или единственный OWNER должен закрыть поездку |
| `POST /trips/{id}/close` | FR-030, FR-015 | Пусто | 200 `Trip` со `status=CLOSED` | 401; 403 не OWNER; 409 долги/PENDING/уже закрыта |

`TripSummary`: `id`, `title`, `start_date`, `end_date`, `currency`, `status`, `role`, `joined_at`.
`Trip`: поля `TripSummary` без `joined_at` + `members` (`user_id`, `display_name`, `role`, `status`) и `can_edit`, `can_close`. Сервер не выдаёт токены приглашения участнику без роли OWNER.

## 4. Траты, переводы, лента и долги

| Метод и путь | ФТ | Тело / параметры | Успешный ответ | Основные ошибки |
|---|---|---|---|---|
| `GET /trips/{id}/feed?cursor=&limit=50&kind=` | FR-020, FR-021, FR-015 | `cursor` и `kind` (`EXPENSE`/`TRANSFER`) необязательны | 200 `{"items":[FeedItem],"next_cursor":string|null}` | 401; 403; 404; 400 курсор/лимит/kind |
| `POST /trips/{id}/expenses` | FR-018, FR-019, FR-030 | `ExpenseInput` | 201 `Expense` | 401; 403; 409 CLOSED; 422 поля/ключ |
| `PUT /trips/{id}/expenses/{expenseId}` | FR-022, FR-023, FR-019, FR-030 | `ExpenseInput` + `version` | 200 `Expense`, версия +1 | 401; 403 не автор; 404; 409 версия/CLOSED; 422 |
| `DELETE /trips/{id}/expenses/{expenseId}` | FR-022, FR-024, FR-030 | Пусто | 204, повторно тоже 204 | 401; 403 не автор; 404; 409 CLOSED |
| `POST /trips/{id}/transfers` | FR-025, FR-019, FR-030 | `TransferInput` | 201 `Transfer` (`PENDING`, `version=1`) | 401; 403; 409 CLOSED; 422 получатель/сумма/дата/ключ |
| `PUT /trips/{id}/transfers/{transferId}` | FR-022, FR-026, FR-019, FR-030 | `TransferInput` + `version` | 200 `Transfer` (`PENDING`) | 401; 403 не автор; 404; 409 версия/CONFIRMED/REJECTED/CLOSED; 422 |
| `POST /trips/{id}/transfers/{transferId}/decision` | FR-027, FR-030 | `decision`: `CONFIRMED` или `REJECTED`; `version` | 200 `Transfer` | 401; 403 не получатель; 404; 409 версия/не PENDING/CLOSED; 422 решение |
| `DELETE /trips/{id}/transfers/{transferId}` | FR-022, FR-024, FR-030 | Пусто | 204, повторно тоже 204 | 401; 403 не автор; 404; 409 CLOSED |
| `GET /trips/{id}/debts?filter=all|my` | FR-028, FR-015 | filter, по умолчанию `all` | 200 `{"items":[Debt],"personal_balance_cents":number}` | 401; 403; 404; 400 filter |

`ExpenseInput`: `title` (1–100), `date`, `amount_cents` (1–1 000 000 000), `payer_id`, `participant_ids` (минимум 1, без дублей, все ACTIVE).
`Expense`: `id`, `trip_id`, поля входа + `splits:[{"user_id":2,"share_amount_cents":3334}]`, `author_id`, `version`, `created_at`, `updated_at`. Автор траты — пользователь, создавший запись; плательщик может быть другим активным участником.

`TransferInput`: `receiver_id`, `date`, `amount_cents` (1–1 000 000 000). Отправитель всегда текущий пользователь; поле `sender_id` от клиента не принимается.
`Transfer`: `id`, `trip_id`, `sender_id`, `receiver_id`, `date`, `amount_cents`, `status`, `version`, `created_at`, `updated_at`.

`FeedItem`: `kind` (`EXPENSE`/`TRANSFER`), `id`, `date`, `amount_cents`, `version`, `permissions:{"can_edit":boolean,"can_delete":boolean}` и соответствующий объект `expense` или `transfer`. Сортировка `date DESC, id DESC`; при смешении типов серверный порядок детерминирован общим идентификатором элемента ленты и курсором.

`Debt`: `{"debtor_id":5,"debtor_name":"Алексей","creditor_id":2,"creditor_name":"Иван Козлов","amount_cents":3333}`. Возвращаются только положительные попарные долги, сортировка `amount_cents DESC`, затем `debtor_id, creditor_id` для стабильности. `personal_balance_cents`: положительное — текущему пользователю должны, отрицательное — должен он.

### 4.1. Детализация эпика «Траты и лента»

Эпик использует только маршруты `GET /trips/{id}/feed`, POST/PUT/DELETE `/trips/{id}/expenses...` и типы `ExpenseInput`, `Expense`, `FeedItem` из раздела 4. Новых маршрутов, полей и типов не добавляется; переводы появляются в ленте только через уже описанный `Transfer`.

- `title` обрезается по краям и содержит 1–100 символов; `date` находится внутри поездки; `amount_cents` — `int64` от 1 до 1 000 000 000. Плательщик и каждый участник `participant_ids` должны быть ACTIVE в этой поездке, список участников не пуст и не содержит дублей. Нарушения дают 422 `validation_failed` с именем поля.
- POST/PUT требуют UUIDv4 `Idempotency-Key`. Одинаковый ключ, пользователь, маршрут и тело возвращают сохранённые статус и ответ без повторной мутации; несовпадение тела или маршрута — 422 `idempotency_payload_mismatch`. Ключ хранится 24 часа.
- PUT доступен только автору, требует текущий `version`, повторно валидирует все поля и увеличивает версию на 1; устаревшая версия даёт 409 `conflict`. DELETE доступен только автору, выполняет логическое удаление и при повторе возвращает 204.
- Для любой мутации CLOSED-поездки возвращается 409 `conflict`; неавтор получает 403 `forbidden`; неучастник поездки — 403. Несуществующая в доступной поездке трата — 404 `not_found`.
- `GET feed` принимает необязательные `cursor`, `limit` и `kind`; допустимы целые значения `limit` 1–50 (по умолчанию 50), а `kind` принимает `EXPENSE` или `TRANSFER` (при отсутствии параметра возвращаются все операции). Некорректный курсор, лимит, пустой или невалидный `kind`, а также использование курсора от другого `kind` — 400 `bad_request`. Удалённые записи исключаются, `next_cursor=null` означает конец списка. Для трат `can_edit` и `can_delete` истинны только у автора в ACTIVE-поездке.

## 5. Служебный маршрут

`GET /healthz` — без авторизации, 200 `{"status":"ok"}`, если API и обязательное соединение с БД доступны; иначе 503 без секретов и внутренних деталей. Используется NFR-007.

## 6. Примеры главного сценария

```http
POST /api/trips/1/expenses
Idempotency-Key: d3b07384-d113-46d6-a0e2-f7091a1e948a
Content-Type: application/json

{"title":"Закупка продуктов","date":"2026-11-02","amount_cents":10000,"payer_id":2,"participant_ids":[8,2,5]}
```
```json
{"id":2,"trip_id":1,"title":"Закупка продуктов","date":"2026-11-02","amount_cents":10000,"payer_id":2,"participant_ids":[2,5,8],"splits":[{"user_id":2,"share_amount_cents":3334},{"user_id":5,"share_amount_cents":3333},{"user_id":8,"share_amount_cents":3333}],"author_id":2,"version":1}
```
Повтор с тем же ключом и телом возвращает этот же ответ; изменение тела с тем же ключом — 422 `idempotency_payload_mismatch`.
