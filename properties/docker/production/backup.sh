#!/bin/sh
# Backs up the platform's and Keycloak's databases into BACKUP_DIR (default ./backups), checks that each archive can be
# read, and removes archives older than BACKUP_KEEP_DAYS (default 14; at most 35, docs/DATA-RETENTION.md).
# Run it daily from cron, and copy the archives, encrypted, to another machine. Restoring: docs/OPERATIONS.md, section 7.
set -eu
umask 077
target=${BACKUP_DIR:-$(cd "$(dirname "$0")" && pwd)/backups}
keep=${BACKUP_KEEP_DAYS:-14}
if [ "$keep" -lt 1 ] || [ "$keep" -gt 35 ]; then
  echo "BACKUP_KEEP_DAYS must be between 1 and 35." >&2
  exit 1
fi

mkdir -p "$target"
cd "$(dirname "$0")"
stamp=$(date -u +%Y%m%dT%H%M%SZ)
for database in observability keycloak; do
  file="$target/$database-$stamp.dump"
  # The final name appears only after a complete, readable dump, so an interrupted run never looks like a backup.
  docker compose exec -T postgres pg_dump -U postgres -Fc "$database" > "$file.partial"
  docker compose exec -T postgres pg_restore --list < "$file.partial" > /dev/null
  mv "$file.partial" "$file"
  echo "$file"
done

find "$target" -maxdepth 1 -name '*.dump' -mtime "+$keep" -exec rm -- {} +
