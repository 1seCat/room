# Комната — веб-приложение

«Комната» по ТЗ v1.1: визуальная доска со стикерами, личные календари, комнаты с общим
просмотром, изображения в Object Storage. Состоит из двух частей:

- **API** — ASP.NET Core Web API на .NET 10, PostgreSQL 16, S3-совместимое хранилище
  (Yandex Object Storage или MinIO);
- **фронтенд** — одностраничное приложение на React 19 и TypeScript (разделы 5–7 ТЗ:
  доска, календарь, изображения, плюс экран входа и боковая панель комнаты).

## Что сделано и что проверено

| Область | Состояние |
|---|---|
| API: регистрация и вход, профиль, комнаты, доска, календарь, файлы | Реализовано, покрыто тестами |
| Безопасность: cookie-сессии, CSRF, rate limiting, проверка прав на сервере | Реализовано, покрыто тестами |
| Unit-тесты API | 98 пройдено |
| Интеграционные тесты (настоящие PostgreSQL 16 и MinIO в Testcontainers) | 57 пройдено (7 прогонов подряд) |
| Фронтенд: доска (5), календарь (6), изображения (7), режим просмотра чужих данных | Реализовано; сценарии проверены в браузере вручную |
| Unit-тесты фронтенда (геометрия доски, время и пояса, периоды календаря) | 50 пройдено |
| Адаптивность (смартфон 390×844, планшет 820×1180, компьютер 1366×820) | Проверено в браузере вручную |
| Docker-образы и `docker compose` (api + postgres + minio + frontend) | Проверено: `infra/smoke-test.sh` — 32 проверки по HTTP через прокси фронтенда |
| Развёртывание на отдельном сервере (`infra/docker-compose.prod.yml`, Caddy, HTTPS) | Конфигурация проверена локально в рабочем режиме по HTTPS (вход, smoke-тест, обновление, сохранение данных, перенос образов, вариант с nginx). На настоящем сервере с сертификатом Let's Encrypt — **не выполнялось** |
| Резервные копии для сервера (`infra/backup.sh`) и восстановление | Отработано на локальном стенде: полная потеря данных → восстановление базы и хранилища из копии |
| Автоматические E2E-тесты в браузере | **Нет**: проверка интерфейса выполнялась вручную |
| Интерфейс профиля и управления комнатой (разделы 3–4 ТЗ) | **Не входит**: сделаны только экран входа, панель «нет комнаты» и список участников |
| Деплой в Yandex Cloud, GitHub Actions | Только шаблоны и инструкция — **не выполнялись** |
| Восстановление в Yandex Cloud (Managed PostgreSQL) | Только инструкция — **не отрабатывалось** |

Все разделы ТЗ, относящиеся к серверу, и разделы 5–7 для интерфейса реализованы; решения
по неоднозначным пунктам и отступления от таблицы API перечислены в [docs/decisions.md](docs/decisions.md).

## Технологии

- .NET 10 (LTS), ASP.NET Core Minimal API, EF Core 10 + Npgsql.
- Пароли: PBKDF2-HMAC-SHA256 (600 000 итераций) + встроенный список из 46 тысяч распространённых паролей;
  опционально — база утечек Have I Been Pwned.
- Изображения: SkiaSharp — формат определяется по содержимому файла, миниатюры WebP.
- Хранилище: AWS SDK for .NET (S3-совместимый API).
- Логи: Serilog (структурированный JSON в stdout).
- Тесты: xUnit, Testcontainers.
- Фронтенд: React 19, TypeScript 6, Vite 8, Vitest 5. Без библиотек состояния, маршрутизации
  и работы с датами — время и пояса считаются стандартным `Intl`.

## Структура

```
Komnata.sln
Directory.Build.props, Directory.Packages.props   общие настройки и версии пакетов
src/Komnata.Domain/        сущности, лимиты, правила (без зависимостей)
src/Komnata.Infrastructure/ EF Core и миграции, хеширование, изображения, Object Storage
src/Komnata.Api/           эндпоинты, аутентификация, CSRF, валидация, health checks, Dockerfile
tests/Komnata.UnitTests/
tests/Komnata.IntegrationTests/
frontend/                  React-приложение: src/api, src/features/{auth,shell,board,calendar}, Dockerfile, nginx.conf
infra/                     docker-compose.yml (разработка), docker-compose.prod.yml + Caddyfile (сервер, HTTPS),
                           .env.example, .env.server.example, smoke-test.sh, backup.sh, serverless/container.yaml
docs/                      deployment-server.md (отдельный сервер), deployment.md (Yandex Cloud), backup-restore.md, decisions.md
.github/workflows/ci.yml   шаблон CI/CD
```

