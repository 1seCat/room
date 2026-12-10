# Деплой в Yandex Cloud (ru-central1)

> Инструкция написана по документации Yandex Cloud, но **сам деплой в этом проекте не выполнялся**.
> Конкретные имена флагов CLI и формат `container.yaml` сверьте с актуальной документацией —
> интерфейс облака меняется.

## Схема

| Компонент | Сервис Yandex Cloud | Регион |
|---|---|---|
| API | Serverless Containers (образ из Container Registry) | ru-central1 |
| База | Managed PostgreSQL 16, одна зона, приватная подсеть | ru-central1 |
| Файлы | Object Storage, приватный бакет | ru-central1 |
| Секреты | Lockbox | ru-central1 |
| Образы | Container Registry | ru-central1 |
| Логи и метрики | Cloud Logging, Monitoring | ru-central1 |
| Фронтенд | статические файлы в публичном бакете Object Storage (без CDN) | ru-central1 |

Все данные, файлы и резервные копии остаются в регионе РФ — это техническое условие для 152-ФЗ.
Правовые основания обработки, состав данных, сроки хранения и пользовательские документы
определяет оператор (раздел 10.1 ТЗ).

## 1. Подготовка

```bash
yc init
yc config set cloud-id <id-облака>
yc config set folder-id <id-каталога>

# Сеть и приватная подсеть для базы
yc vpc network create --name komnata-net
yc vpc subnet create --name komnata-subnet-a --network-id <network-id> --zone ru-central1-a --range 10.10.0.0/24
```

Сервисный аккаунт, от имени которого работает контейнер:

```bash
yc iam service-account create --name komnata-api
# Доступ к бакету с изображениями
yc resource-manager folder add-access-binding <folder-id> \
  --subject serviceAccount:<sa-id> --role storage.editor
```

## 2. Managed PostgreSQL 16

```bash
yc managed-postgresql cluster create komnata-pg \
  --environment prod \
  --network-id <network-id> \
  --resource-preset b2.medium \
  --disk-type network-ssd --disk-size 20 \
  --host zone-id=ru-central1-a,subnet-id=<subnet-id> \
  --database name=komnata --user name=komnata \
  --backup-window-start 03:00
```

- Пароль задайте отдельно и не храните в истории shell: `yc managed-postgresql user update komnata --cluster-id <cluster-id> --password`.
- **Хранение копий — 7 дней** (суточный бэкап включён у Managed PostgreSQL по умолчанию).
  Проверьте настройку удержания в параметрах кластера и при необходимости задайте 7 дней.
- База доступна только из приватной подсети. Чтобы контейнер подключался к ней,
  включите для кластера доступ из Serverless (настройка доступа кластера; см. документацию
  «Подключение к БД из Serverless Containers»).
- Адрес для подключения: `<cluster-id>.rw.ru-central1.postgres.cloud.yandex.net:6432`.
  Managed PostgreSQL принимает соединения только по SSL. Npgsql по умолчанию использует
  `SSL Mode=Prefer` — соединение будет шифрованным. Для проверки сертификата добавьте
  в строку подключения `SSL Mode=Verify Full;Root Certificate=/app/YandexInternalRootCA.crt`
  и включите сертификат в образ.

## 3. Object Storage

```bash
yc storage bucket create --name komnata
yc iam access-key create --service-account-id <sa-id> --description komnata-s3
```

Статический ключ (access key и secret key) понадобится в Lockbox. Бакет остаётся приватным:
публичный доступ не предоставляется, файлы выдаются через API.

В этом же бакете приложение хранит ключи защиты CSRF-cookie — префикс `data-protection/keys/`.
Не удаляйте эти объекты: все ранее выданные токены станут недействительны, и пользователи
получат ошибку на первом изменяющем запросе. Благодаря общему хранилищу любой экземпляр
контейнера принимает токен, выданный любым другим.

Для фронтенда нужен **отдельный** публичный бакет: он отдаётся браузеру напрямую, и в нём
не должно быть ничего, кроме статики приложения.

```bash
yc storage bucket create --name komnata-web
# Публичное чтение и отдача index.html по корню сайта (AWS CLI с endpoints Yandex Object Storage)
aws --endpoint-url https://storage.yandexcloud.net s3api put-bucket-acl --bucket komnata-web --acl public-read
aws --endpoint-url https://storage.yandexcloud.net s3api put-bucket-website --bucket komnata-web \
  --website-configuration '{"IndexDocument":{"Suffix":"index.html"}}'
```

