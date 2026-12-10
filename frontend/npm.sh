#!/usr/bin/env sh
# Запускает команды npm внутри контейнера Node: на машине Node.js может быть не установлен.
#
#   ./npm.sh install              установить зависимости
#   ./npm.sh run build            проверка типов и сборка в dist/
#   ./npm.sh test                 unit-тесты
#   ./npm.sh run dev -- --host    сервер разработки на http://localhost:5173
#                                (API должен работать на http://localhost:8080)
#
# Нужен Docker. Порт 5173 пробрасывается только для команды dev.
#
# Переменные окружения, которые передаются в контейнер (если заданы):
#   VITE_API_PROXY_TARGET        адрес API для сервера разработки (по умолчанию http://localhost:8080)
#   VITE_API_BASE                адрес API, вшитый в сборку; нужен, только если статика
#                                лежит не там, где API (пример в docs/deployment.md)
set -eu
DIR="$(cd "$(dirname "$0")" && pwd)"
TTY=""
if [ -t 0 ]; then TTY="-it"; fi
PORT=""
for arg in "$@"; do
  if [ "$arg" = "dev" ]; then PORT="-p 5173:5173"; fi
done
# docker run -e ИМЯ без значения передаёт переменную, только если она задана в окружении.
exec docker run --rm $TTY --user "$(id -u):$(id -g)" -e HOME=/tmp -e npm_config_cache=/tmp/npm-cache \
  -e VITE_API_PROXY_TARGET -e VITE_API_BASE \
  $PORT -v "$DIR:/app" -w /app node:24-alpine npm "$@"
