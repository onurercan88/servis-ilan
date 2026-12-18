import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'repository_providers.dart';

/// `sent`: şimdi yeni SMS istendi. `resendIn`: "Tekrar gönder" için kalan süre.
typedef OtpTicket = ({bool sent, Duration resendIn});

/// Yeni SMS istenmeyip önceki kod kullanıldığında gösterilir.
const otpStillValidMessage = 'Daha önce gönderilen kod hâlâ geçerli.';

/// Doğrulama kodu isteklerinin tek yeri: geçerliliği süren bir kod varken aynı
/// numaraya yeniden SMS istemez.
///
/// Giriş ve üyelik denemesi başarısız olduğunda ("kayıtlı hesap yok" ya da
/// "zaten kayıtlı") sunucu kodu tüketmez. Bu yollarda ikinci bir SMS hem
/// ücretlidir hem de 60 saniyelik bekleme yüzünden kullanıcıyı durdurur.
class OtpRequests {
  OtpRequests(this._request, {this.clock = DateTime.now});

  static const resendAfter = Duration(seconds: 60);

  /// Sunucudaki kod 5 dakika geçerli; yazmaya zaman kalsın diye biraz kısa.
  static const reuseFor = Duration(minutes: 4);

  final Future<void> Function(String phone) _request;
  final DateTime Function() clock;
  final _sentAt = <String, DateTime>{};

  /// Yanıtı beklenen istekler. "Gönderildi" kaydı yanıttan sonra yazıldığı
  /// için eşzamanlı çağrılar (çift dokunuş) burada tek isteğe indirilir.
  final _pending = <String, Future<OtpTicket>>{};

  /// Geçerli bir kod yoksa ister.
  Future<OtpTicket> ensureSent(String phone) {
    final pending = _pending[phone];
    if (pending != null) return pending;
    final sentAt = _sentAt[phone];
    if (sentAt != null) {
      final age = clock().difference(sentAt);
      // Cihaz saati geri alınmışsa yaş eksi çıkar: eski kayda güvenilmez.
      if (!age.isNegative && age < reuseFor) {
        final left = resendAfter - age;
        return Future.value((
          sent: false,
          resendIn: left.isNegative ? Duration.zero : left,
        ));
      }
    }
    return send(phone);
  }

  /// Her durumda yeni kod ister ("Tekrar gönder"). Aynı numara için istek
  /// sürerken yeni istek atılmaz, o isteğin sonucu paylaşılır.
  Future<OtpTicket> send(String phone) =>
      _pending[phone] ??= _send(phone).whenComplete(() {
        _pending.remove(phone);
      });

  Future<OtpTicket> _send(String phone) async {
    await _request(phone);
    _sentAt[phone] = clock();
    return (sent: true, resendIn: resendAfter);
  }

  /// Kod kullanıldı: sonraki istek yeni kod almalı.
  void consumed(String phone) => _sentAt.remove(phone);
}

final otpRequestsProvider = Provider<OtpRequests>((ref) {
  final repository = ref.watch(authRepositoryProvider);
  return OtpRequests(repository.requestOtp);
});
