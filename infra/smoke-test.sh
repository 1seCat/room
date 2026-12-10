#!/usr/bin/env bash
# Smoke-тест работающего стенда: основной сценарий по HTTP — от регистрации до выхода.
#
#   infra/smoke-test.sh [адрес]        по умолчанию http://localhost:8088 (фронтенд из docker compose)
#
# Если адрес указывает на фронтенд, запросы к /api идут через его nginx-прокси — проверяется вся цепочка.
# Для проверки одного API укажите его адрес, например http://localhost:8080.
# Нужны curl и jq. Скрипт регистрирует двух пользователей с комнатой и в конце удаляет их:
# после проверки в базе ничего не остаётся, поэтому его можно запускать на рабочем сервере.
set -euo pipefail

BASE="${1:-http://localhost:8088}"
BASE="${BASE%/}"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT

PASS=0
FAIL=0
CSRF_HEADER='X-CSRF-Token'
CSRF_TOKEN=''

check() {
  # check <0|1> <описание>: 0 — проверка пройдена
  local number=$((PASS + FAIL + 1))
  if [ "$1" -eq 0 ]; then
    PASS=$((PASS + 1)); printf 'ok   %2d. %s\n' "$number" "$2"
  else
    FAIL=$((FAIL + 1)); printf 'FAIL %2d. %s\n' "$number" "$2"
  fi
}

# request <cookie-jar> <метод> <путь> [тело JSON] → STATUS, RESPONSE
request() {
  local jar="$1" method="$2" path="$3" body="${4:-}"
  local args=(-s -o "$TMP/body" -X "$method" -H 'Accept: application/json' -b "$jar" -c "$jar" -w '%{http_code}')
  if [ -n "$body" ]; then args+=(-H 'Content-Type: application/json' --data "$body"); fi
  if [ "$method" != GET ] && [ -n "$CSRF_TOKEN" ]; then args+=(-H "$CSRF_HEADER: $CSRF_TOKEN"); fi
  STATUS="$(curl "${args[@]}" "$BASE$path" || true)"
  RESPONSE="$(cat "$TMP/body" 2>/dev/null || true)"
}

# upload <cookie-jar> <файл> → STATUS, RESPONSE
upload() {
  STATUS="$(curl -s -o "$TMP/body" -X POST -H "$CSRF_HEADER: $CSRF_TOKEN" -b "$1" -c "$1" \
    -F "file=@$2;type=image/png" -w '%{http_code}' "$BASE/api/files" || true)"
  RESPONSE="$(cat "$TMP/body")"
}

# refresh_csrf <cookie-jar>: токен привязан к пользователю — берём заново после каждого изменения сессии
refresh_csrf() {
  request "$1" GET /api/auth/csrf-token
  CSRF_TOKEN="$(jq -r '.requestToken // empty' <<<"$RESPONSE")"
  CSRF_HEADER="$(jq -r '.headerName // "X-CSRF-Token"' <<<"$RESPONSE")"
}

expect() { [ "$STATUS" = "$1" ]; }

# jq_is <выражение> <ожидание>: значение выражения по RESPONSE равно ожидаемому
jq_is() { [ "$(jq -r "$1" <<<"$RESPONSE" 2>/dev/null)" = "$2" ]; }

A="$TMP/a.cookies"
B="$TMP/b.cookies"
STAMP="$(date +%s)"
LOGIN_A="smoke-a-$STAMP"
LOGIN_B="smoke-b-$STAMP"
PASSWORD='Smoke-Test-Passw0rd-2026'

echo "Стенд: $BASE"

# --- Доступность ---
request "$TMP/none" GET /health/live
expect 200 && check 0 "GET /health/live → 200" || check 1 "GET /health/live → $STATUS (ожидался 200)"

request "$TMP/none" GET /health/ready
expect 200 && jq_is .status Healthy && check 0 "GET /health/ready → 200, Healthy" \
  || check 1 "GET /health/ready → $STATUS $RESPONSE (ожидалось 200 Healthy)"

# --- Регистрация и комната ---
request "$TMP/none" POST /api/auth/register '{"login":"smoke","password":"x","passwordConfirmation":"x","scenario":"create"}'
expect 400 && jq_is .code csrf_token_invalid && check 0 "Изменяющий запрос без CSRF-токена → 400 csrf_token_invalid" \
  || check 1 "Запрос без CSRF-токена → $STATUS $RESPONSE (ожидалось 400 csrf_token_invalid)"

refresh_csrf "$A"
[ -n "$CSRF_TOKEN" ] && check 0 "GET /api/auth/csrf-token выдаёт токен" || check 1 "CSRF-токен не получен: $RESPONSE"

request "$A" POST /api/auth/register "$(jq -nc --arg l "$LOGIN_A" --arg p "$PASSWORD" \
  '{login:$l,password:$p,passwordConfirmation:$p,scenario:"create",displayName:"Smoke A",timeZoneId:"Europe/Moscow",roomName:"Smoke room"}')"
