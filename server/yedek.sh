#!/bin/sh
# Veritabanı, yüklenen dosyalar ve erişim kayıtlarının yedeği: /var/backups/servis. 30 günden eski yedekleri siler.
# Root'un cron'undan günde bir çalıştırılır (README.md "Yedekleme"). Yedekler kişisel veri taşır: yalnız root okur.
set -eu
umask 077
cd "$(dirname "$0")"

hedef=/var/backups/servis
gun="$(date +%F-%H%M)" # saat de olsun: aynı günkü yedek güncelleme öncesindekinin üstüne yazmasın
mkdir -p "$hedef"

# Yarım kalan döküm yedek sanılmasın diye önce .yarim adıyla yazılır.
# </dev/null: exec, betiği başlatan terminale yapıştırılmış sonraki satırları girdi diye yutmasın.
docker compose exec -T postgres pg_dump -U servis -Fc servis_ilan < /dev/null > "$hedef/db-$gun.dump.yarim"
mv "$hedef/db-$gun.dump.yarim" "$hedef/db-$gun.dump"

for birim in uploads caddy_logs; do
  docker run --rm -v "servis-ilan_$birim:/data:ro" -v "$hedef:/out" alpine tar czf "/out/$birim-$gun.tgz" -C /data .
done

find "$hedef" -maxdepth 1 \( -name 'db-*.dump' -o -name 'uploads-*.tgz' -o -name 'caddy_logs-*.tgz' \) -mtime +30 -delete
