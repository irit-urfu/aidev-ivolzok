# Отчёт по ДЗ 7

## Часть 1. Документы на одну фичу

Выбрана фича **A. Доступ и профиль** (`docs/tasks.md`), backend-область: подтверждённые **FR-001 — FR-006** (запрос и проверка email-кода, первая регистрация, лимиты и блокировки, сессия, выход, чтение и изменение профиля) плюс контрактный вызов join для FR-013. Границы: не входят UI, остальные блоки, реальная отправка email, реализация присоединения к поездке, поездки, участники, траты, переводы, долги, Outbox, деплой. 

**ADR:** новых ADR в `docs/adr/` не создавал. Стек .NET/ASP.NET Core, PostgreSQL и разделение слоёв уже утверждены существующей архитектурой; для фичи не вводилось нового хранилища, формата данных или развилки с высокой ценой изменения, поэтому ADR был бы формальным.

## Часть 2. Структура, тесты и код

### Проверка документов перед разработкой

Проверил изменения части 1. Для тестов выбрал InMemory-провайдер EF Core и typed mock-адаптеры внешних сервисов. Ранее для тестирования бд она поднималась в докер контейнере. При проверке границы имени обнаружилось противоречие: 50 символов `&` после HTML-экранирования дают длину 250 и не помещаются в `varchar(50)`. Увеличил число до 250

### Промпт агенту
«Реализуй близжайший последовательный план из tasks.md; БД и другие внешние сервисы в тестах замокать, контейнеры не поднимать; сначала структура, затем коммит тестов, затем код».

### Падающие тесты до реализации

```bash
dotnet test server/TripSplit.sln
```