expect 201 && [ -n "$(jq -r '.roomKey // empty' <<<"$RESPONSE")" ] && jq_is .room.isOwner true \
  && check 0 "Регистрация с созданием комнаты → 201, ключ показан, владелец" \
  || check 1 "Регистрация A → $STATUS $RESPONSE"
ROOM_KEY="$(jq -r '.roomKey // empty' <<<"$RESPONSE")"
USER_A="$(jq -r '.user.id // empty' <<<"$RESPONSE")"

request "$A" GET /api/me
expect 200 && jq_is .user.login "$LOGIN_A" && jq_is .room.role owner \
  && check 0 "GET /api/me: пользователь и комната с ролью owner" \
  || check 1 "GET /api/me → $STATUS $RESPONSE"

refresh_csrf "$B"
# Ключ вводится как угодно: регистр и дефисы игнорируются
NORMALIZED_KEY="$(printf '%s' "$ROOM_KEY" | tr -d '-' | tr 'A-Z' 'a-z')"
request "$B" POST /api/auth/register "$(jq -nc --arg l "$LOGIN_B" --arg p "$PASSWORD" --arg k "$NORMALIZED_KEY" \
  '{login:$l,password:$p,passwordConfirmation:$p,scenario:"join",displayName:"Smoke B",timeZoneId:"Asia/Tbilisi",roomKey:$k}')"
expect 201 && jq_is .room.isOwner false && check 0 "Подключение к комнате по ключу без дефисов и в нижнем регистре → 201, участник" \
  || check 1 "Регистрация B → $STATUS $RESPONSE"

request "$A" GET /api/rooms/current/members
expect 200 && jq_is '.items | length' 2 && check 0 "В комнате два участника" \
  || check 1 "Список участников → $STATUS $RESPONSE"

# --- Доска ---
refresh_csrf "$A"
request "$A" POST /api/boards/me/records '{"type":"tactility","title":"Smoke","text":"","positionX":120.5,"positionY":-30,"width":240,"height":180}'
expect 201 && jq_is .positionX 120.5 && check 0 "Создание стикера → 201 с координатами" \
  || check 1 "Создание стикера → $STATUS $RESPONSE"
RECORD_ID="$(jq -r '.id // empty' <<<"$RESPONSE")"

request "$A" PATCH "/api/boards/me/records/$RECORD_ID/position" '{"positionX":200.5,"width":300}'
expect 204 && check 0 "Перемещение и изменение размера → 204" || check 1 "Перемещение → $STATUS $RESPONSE"

request "$A" GET "/api/boards/$USER_A"
expect 200 && jq_is '.records[0].positionX' 200.5 && jq_is '.records[0].width' 300 \
  && check 0 "Положение и размер сохранены (200.5, ширина 300)" || check 1 "Доска A → $STATUS $RESPONSE"

refresh_csrf "$B"
request "$B" PUT "/api/boards/me/records/$RECORD_ID" '{"type":"other","title":"Чужой","text":""}'
expect 404 && check 0 "Чужой стикер нельзя изменить напрямую (PUT с чужим id → 404)" \
  || check 1 "Изменение чужого стикера → $STATUS $RESPONSE (ожидалось 404)"

request "$B" GET "/api/boards/$USER_A"
expect 200 && jq_is '.records | length' 1 && jq_is '.records[0].isFavorite' false \
  && check 0 "Участник видит доску владельца; стикер не в избранном" || check 1 "Доска A глазами B → $STATUS $RESPONSE"

request "$B" PUT "/api/boards/records/$RECORD_ID/favorite"
expect 204 && check 0 "Избранное: добавление → 204" || check 1 "Добавление в избранное → $STATUS $RESPONSE"

request "$B" GET "/api/boards/$USER_A?favoritesOnly=true"
expect 200 && jq_is '.records | length' 1 && check 0 "Фильтр избранного участника показывает стикер" \
  || check 1 "favoritesOnly (B) → $STATUS $RESPONSE"

request "$A" GET "/api/boards/$USER_A?favoritesOnly=true"
expect 200 && jq_is '.records | length' 0 && check 0 "Избранное персонально: у владельца фильтр пуст" \
  || check 1 "favoritesOnly (A) → $STATUS $RESPONSE"

# --- Календарь ---
refresh_csrf "$A"
request "$A" POST /api/calendar/me/records '{"localDateTime":"2026-12-10T18:30:00","timeZoneId":"Europe/Moscow","title":"Smoke","text":""}'
expect 201 && jq_is .dateTimeUtc "2026-12-10T15:30:00Z" \
  && check 0 "Запись 18:30 Europe/Moscow сохранена как 15:30 UTC" || check 1 "Создание записи → $STATUS $RESPONSE"

request "$A" POST /api/calendar/me/records '{"localDateTime":"2027-03-14T02:30:00","timeZoneId":"America/New_York","title":"Gap","text":""}'
expect 400 && check 0 "Несуществующее локальное время (перевод часов) → 400" \
  || check 1 "Несуществующее время → $STATUS $RESPONSE (ожидалось 400)"