## Быстрый старт (Docker Compose)

Нужны Docker и Docker Compose. Ни .NET SDK, ни Node.js для этого способа не требуется.

```bash
cd infra
cp .env.example .env      # задайте пароли
docker compose up --build
```

| Адрес | Что там |
|---|---|
| <http://localhost:8088> | Приложение (фронтенд; запросы к `/api` проксируются к API) |
| <http://localhost:8080/swagger> | Swagger UI |
| <http://localhost:8080/health/ready> | Готовность (база и хранилище) |
| <http://localhost:9001> | Консоль MinIO (логин и пароль из `.env`) |

Миграции базы применяются при старте контейнера, бакет в MinIO создаётся автоматически.
Порт фронтенда задаётся переменной `FRONTEND_PORT` (по умолчанию `8088`).

Проверка работающего стенда — основной сценарий по HTTP от регистрации до выхода:

```bash
infra/smoke-test.sh http://localhost:8088    # через фронтенд; можно указать и адрес одного API
```

Скрипт проходит основной сценарий от регистрации до выхода (32 проверки) и в конце удаляет
созданных им пользователей.

> Официальный образ `minio/minio` удалён из Docker Hub. По умолчанию используется тот же MinIO
> (RELEASE.2025-07-23) из архива Bitnami: `bitnamilegacy/minio`. Другой S3-совместимый сервер
> можно указать в `.env` переменной `MINIO_IMAGE`.
>
> Обёртка Bitnami сначала поднимает временный сервер, через ~5 секунд останавливает его и запускает
> постоянный, а проверка готовности уже зелёная. Поэтому стартовая проверка бакета в API повторяется,
> пока хранилище не ответит, — иначе API изредка не запускался при `docker compose up`.

## Развёртывание на сервере

Пошаговая инструкция с HTTPS, обновлением, резервными копиями и диагностикой —
[docs/deployment-server.md](docs/deployment-server.md). Кратко:

```bash
# на сервере с Docker Compose ≥ 2.24.4 и доменом, настроенным на его адрес
cd Komnata/infra
cp .env.server.example .env      # задайте пароли базы и MinIO, домен в SITE_ADDRESS
chmod 600 .env
docker compose up -d --build     # Caddy получит сертификат Let's Encrypt
../smoke-test.sh https://ваш.домен
```

## Быстрый старт (локально, без Docker для API)

```bash
export DOTNET_ROOT=~/.dotnet PATH=~/.dotnet:$PATH   # если SDK не в PATH
dotnet tool restore                                  # dotnet-ef из манифеста проекта
dotnet run --project src/Komnata.Api
```

API ожидает PostgreSQL на `localhost:5432` и MinIO на `localhost:9000`; их можно поднять
командой `docker compose up -d postgres minio` из каталога `infra`. Настройки передаются
переменными окружения (двойное подчёркивание — вложенность):

```bash
ConnectionStrings__Database='Host=localhost;Port=5432;Database=komnata;Username=komnata;Password=...'
ObjectStorage__Endpoint=http://localhost:9000 ObjectStorage__AutoCreateBucket=true
```

## Разработка фронтенда

Фронтенд лежит в `frontend/` и общается с API только через `/api`. Node.js на машине может
не быть установлен — `frontend/npm.sh` запускает любую команду npm в контейнере Node (нужен Docker):

```bash
cd frontend
./npm.sh install              # один раз
./npm.sh run dev              # http://localhost:5173, запросы к /api проксируются на API
./npm.sh run build            # проверка типов и сборка в frontend/dist/
./npm.sh test                 # unit-тесты
```

| Переменная | Когда задаётся | Назначение |
|---|---|---|
| `VITE_API_PROXY_TARGET` | Режим разработки (`npm run dev`) | Адрес API для прокси сервера разработки; по умолчанию `http://localhost:8080` |
| `VITE_API_BASE` | Сборка (`npm run build`) | Адрес API, если статика лежит отдельно от API; по умолчанию пуст — тот же источник |

