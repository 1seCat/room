#!/usr/bin/env bash
# Резервная копия для развёртывания на отдельном сервере (docs/deployment-server.md):
# база данных и хранилище (изображения, ключи защиты).
#
#   infra/backup.sh      → backups/komnata-ГГГГ-ММ-ДД.dump и backups/komnata-minio-ГГГГ-ММ-ДД.tgz
#
# Запускается на сервере рядом с работающим приложением; настройки берёт из infra/.env.
# Копии базы и хранилища делаются парой — на это рассчитано восстановление в инструкции.
# KEEP_DAYS (по умолчанию 30) — сколько дней хранить копии в backups/.
set -euo pipefail

cd "$(dirname "$0")"
KEEP_DAYS="${KEEP_DAYS:-30}"
day="$(date +%F)"
mkdir -p backups

# save <имя файла> <команда…>: результат команды пишется в backups/<имя файла>.
# Сначала — во временный файл, чтобы при сбое не осталась неполная копия и не была затёрта хорошая.
save() {
  local name="$1"
  shift
  local tmp
  tmp="$(mktemp "backups/.$name.XXXXXX")"
  if "$@" > "$tmp"; then
    mv "$tmp" "backups/$name"
    printf '%s  %s\n' "$name" "$(du -h "backups/$name" | cut -f1)"
  else
    rm -f "$tmp"
    printf 'Не удалось сохранить %s\n' "$name" >&2
    return 1
  fi
}

save "komnata-$day.dump" \
  docker compose exec -T postgres sh -c 'pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Fc'

save "komnata-minio-$day.tgz" \
  docker compose exec -T minio tar czf - -C /bitnami/minio/data .

find backups -name 'komnata-*' -mtime +"$KEEP_DAYS" -delete