```text
Запуск выполнения тестов; подождите...
Общее количество тестовых файлов (1), соответствующих указанному шаблону.
[xUnit.net 00:00:00.29]     TripSplit.Tests.AuthProfileTests.A04_RequestCodeForUnknownEmailReturnsNeutralSuccess [FAIL]
[xUnit.net 00:00:00.71]     TripSplit.Tests.AuthProfileTests.A13_FiftyOneCharacterProfileNameReturns422AndKeepsOldValue [FAIL]
[xUnit.net 00:00:00.72]     TripSplit.Tests.AuthProfileTests.A09_LogoutWithoutCsrfReturns403AndKeepsSession [FAIL]
[xUnit.net 00:00:00.77]     TripSplit.Tests.AuthProfileTests.A16_ReusedCodeReturns422AndDoesNotCreateSecondSession [FAIL]
[xUnit.net 00:00:00.78]     TripSplit.Tests.AuthProfileTests.A12_WhitespaceProfileNameReturns422AndKeepsOldValue [FAIL]
[xUnit.net 00:00:00.80]     TripSplit.Tests.AuthProfileTests.A03_SixthRequestFromIpWithinFifteenMinutesReturns429 [FAIL]
[xUnit.net 00:00:00.82]     TripSplit.Tests.AuthProfileTests.A02_RequestCodeWithinSixtySecondsReturns429WithoutSideEffects [FAIL]
[xUnit.net 00:00:00.83]     TripSplit.Tests.AuthProfileTests.A11_UpdateProfileEscapesHtmlAndPreservesEmail [FAIL]
[xUnit.net 00:00:00.84]     TripSplit.Tests.AuthProfileTests.A17_RequestCodeTrimsAndNormalizesEmail [FAIL]
  Не пройден TripSplit.Tests.AuthProfileTests.A04_RequestCodeForUnknownEmailReturnsNeutralSuccess [143 ms]
  Сообщение об ошибке:
   Assert.Equal() Failure: Values differ
Expected: OK
Actual:   NotFound
  Трассировка стека:
     at TripSplit.Tests.AuthProfileTests.A04_RequestCodeForUnknownEmailReturnsNeutralSuccess() in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 71     
--- End of stack trace from previous location ---
  Не пройден TripSplit.Tests.AuthProfileTests.A13_FiftyOneCharacterProfileNameReturns422AndKeepsOldValue [418 ms]
  Сообщение об ошибке:
   Assert.Equal() Failure: Values differ
Expected: UnprocessableEntity
Actual:   NotFound
  Трассировка стека:
     at TripSplit.Tests.AuthProfileTests.AssertFieldErrorAsync(HttpResponseMessage response, String field) in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 350
   at TripSplit.Tests.AuthProfileTests.A13_FiftyOneCharacterProfileNameReturns422AndKeepsOldValue() in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 234
--- End of stack trace from previous location ---
  Не пройден TripSplit.Tests.AuthProfileTests.A09_LogoutWithoutCsrfReturns403AndKeepsSession [16 ms]
  Сообщение об ошибке:
   Assert.Equal() Failure: Values differ
Expected: Forbidden
Actual:   NotFound
  Трассировка стека:
     at TripSplit.Tests.AuthProfileTests.AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, String code) in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 344
   at TripSplit.Tests.AuthProfileTests.A09_LogoutWithoutCsrfReturns403AndKeepsSession() in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 164
--- End of stack trace from previous location ---
  Не пройден TripSplit.Tests.AuthProfileTests.A16_ReusedCodeReturns422AndDoesNotCreateSecondSession [44 ms]
  Сообщение об ошибке:
   Assert.Equal() Failure: Values differ
Expected: OK
Actual:   NotFound
  Трассировка стека:
     at TripSplit.Tests.AuthProfileTests.A16_ReusedCodeReturns422AndDoesNotCreateSecondSession() in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 284  
--- End of stack trace from previous location ---
  Не пройден TripSplit.Tests.AuthProfileTests.A12_WhitespaceProfileNameReturns422AndKeepsOldValue [7 ms]
  Сообщение об ошибке:
   Assert.Equal() Failure: Values differ
Expected: UnprocessableEntity
Actual:   NotFound
  Трассировка стека:
     at TripSplit.Tests.AuthProfileTests.AssertFieldErrorAsync(HttpResponseMessage response, String field) in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 350
   at TripSplit.Tests.AuthProfileTests.A12_WhitespaceProfileNameReturns422AndKeepsOldValue() in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 220      
--- End of stack trace from previous location ---
  Не пройден TripSplit.Tests.AuthProfileTests.A03_SixthRequestFromIpWithinFifteenMinutesReturns429 [21 ms]
  Сообщение об ошибке:
   Assert.Equal() Failure: Values differ
Expected: TooManyRequests
Actual:   NotFound
  Трассировка стека:
     at TripSplit.Tests.AuthProfileTests.AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, String code) in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 344
   at TripSplit.Tests.AuthProfileTests.A03_SixthRequestFromIpWithinFifteenMinutesReturns429() in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 59      
--- End of stack trace from previous location ---
  Не пройден TripSplit.Tests.AuthProfileTests.A02_RequestCodeWithinSixtySecondsReturns429WithoutSideEffects [19 ms]
  Сообщение об ошибке:
   Assert.Equal() Failure: Values differ
Expected: TooManyRequests
Actual:   NotFound
  Трассировка стека:
     at TripSplit.Tests.AuthProfileTests.AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, String code) in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 344
   at TripSplit.Tests.AuthProfileTests.A02_RequestCodeWithinSixtySecondsReturns429WithoutSideEffects() in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 43
--- End of stack trace from previous location ---
  Не пройден TripSplit.Tests.AuthProfileTests.A11_UpdateProfileEscapesHtmlAndPreservesEmail [8 ms]
  Сообщение об ошибке:
   Assert.Equal() Failure: Values differ
Expected: OK
Actual:   NotFound
  Трассировка стека:
     at TripSplit.Tests.AuthProfileTests.A11_UpdateProfileEscapesHtmlAndPreservesEmail() in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 199
--- End of stack trace from previous location ---
  Не пройден TripSplit.Tests.AuthProfileTests.A17_RequestCodeTrimsAndNormalizesEmail [8 ms]
  Сообщение об ошибке:
   Assert.Equal() Failure: Values differ
Expected: OK
Actual:   NotFound
  Трассировка стека:
     at TripSplit.Tests.AuthProfileTests.A17_RequestCodeTrimsAndNormalizesEmail() in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 301
--- End of stack trace from previous location ---
[xUnit.net 00:00:00.87]     TripSplit.Tests.AuthProfileTests.A10_GetProfileReturnsOnlyCurrentUserContract [FAIL]
[xUnit.net 00:00:00.87]     TripSplit.Tests.AuthProfileTests.A18_FiftyEscapableCharactersAreStoredWithoutTruncation [FAIL]
[xUnit.net 00:00:00.88]     TripSplit.Tests.AuthProfileTests.A15_ValidCodeCallsJoinContractOnceAndReturnsPendingTrip [FAIL]
[xUnit.net 00:00:00.89]     TripSplit.Tests.AuthProfileTests.A05_ValidCodeRegistersUserAndCreatesThirtyDaySession [FAIL]
[xUnit.net 00:00:00.90]     TripSplit.Tests.AuthProfileTests.A08_LogoutDeletesSessionAndClearsCookie [FAIL]
[xUnit.net 00:00:00.92]     TripSplit.Tests.AuthProfileTests.A06_FifthWrongAttemptRevokesCodeAndBlocksForFifteenMinutes [FAIL]
[xUnit.net 00:00:00.92]     TripSplit.Tests.AuthProfileTests.A01_RequestCode_RevokesOldCodeStoresHashAndSendsSixDigits [FAIL]
[xUnit.net 00:00:00.94]     TripSplit.Tests.AuthProfileTests.A07_RequestCodeDuringBlockReturns429WithoutNewCodeOrEmail [FAIL]
[xUnit.net 00:00:00.94]     TripSplit.Tests.AuthProfileTests.A14_ProfileWithoutSessionReturns401ForGetAndPut [FAIL]
  Не пройден TripSplit.Tests.AuthProfileTests.A10_GetProfileReturnsOnlyCurrentUserContract [8 ms]
  Сообщение об ошибке:
   Assert.Equal() Failure: Values differ
Expected: OK
Actual:   NotFound
  Трассировка стека:
     at TripSplit.Tests.AuthProfileTests.A10_GetProfileReturnsOnlyCurrentUserContract() in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 180
--- End of stack trace from previous location ---
  Не пройден TripSplit.Tests.AuthProfileTests.A18_FiftyEscapableCharactersAreStoredWithoutTruncation [13 ms]
  Сообщение об ошибке:
   Assert.Equal() Failure: Values differ
Expected: OK
Actual:   NotFound
  Трассировка стека:
     at TripSplit.Tests.AuthProfileTests.A18_FiftyEscapableCharactersAreStoredWithoutTruncation() in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 317 
--- End of stack trace from previous location ---
  Не пройден TripSplit.Tests.AuthProfileTests.A15_ValidCodeCallsJoinContractOnceAndReturnsPendingTrip [11 ms]
  Сообщение об ошибке:
   Assert.Equal() Failure: Values differ
Expected: OK
Actual:   NotFound
  Трассировка стека:
     at TripSplit.Tests.AuthProfileTests.A15_ValidCodeCallsJoinContractOnceAndReturnsPendingTrip() in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 264
--- End of stack trace from previous location ---
  Не пройден TripSplit.Tests.AuthProfileTests.A05_ValidCodeRegistersUserAndCreatesThirtyDaySession [17 ms]
  Сообщение об ошибке:
   Assert.Equal() Failure: Values differ
Expected: OK
Actual:   NotFound
  Трассировка стека:
     at TripSplit.Tests.AuthProfileTests.A05_ValidCodeRegistersUserAndCreatesThirtyDaySession() in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 85    
--- End of stack trace from previous location ---
  Не пройден TripSplit.Tests.AuthProfileTests.A08_LogoutDeletesSessionAndClearsCookie [9 ms]
  Сообщение об ошибке:
   Assert.Equal() Failure: Values differ
Expected: NoContent
Actual:   NotFound
  Трассировка стека:
     at TripSplit.Tests.AuthProfileTests.A08_LogoutDeletesSessionAndClearsCookie() in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 145
--- End of stack trace from previous location ---
  Не пройден TripSplit.Tests.AuthProfileTests.A06_FifthWrongAttemptRevokesCodeAndBlocksForFifteenMinutes [9 ms]
  Сообщение об ошибке:
   Assert.Equal() Failure: Values differ
Expected: TooManyRequests
Actual:   NotFound
  Трассировка стека:
     at TripSplit.Tests.AuthProfileTests.AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, String code) in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 344
   at TripSplit.Tests.AuthProfileTests.A06_FifthWrongAttemptRevokesCodeAndBlocksForFifteenMinutes() in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 114
--- End of stack trace from previous location ---
  Не пройден TripSplit.Tests.AuthProfileTests.A01_RequestCode_RevokesOldCodeStoresHashAndSendsSixDigits [8 ms]
  Сообщение об ошибке:
   Assert.Equal() Failure: Values differ
Expected: OK
Actual:   NotFound
  Трассировка стека:
     at TripSplit.Tests.AuthProfileTests.A01_RequestCode_RevokesOldCodeStoresHashAndSendsSixDigits() in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 20
--- End of stack trace from previous location ---
  Не пройден TripSplit.Tests.AuthProfileTests.A07_RequestCodeDuringBlockReturns429WithoutNewCodeOrEmail [9 ms]
  Сообщение об ошибке:
   Assert.Equal() Failure: Values differ
Expected: TooManyRequests
Actual:   NotFound
  Трассировка стека:
     at TripSplit.Tests.AuthProfileTests.AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, String code) in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 344
   at TripSplit.Tests.AuthProfileTests.A07_RequestCodeDuringBlockReturns429WithoutNewCodeOrEmail() in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 130
--- End of stack trace from previous location ---
  Не пройден TripSplit.Tests.AuthProfileTests.A14_ProfileWithoutSessionReturns401ForGetAndPut [8 ms]
  Сообщение об ошибке:
   Assert.Equal() Failure: Values differ
Expected: Unauthorized
Actual:   NotFound
  Трассировка стека:
     at TripSplit.Tests.AuthProfileTests.AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, String code) in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 344
   at TripSplit.Tests.AuthProfileTests.A14_ProfileWithoutSessionReturns401ForGetAndPut() in D:\ФИИТ\учеба\3 курс\1 сем\вайбкодинг\aidev-ivolzok\server\TripSplit.Tests\AuthProfileTests.cs:line 248
--- End of stack trace from previous location ---

Не пройден!: не пройдено    18, пройдено     0, пропущено     0, всего    18, длительность 815 ms. - TripSplit.Tests.dll (net8.0)

```

### Тесты после реализации

```bash
dotnet test server/TripSplit.sln
```

```text
Запуск выполнения тестов; подождите...
Общее количество тестовых файлов (1), соответствующих указанному шаблону.

Пройден!   : не пройдено     0, пройдено    18, пропущено     0, всего    18, длительность 1 s. - TripSplit.Tests.dll (net8.0)
```

### Независимая проверка

#### Промпт
«Проведи ревью изменений в проекте. Проверь, что написанная реализация соответствует требованиям из docs»

#### Исправления по ревью

Изначально в коммит попадали метаданные сборки. Я потребовал добавить их в gitignore. Остальные правки я отклонил, так как они были незначимыми на текущем этапе. После изменений после ревью тесты были зелеными


### Нереализованное

Не реализованы UI, реальные SMTP/Postbox и join, `GET /join/{token}`, блоки B–E и деплой. Таблицы участников и другие сущности соседних блоков не создавались.

### Расходы

Время выполнения части 2 — около 45 минут. Расход токенов - около 200к со всеми правками.