Страница и API должны быть на **одном сайте**: cookie сессии имеют `SameSite=Lax`. Поэтому
в docker compose статике служит nginx, который проксирует `/api` к API, а при раздельном
размещении нужны домены одного уровня и `Cors__AllowedOrigins__0` — см. [docs/deployment.md](docs/deployment.md).

## Основные настройки

| Переменная окружения | По умолчанию | Назначение |
|---|---|---|
| `ConnectionStrings__Database` | — | Строка подключения к PostgreSQL. Если пароль не задан, Npgsql возьмёт его из `PGPASSWORD` |
| `Database__ApplyMigrationsAtStartup` | `true` | Применять миграции при старте (параллельные запуски выстраиваются в очередь) |
| `ObjectStorage__Endpoint` | Yandex Object Storage | Адрес S3-совместимого хранилища |
| `ObjectStorage__Bucket` | `komnata` | Приватный бакет |
| `ObjectStorage__AccessKey`, `ObjectStorage__SecretKey` | — | Ключи доступа. В рабочем окружении — из Lockbox |
| `ObjectStorage__Region` | `us-east-1` | `ru-central1` для Yandex Object Storage |
| `ObjectStorage__ForcePathStyle` | `false` | `true` для MinIO |
| `ObjectStorage__AutoCreateBucket` | `false` | Создать бакет при старте — только для разработки |
| `PasswordHashing__Iterations` | `600000` | Итерации PBKDF2 для новых хешей |
| `Auth__SessionLifetimeDays` | `30` | Срок сессии; продлевается при активности |
| `Auth__SecureCookies` | `true` (в Development — `false`) | Атрибут `Secure` у cookie. Вне Development включён всегда; `false` нужно для локальной работы по HTTP без TLS |
| `Auth__HaveIBeenPwned__Enabled` | `false` | Дополнительная проверка пароля по базе утечек (внешний сервис) |
| `RateLimiting__AuthPermitLimit`, `RateLimiting__AuthWindowSeconds` | `10`, `60` | Лимит регистрации и входа на один IP |
| `Cors__AllowedOrigins__0`, … | пусто | Адреса фронтенда, которым разрешены запросы с cookie |
| `Jobs__Enabled` | `true` | Фоновая очистка внутри процесса |
| `Jobs__CleanupIntervalMinutes` | `15` | Период очистки |
| `Jobs__PendingUploadHours` | `24` | Через сколько удаляется неприкреплённый файл |
| `Jobs__InternalKey` | пусто | Секрет для `POST /api/internal/cleanup`; пусто — эндпоинт выключен |
| `Images__ThumbnailMaxDimension`, `Images__ThumbnailQuality`, `Images__MaxPixels` | `640`, `80`, `50000000` | Миниатюры и защита от слишком больших изображений |
| `Proxy__TrustForwardedHeaders` | `true` | Доверять `X-Forwarded-For` и `X-Forwarded-Proto` от прокси платформы |
| `OpenApi__Enabled` | `false` | Включить `/openapi/v1.json` и `/swagger` |

Секреты рабочего окружения (пароль базы, ключи Object Storage, `Jobs__InternalKey`) в Yandex Cloud
должны приходить из Lockbox — см. [docs/deployment.md](docs/deployment.md). При развёртывании
на отдельном сервере они задаются в файле `infra/.env` — см. [docs/deployment-server.md](docs/deployment-server.md).

## API

Полное описание — в Swagger. Все изменяющие запросы (кроме `/api/internal/*`) требуют заголовок
`X-CSRF-Token` со значением из `GET /api/auth/csrf-token`. Токен привязан к текущему пользователю:
после входа, регистрации и выхода получите его заново (`GET /api/me` тоже возвращает свежий токен).

