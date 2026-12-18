#!/bin/sh
# Veritabanı, yüklenen dosyalar ve erişim kayıtlarının yedeği: /var/backups/servis.
# Root'un cron'undan günde bir çalıştırılır (README.md "Yedekleme"). Yedekler kişisel veri taşır: yalnız root okur (klasör 0700, dosyalar 0600).
#
# Hata davranışı: her dosya önce .yarim adıyla yazılıp doğrulanır; üçü de tamamsa yeniden adlandırılır, yani bir yedek takımı ya tamdır ya yoktur.
# Herhangi bir adım başarısız olursa yarım dosyalar silinir, betik sıfırdan farklı kodla çıkar ve eski yedeklere DOKUNULMAZ.
# Eski yedekler yalnızca başarılı bir yedekten sonra budanır: veritabanı ve yüklemeler 30 gün, erişim kayıtları 7 gün
# (her kayıt arşivi tüm kayıtları içerir; uzun saklama için son arşivi sunucu dışına kopyalayın, README "Yedekleme").
set -eu
umask 077
cd "$(dirname "$0")"

hedef=/var/backups/servis
gun="$(date +%F-%H%M)" # saat de olsun: aynı günkü yedek güncelleme öncesindekinin üstüne yazmasın
mkdir -p "$hedef"
chmod 700 "$hedef"

# Disk %90 ve üstü doluysa uyarır (cron günlüğüne düşer) ama yedeği durdurmaz: yedek, disk dolmadan önce de alınmalıdır.
disk_denetle() {
  kullanim="$(df -P "$hedef" | awk 'NR == 2 { sub("%", "", $5); print $5 }')"
  case "$kullanim" in '' | *[!0-9]*) return 0 ;; esac
  if [ "$kullanim" -ge 90 ]; then
    echo "UYARI: $hedef diski %$kullanim dolu. Eski dosyaları ve Docker artıklarını temizleyin ya da diski büyütün (README: Güncelleme, geri alma ve günlükler)." >&2
  fi
}

# Başarısızlıkta (ya da sinyalle kesilirse) bu çalışmanın yarım dosyaları silinir; çıkış kodu değişmez.
tamam=0
temizle() {
  if [ "$tamam" != 1 ]; then
    rm -f "$hedef"/*-"$gun".dump.yarim "$hedef"/*-"$gun".tgz.yarim
    echo "HATA: yedek tamamlanamadı; yarım dosyalar silindi, eski yedeklere dokunulmadı." >&2
  fi
}
trap temizle EXIT
trap 'exit 1' HUP INT TERM

disk_denetle

# </dev/null: exec, betiği başlatan terminale yapıştırılmış sonraki satırları girdi diye yutmasın.
docker compose exec -T postgres pg_dump -U servis -Fc servis_ilan < /dev/null > "$hedef/db-$gun.dump.yarim"
# Boş ya da bozuk döküm yedek sayılmasın: içindekiler listesi okunabilmeli.
docker compose exec -T postgres pg_restore -l < "$hedef/db-$gun.dump.yarim" > /dev/null

for birim in uploads caddy_logs; do
  # Kapsayıcıdaki tar kendi umask'ıyla çalışır: dosya 0600 olsun diye umask kapsayıcı içinde de verilir.
  docker run --rm -v "servis-ilan_$birim:/data:ro" -v "$hedef:/out" alpine:3.22 \
    sh -c 'umask 077 && tar czf "/out/$1" -C /data .' sh "$birim-$gun.tgz.yarim"
  tar tzf "$hedef/$birim-$gun.tgz.yarim" > /dev/null
done

# Üçü de tamam: ancak şimdi nihai adlarına alınır.
for dosya in "db-$gun.dump" "uploads-$gun.tgz" "caddy_logs-$gun.tgz"; do
  mv "$hedef/$dosya.yarim" "$hedef/$dosya"
done
tamam=1

# Budama yalnızca buraya, yani başarılı bir yedekten sonra gelir (başarısız yedek eski kopyaları silmez).
find "$hedef" -maxdepth 1 \( -name 'db-*.dump' -o -name 'uploads-*.tgz' \) -mtime +30 -delete
find "$hedef" -maxdepth 1 -name 'caddy_logs-*.tgz' -mtime +7 -delete
find "$hedef" -maxdepth 1 -name '*.yarim' -mmin +1440 -delete # elle kesilmiş eski denemelerin artığı

disk_denetle
echo "$(date -Is) yedek tamam: $gun"