Привяжите к бакету личный домен (например, `app.example.ru`; сертификат — Certificate Manager) —
см. раздел 9.

## 4. Секреты в Lockbox

Создайте секрет и версию с ключами:

| Ключ секрета | Значение | Куда попадает в контейнере |
|---|---|---|
| `pg_password` | пароль пользователя БД | `PGPASSWORD` (Npgsql возьмёт его, если пароль не задан в строке подключения) |
| `object_storage_access_key` | access key статического ключа | `ObjectStorage__AccessKey` |
| `object_storage_secret_key` | secret key | `ObjectStorage__SecretKey` |
| `cleanup_internal_key` | случайная строка | `Jobs__InternalKey` |

```bash
yc lockbox secret create --name komnata-secrets
yc lockbox secret add-version --name komnata-secrets \
  --payload '[{"key": "pg_password", "text_value": "…"}, {…}]'
```

## 5. Сборка и публикация образа

```bash
docker build --file src/Komnata.Api/Dockerfile \
  --tag cr.ru-central1.yandexcloud.net/<registry-id>/komnata-api:v1 .
docker push cr.ru-central1.yandexcloud.net/<registry-id>/komnata-api:v1
```

В CI это делает workflow `.github/workflows/ci.yml` (шаблон; см. комментарии в нём).

Фронтенд собирается в статические файлы (`frontend/dist/`) без Docker-образа:

```bash
cd frontend
./npm.sh ci                                   # зависимости (нужен Docker; Node.js не требуется)
VITE_API_BASE=https://api.example.ru ./npm.sh run build
```

`VITE_API_BASE` — адрес API, который вшивается в сборку. Он обязателен, когда статика лежит
в бакете, а API — в Serverless Containers: у страницы и запросов разные источники.
Альтернатива для локального запуска — образ `frontend/Dockerfile` (nginx со статикой и прокси
к `/api`), именно его использует `docker compose`.

## 6. Serverless Container

Заполните `infra/serverless/container.yaml` (адрес образа, сервисный аккаунт, идентификатор
кластера, секрет, домен фронтенда) и создайте ревизию:

```bash
yc serverless container create --name komnata-api
yc serverless container revision deploy --name komnata-api --file infra/serverless/container.yaml
```

Что задано в шаблоне и почему:

| Параметр | Значение | Причина |
|---|---|---|
| `memory` | 1024M | Миниатюры создаются в памяти, файл — до 10 МБ |
| `execution_timeout` | 30s | Хеширование пароля и загрузка файлов не укладываются в 3 секунды по умолчанию |
| `concurrency` | 4 | Запросов на экземпляр |
| `ASPNETCORE_ENVIRONMENT` | `Production` | Swagger выключен, логи в JSON, cookie всегда `Secure` |
| `Database__ApplyMigrationsAtStartup` | `true` | База в приватной подсети — миграции идут при старте контейнера |
| `Jobs__Enabled` | `false` | Контейнер не работает постоянно — очистку запускает таймер |

Миграции при старте безопасны для параллельных экземпляров: они сериализуются advisory-блокировкой
PostgreSQL. Если нужно применять миграции отдельным заданием, установите `false` и запускайте
`dotnet ef database update` из окружения с доступом к подсети.

## 7. Логи и мониторинг

- **Логи.** Приложение пишет в stdout структурированный JSON (CLEF). Укажите группу логирования
  в настройках контейнера — записи появятся в Cloud Logging. Поиск аудита: текст `AUDIT:room.owner_transferred`,
  `AUDIT:auth.login_failed` и т. п.; идентификатор `traceId` из ответа об ошибке ищется в логах.
- **Метрики.** В Monitoring доступны метрики контейнера (число запросов, ошибки, время выполнения).
  Для наблюдения за базой и бакетом добавьте дашборды Managed PostgreSQL и Object Storage.
- **Целевой p95** — 500 мс для запросов без загрузки файлов. Вход и регистрация — самые тяжёлые
  (хеширование пароля ~600 000 итераций); при превышении замерьте на согласованном нагрузочном тесте.

## 8. Очистка по расписанию

