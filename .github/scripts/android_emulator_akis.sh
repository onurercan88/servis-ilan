#!/usr/bin/env bash
# android.yml içindeki emülatör işi bu betiği çağırır.
#
# Neden ayrı betik: reactivecircus/android-emulator-runner `script:` girdisini
# satır satır bölüp her satırı ayrı bir `sh -c` ile çalıştırır. Bu yüzden satır
# sonu `\`, döngü, `if` gibi çok satırlı kabuk yapıları orada çalışmaz; ayrıca
# `sh` (dash) `pipefail` bilmediğinden `flutter drive | tee` borusunda test
# hatası `tee`nin başarısı altında kaybolurdu.
#
# Çıktılar `simulator/` altına yazılır (iş akışı bu klasörü artifact olarak yükler):
#   simulator/akis/*.png   test_driver/integration_test.dart'ın yazdığı görüntüler
#   simulator/akis.log     flutter drive çıktısı
#   simulator/logcat.txt   emülatörün son sistem günlüğü
#   simulator/son-ekran.png testten sonra emülatörün ekranı (ANR vb. teşhisi için)

set -uo pipefail

SERIAL="emulator-5554"
mkdir -p simulator/akis

# Emülatör "açıldı" (sys.boot_completed=1) dese de paket yöneticisi biraz geç
# hazır olabilir; APK kurulumu "Can't find service: package" ile düşmesin.
adb -s "$SERIAL" wait-for-device
hazir=0
for _ in $(seq 1 60); do
  cikti=$(adb -s "$SERIAL" shell pm path android 2>/dev/null | tr -d '\r' || true)
  case "$cikti" in
    package:*)
      hazir=1
      break
      ;;
  esac
  sleep 2
done
if [ "$hazir" -ne 1 ]; then
  echo "::error::Emülatörün paket yöneticisi 2 dakikada hazır olmadı"
  exit 1
fi

model=$(adb -s "$SERIAL" shell getprop ro.product.model | tr -d '\r')
api=$(adb -s "$SERIAL" shell getprop ro.build.version.sdk | tr -d '\r')
echo "Cihaz: $model (API $api)"

# Masaüstü testlerindeki akışların aynısı, gerçek Android motoruyla.
flutter drive \
  --driver=test_driver/integration_test.dart \
  --target=integration_test/app_flow_test.dart \
  -d "$SERIAL" 2>&1 | tee simulator/akis.log
durum=${PIPESTATUS[0]}

# Teşhis çıktıları: test düşse de alınır, kendileri hata sayılmaz.
adb -s "$SERIAL" logcat -d -v threadtime 2>&1 | tail -n 30000 > simulator/logcat.txt || true
adb -s "$SERIAL" exec-out screencap -p > simulator/son-ekran.png || true

adet=$(find simulator/akis -name '*.png' | wc -l | tr -d ' ')
echo "Ekran görüntüsü sayısı: $adet (flutter drive çıkış kodu: $durum)"
if [ "$durum" -eq 0 ] && [ "$adet" -eq 0 ]; then
  echo "::error::Test geçti ama hiç ekran görüntüsü yazılmadı"
  exit 1
fi
exit "$durum"