request "$B" GET "/api/calendar/users/$USER_A/records?fromUtc=2026-12-01T00:00:00Z&toUtc=2027-01-01T00:00:00Z"
expect 200 && jq_is '.records | length' 1 && check 0 "Участник читает календарь владельца" \
  || check 1 "Календарь A глазами B → $STATUS $RESPONSE"

# --- Файлы ---
# Пиксель 1×1 PNG
printf '%s' 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==' | base64 -d > "$TMP/pixel.png"
refresh_csrf "$A"
upload "$A" "$TMP/pixel.png"
expect 201 && [ -n "$(jq -r '.thumbnailUrl // empty' <<<"$RESPONSE")" ] \
  && check 0 "Загрузка PNG → 201 с миниатюрой" || check 1 "Загрузка файла → $STATUS $RESPONSE"
FILE_ID="$(jq -r '.id // empty' <<<"$RESPONSE")"
THUMB_URL="$(jq -r '.thumbnailUrl // empty' <<<"$RESPONSE")"
case "$THUMB_URL" in /*) THUMB_URL="$BASE$THUMB_URL" ;; esac

THUMB_RESULT="$(curl -s -o "$TMP/thumb" -b "$A" -w '%{http_code} %{content_type}' "$THUMB_URL" || true)"
[ "$THUMB_RESULT" = "200 image/webp" ] && check 0 "Миниатюра отдаётся как image/webp после проверки прав" \
  || check 1 "Миниатюра → $THUMB_RESULT (ожидалось 200 image/webp)"

request "$A" DELETE "/api/files/$FILE_ID"
expect 204 && check 0 "Удаление неприкреплённого файла → 204" || check 1 "Удаление файла → $STATUS $RESPONSE"

request "$A" GET "/api/files/$FILE_ID"
expect 404 && check 0 "Удалённый файл недоступен (404)" || check 1 "Файл после удаления → $STATUS (ожидалось 404)"

request "$A" DELETE "/api/boards/me/records/$RECORD_ID"
expect 204 && check 0 "Удаление стикера → 204" || check 1 "Удаление стикера → $STATUS $RESPONSE"

# --- Выход ---
refresh_csrf "$A"
request "$A" POST /api/auth/logout
expect 204 && check 0 "Выход → 204" || check 1 "Выход → $STATUS $RESPONSE"

CSRF_TOKEN=''
request "$A" GET /api/me
expect 401 && check 0 "После выхода сессия не действует (401)" || check 1 "GET /api/me после выхода → $STATUS (ожидался 401)"

# --- Удаление тестовых пользователей: после проверки в базе ничего не остаётся ---
# Владелец входит снова и удаляет аккаунт — вместе с ним удаляется комната, аккаунт участника остаётся.
refresh_csrf "$A"
request "$A" POST /api/auth/login "$(jq -nc --arg l "$LOGIN_A" --arg p "$PASSWORD" '{login:$l,password:$p}')"
expect 200 && check 0 "Повторный вход после выхода → 200" || check 1 "Повторный вход → $STATUS $RESPONSE"

refresh_csrf "$A"
request "$A" DELETE /api/me "$(jq -nc --arg p "$PASSWORD" '{password:$p}')"
expect 204 && check 0 "Удаление аккаунта владельца → 204 (комната удаляется вместе с ним)" \
  || check 1 "Удаление аккаунта A → $STATUS $RESPONSE"

request "$B" GET /api/me
expect 200 && jq_is .user.login "$LOGIN_B" && jq_is .room null \
  && check 0 "После удаления комнаты аккаунт участника сохранён, комнаты у него нет" \
  || check 1 "GET /api/me (B) после удаления комнаты → $STATUS $RESPONSE"

refresh_csrf "$B"
request "$B" DELETE /api/me "$(jq -nc --arg p "$PASSWORD" '{password:$p}')"
expect 204 && check 0 "Удаление аккаунта участника → 204" || check 1 "Удаление аккаунта B → $STATUS $RESPONSE"

# --- Статика фронтенда (только если она раздаётся по этому адресу) ---
CSRF_TOKEN=''
request "$TMP/none" GET /
if printf '%s' "$RESPONSE" | grep -q 'id="root"'; then
  SCRIPT_SRC="$(grep -o 'src="[^"]*\.js"' "$TMP/body" | head -n 1 | cut -d'"' -f2)"
  STATUS="$(curl -s -o /dev/null -w '%{http_code}' "$BASE$SCRIPT_SRC" || true)"
  expect 200 && check 0 "Бандл приложения отдаётся (200)" || check 1 "Бандл $SCRIPT_SRC → $STATUS"

  request "$TMP/none" GET /some/unknown/path
  expect 200 && printf '%s' "$RESPONSE" | grep -q 'id="root"' \
    && check 0 "Любой путь отдаёт страницу приложения (SPA)" || check 1 "Неизвестный путь → $STATUS"
else
  echo "Статика фронтенда по этому адресу не раздаётся — её проверки пропущены."
fi

echo
echo "Пройдено $PASS, ошибок $FAIL."
[ "$FAIL" -eq 0 ]