| Метод | Путь | Назначение | Доступ |
|---|---|---|---|
| POST | `/api/auth/register` | Регистрация: сразу создать комнату (`scenario: "create"`) или подключиться по ключу (`"join"`) | Анонимно, rate limiting |
| POST | `/api/auth/login` | Вход | Анонимно, rate limiting |
| POST | `/api/auth/logout` | Выход | Авторизован |
| POST | `/api/auth/change-password` | Смена пароля; остальные сессии завершаются | Авторизован |
| GET | `/api/auth/csrf-token` | CSRF-токен | Анонимно |
| GET | `/api/me` | Текущий пользователь, комната, занятое хранилище, CSRF-токен | Авторизован |
| PATCH | `/api/me/profile` | Отображаемое имя, часовой пояс | Авторизован |
| DELETE | `/api/me` | Удаление аккаунта. Подтверждение — текущий пароль в теле | Авторизован |
| POST | `/api/rooms` | Создать комнату. Ключ возвращается один раз | Пользователь без комнаты |
| POST | `/api/rooms/join` | Подключиться по ключу | Пользователь без комнаты |
| GET | `/api/rooms/current/members` | Участники комнаты | Член комнаты |
| POST | `/api/rooms/current/leave` | Выйти из комнаты (пустое поле ключа и «Подключиться») | Член комнаты; владелец получает `409` |
| POST | `/api/rooms/current/regenerate-key` | Перегенерировать ключ | Owner |
| POST | `/api/rooms/current/transfer-owner` | Передать права участнику | Owner |
| DELETE | `/api/rooms/current` | Удалить комнату (`{ "confirm": true }`) | Owner |
| GET | `/api/boards/{userId}` | Доска. Параметры: `search`, `type`, `favoritesOnly` | Своя или участника своей комнаты |
| POST | `/api/boards/me/records` | Создать стикер | Владелец доски |
| PUT | `/api/boards/me/records/{id}` | Изменить содержимое и список изображений (порядок сохраняется) | Владелец доски |
| PATCH | `/api/boards/me/records/{id}/position` | Изменить положение и (или) размер | Владелец доски |
| DELETE | `/api/boards/me/records/{id}` | Удалить стикер | Владелец доски |
| PUT / DELETE | `/api/boards/records/{id}/favorite` | Добавить в избранное / убрать | Участник комнаты |
| GET | `/api/calendar/users/{userId}/records` | Записи календаря. Параметры: `fromUtc`, `toUtc`, `search` | Своя или участника своей комнаты |
| POST | `/api/calendar/me/records` | Создать запись: локальное время + часовой пояс IANA | Владелец календаря |
| PUT | `/api/calendar/me/records/{id}` | Изменить запись | Владелец календаря |
| DELETE | `/api/calendar/me/records/{id}` | Удалить запись | Владелец календаря |
| POST | `/api/files` | Загрузить изображение (`multipart/form-data`, поле `file`): JPEG, PNG, WebP, до 10 МБ | Авторизован |
| GET | `/api/files/{id}` | Оригинал или миниатюра (`?variant=thumbnail`) | Владелец; участники комнаты — для прикреплённых |
| DELETE | `/api/files/{id}` | Удалить ещё не прикреплённый файл | Владелец |
| GET | `/health/live`, `/health/ready` | Проверки состояния | Публично |
| GET | `/openapi/v1.json`, `/swagger` | Документация (если включена) | Публично |
| POST | `/api/internal/cleanup` | Запуск очистки по расписанию | Заголовок `X-Internal-Key` |

### Формат ошибок

Ответы об ошибках — `application/problem+json` с полем `code` и идентификатором `traceId`
(он есть в логах). Основные коды: `validation_error` (400, ошибки по полям в `errors`),
`csrf_token_invalid` (400), `unauthorized` (401), `forbidden` (403), `not_found` (404),
`conflict` и его разновидности (`owner_must_transfer`, `already_in_room`, `login_taken`,
`file_attached`, 409), `file_too_large`, `storage_quota_exceeded` (413), `invalid_image` (400),
`rate_limited` (429), `storage_unavailable` (503), `internal_error` (500).

Чужая запись и несуществующая одинаково дают `404`: по идентификатору нельзя узнать,
что объект существует в другой комнате.

## Миграции базы данных

```bash
dotnet tool restore
dotnet ef migrations add ИмяМиграции --project src/Komnata.Infrastructure --startup-project src/Komnata.Api
dotnet ef database update --project src/Komnata.Infrastructure --startup-project src/Komnata.Api
```

В рабочем окружении миграции применяются при старте контейнера. Построчная блокировка
PostgreSQL (advisory lock) не даёт параллельно запущенным экземплярам применять их одновременно.
Если миграции должен применять отдельный процесс, установите `Database__ApplyMigrationsAtStartup=false`.