В Serverless Containers процесс останавливается между запросами, поэтому фоновая задача
не гарантирована. Настройте таймер, который раз в 15 минут вызывает
`POST https://<url-контейнера>/api/internal/cleanup` с заголовком `X-Internal-Key`.
Альтернатива — держать минимум один экземпляр контейнера и включить `Jobs__Enabled=true`.

## 9. Публикация фронтенда

Cookie сессии имеют атрибут `SameSite=Lax`. Браузер отправляет их только на тот же сайт,
поэтому фронтенд и API должны быть на **одном сайте** — например, `app.example.ru` и `api.example.ru`.
Если фронтенд лежит на `storage.yandexcloud.net`, а API — на `serverless.yandexcloud.net`,
вход работать не будет: это разные сайты.

1. Привяжите к бакету фронтенда и к контейнеру личные домены одного уровня (сертификаты — Certificate Manager).
2. Укажите адрес фронтенда в `Cors__AllowedOrigins__0` ревизии контейнера: страница обращается
   к API с другого источника и с cookie, поэтому сервер должен явно разрешить этот источник.
3. Соберите фронтенд с адресом API (раздел 5): `VITE_API_BASE=https://api.example.ru`.

Выгрузка в бакет (AWS CLI; ключи доступа — статический ключ сервисного аккаунта с правом
писать в бакет `komnata-web`):

```bash
export AWS_DEFAULT_REGION=ru-central1
export AWS_ACCESS_KEY_ID=<access-key> AWS_SECRET_ACCESS_KEY=<secret-key>
ENDPOINT=https://storage.yandexcloud.net

# 1. Новые файлы сборки — с длинным кэшем: их имена содержат хеш содержимого.
aws --endpoint-url $ENDPOINT s3 sync frontend/dist/assets s3://komnata-web/assets \
  --cache-control "public, max-age=31536000, immutable"

# 2. Страница — без кэша, чтобы обновление применялось сразу.
aws --endpoint-url $ENDPOINT s3 cp frontend/dist/index.html s3://komnata-web/index.html \
  --cache-control "no-cache" --content-type "text/html; charset=utf-8"
```

Порядок важен: пока страница ссылается на старые файлы, они должны оставаться в бакете.
Старые файлы из `assets/` удаляют отдельно, через несколько дней после публикации, — иначе
у пользователя с давно открытой вкладкой не загрузится код календаря при первом переключении.

Приложение одностраничное и не использует маршруты, поэтому достаточно отдачи `index.html`
по корню сайта; отдельная обработка «не найдено» не нужна.

## 10. Проверка после деплоя

- [ ] `GET https://<домен-api>/health/ready` → `200`, `"status":"Healthy"`.
- [ ] `GET /swagger` недоступен (Production), `/openapi/v1.json` тоже.
- [ ] Регистрация с созданием комнаты возвращает ключ; вход работает; `Set-Cookie` содержит `Secure; HttpOnly; SameSite=Lax`.
- [ ] `POST` без заголовка `X-CSRF-Token` → `400` с кодом `csrf_token_invalid`.
- [ ] Загрузка PNG → `201`; повторный `GET` без cookie → `401`.
- [ ] При двух и более экземплярах изменяющие запросы не падают с `csrf_token_invalid` (ключи защиты общие).
- [ ] В Cloud Logging приходят записи приложения, включая строки `AUDIT`.
- [ ] Резервная копия базы создана (см. [backup-restore.md](backup-restore.md)).
- [ ] Фронтенд: `https://<домен-фронтенда>/` отдаёт страницу с `id="root"`, файлы из `/assets/` —
      с `Cache-Control: public, max-age=31536000, immutable`, `index.html` — с `no-cache`.
- [ ] Через страницу фронтенда работают вход, доска, календарь и загрузка изображения (cookie
      уходят на домен API того же сайта). Тот же сценарий по HTTP — `infra/smoke-test.sh https://<домен-фронтенда>`.

## Чек-лист 152-ФЗ (техническая часть)

- [ ] Все ресурсы созданы в `ru-central1`, резервные копии — там же.
- [ ] База доступна только из приватной подсети.
- [ ] Бакет с изображениями приватный; в публичном бакете только статика фронтенда.
- [ ] Секреты — в Lockbox, не в коде и не в репозитории.
- [ ] HTTPS; cookie `HttpOnly` + `Secure` + `SameSite=Lax`; CSRF включён.
- [ ] В логах нет паролей, ключей комнат и токенов.