## Тесты

```bash
dotnet test tests/Komnata.UnitTests           # без внешних сервисов
dotnet test tests/Komnata.IntegrationTests    # нужен Docker: PostgreSQL 16 и MinIO в Testcontainers
(cd frontend && ./npm.sh test)                # unit-тесты фронтенда (Docker, Node не требуется)
```

## Как это устроено

- **Права проверяет сервер на каждом запросе.** Утверждения пользователя (id, комната, роль)
  берутся из базы при каждом запросе, поэтому после выхода из комнаты или передачи прав доступ
  меняется сразу.
- **Сессии** хранятся на сервере: в cookie — случайный токен, в базе — его хеш. Выход, смена пароля,
  блокировка и удаление аккаунта завершают сессии с первого следующего запроса.
- **Ключ комнаты** — 20 символов алфавита Crockford Base32 (100 бит), в базе — только SHA-256 от него.
- **Изображения** проверяются по содержимому декодером, а не по расширению; миниатюра создаётся
  при загрузке. Файл выдаётся через API после проверки прав; публичного доступа к бакету нет.
- **Удаление файлов** происходит в два шага: метаданные удаляются транзакцией (доступ закрывается
  сразу), объекты хранилища удаляются той же командой, а при сбое — фоновой задачей очистки.
- **Несколько экземпляров API.** Ключи защиты CSRF-cookie (Data Protection) хранятся в бакете
  `data-protection/keys/`, поэтому любой экземпляр проверяет токен, выданный любым другим.
  Не удаляйте этот префикс: все выданные токены станут недействительны.
- **Локальная разработка идёт по HTTP без TLS**, поэтому в окружении Development атрибут `Secure`
  у cookie выключен. В любом другом окружении он включён всегда.
- **Фронтенд только показывает то, что разрешил сервер.** Режим просмотра чужой доски и календаря
  (без перетаскивания, изменения и удаления) — удобство, а не защита: те же ограничения
  сервер проверяет на каждом запросе. Избранное — единственное, что участник меняет у чужого стикера,
  и оно персональное.
- **Положение и размер стикеров** сохраняются на сервере при отпускании мыши; масштаб и сдвиг
  поля — личное удобство, они хранятся в браузере отдельно для каждой доски.
- **Время в календаре** сервер хранит в UTC вместе с поясом записи. Сетка и список показывают его
  по одному правилу — по умолчанию в поясе записи, по желанию пользователя в его собственном поясе.
- **Загруженные, но не сохранённые изображения** удаляются: форма удаляет их при закрытии,
  а если страница была закрыта резко — их уберёт фоновая очистка через сутки.

Подробности и привязка к пунктам ТЗ — в [docs/decisions.md](docs/decisions.md).
Деплой на отдельный сервер — в [docs/deployment-server.md](docs/deployment-server.md), в Yandex Cloud —
в [docs/deployment.md](docs/deployment.md), резервные копии в Yandex Cloud — в
[docs/backup-restore.md](docs/backup-restore.md).

## Что не входит в эту поставку

- **Интерфейс профиля и управления комнатой** (разделы 3–4 ТЗ: смена пароля, выход из комнаты,
  передача прав, удаление). Соответствующие операции API реализованы и покрыты тестами;
  во фронтенде есть только экран входа и регистрации, панель «нет комнаты» (создать комнату или
  подключиться по ключу) и список участников.
- **Автоматические E2E-тесты интерфейса.** Сценарии разделов 5–7 проверялись в браузере вручную
  (компьютер, планшет, смартфон, два участника); в репозитории есть unit-тесты логики
  и HTTP smoke-тест стенда, но не сквозной тест интерфейса.
- **Публикация фронтенда в Object Storage.** Инструкция есть ([docs/deployment.md](docs/deployment.md)),
  сама публикация не выполнялась.
- **Развёртывание в Yandex Cloud.** Подготовлены шаблон ревизии Serverless Container, workflow
  и пошаговая инструкция, но сам деплой не выполнялся.
- **Запуск на настоящем сервере.** Конфигурация для отдельного сервера и инструкция проверены
  только локально (рабочий режим, HTTPS с локальным сертификатом); получение сертификата
  Let's Encrypt для домена и настройка certbot не выполнялись.
