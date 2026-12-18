import 'dart:async';
import 'dart:convert';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/config/app_config.dart';
import '../../core/errors/app_exception.dart';
import '../../core/theme/app_theme.dart';
import '../../providers/return_location_provider.dart';

/// Uygulama logosu. Marka geçişi (mavi → lacivert) tema renklerinden bağımsızdır
/// ve iki temada da aynıdır; köşe yarıçapı logonun boyutuyla orantılıdır
/// (sabit bir yarıçap küçük logoda daire, büyükte keskin görünürdü).
class AppLogo extends StatelessWidget {
  const AppLogo({super.key, this.size = 40});

  final double size;

  @override
  Widget build(BuildContext context) => Semantics(
    label: AppConfig.appName,
    child: Container(
      width: size,
      height: size,
      decoration: BoxDecoration(
        gradient: const LinearGradient(
          begin: Alignment.topLeft,
          end: Alignment.bottomRight,
          colors: [AppColors.blue, AppColors.navy],
        ),
        borderRadius: BorderRadius.circular(size * 0.32),
        // Küçük logoda gölge gürültü olur; yalnızca büyüklerde (karşılama,
        // giriş istemi) yumuşak bir derinlik verilir.
        boxShadow: size >= 56 ? context.cardShadow : null,
      ),
      // Beyaz: marka geçişinin (mavi-lacivert) üstünde her iki temada da
      // okunur; temanın onPrimary'si koyu temada koyu lacivert olurdu.
      child: Icon(
        Icons.airport_shuttle_rounded,
        color: Colors.white,
        size: size * 0.6,
      ),
    ),
  );
}

/// Yükleniyor / hata / veri durumlarını tek yerde ele alır. Yenileme sırasında
/// ve yenileme başarısız olduğunda eski veri ekranda kalır.
class AsyncView<T> extends StatefulWidget {
  const AsyncView({
    super.key,
    required this.value,
    required this.builder,
    this.onRetry,
    this.dataKey,
  });

  final AsyncValue<T> value;
  final Widget Function(T data) builder;
  final VoidCallback? onRetry;

  /// Veriyi belirleyen girdi (arama filtresi, il, kullanıcı). Değiştiyse eski
  /// veri başka bir girdiye aittir: istek başarısız olunca hata gösterilir.
  final Object? dataKey;

  @override
  State<AsyncView<T>> createState() => _AsyncViewState<T>();
}

class _AsyncViewState<T> extends State<AsyncView<T>> {
  /// "Tekrar dene"den sonra düğmenin kapalı kaldığı en kısa süre. Hata hemen
  /// dönse bile ardışık dokunuşlar sunucuya anında istek yağdırmaz.
  static const _retryWait = Duration(seconds: 2);

  /// Sunucu bekleme süresi bildirdiyse (429) düğme o kadar kapalı kalır.
  static const _retryWaitMax = Duration(seconds: 60);

  /// Son başarılı verinin [AsyncView.dataKey] değeri.
  Object? _loadedKey;

  /// Doluyken "Tekrar dene" kapalıdır.
  Timer? _retryCooldown;

  /// [_retryCooldown] sunucunun bildirdiği süreyle mi kuruldu? Öyleyse kapalı
  /// düğmenin nedeni ekranda yazılır.
  bool _serverAsked = false;

  /// Sunucunun bekleme süresini bildirdiği hata değeri. Süre, hata ilk
  /// görüldüğünde (değer değişince) bir kez başlar; yeniden çizimler süreyi
  /// uzatmaz.
  AsyncValue<T>? _waitedFor;

  @override
  void didUpdateWidget(AsyncView<T> oldWidget) {
    super.didUpdateWidget(oldWidget);
    // Bekleme eski girdinin isteğine aitti; yeni girdinin hatası kendi süresini
    // getirir ya da hiç beklemez.
    if (widget.dataKey != oldWidget.dataKey) _stopCooldown();
  }

  @override
  void dispose() {
    _retryCooldown?.cancel();
    super.dispose();
  }

  void _startCooldown(Duration wait, {required bool serverAsked}) {
    _retryCooldown?.cancel();
    _serverAsked = serverAsked;
    _retryCooldown = Timer(wait, () {
      _retryCooldown = null;
      _serverAsked = false;
      if (mounted) setState(() {});
    });
  }

  void _stopCooldown() {
    _retryCooldown?.cancel();
    _retryCooldown = null;
    _serverAsked = false;
  }

  /// Hata ilk görüldüğünde sunucunun istediği bekleme başlar: düğme, kullanıcı
  /// ona basmadan önce de kapalı kalır (erken basış sunucuya boş istek
  /// attırırdı). Build içinde kurulur; zamanlayıcı yalnızca bir sonraki çizimde
  /// görünen durumu değiştirir.
  void _waitIfServerAsked(AsyncValue<T> value, Object error) {
    if (widget.onRetry == null || identical(_waitedFor, value)) return;
    final asked = error is AppException ? error.retryAfter : null;
    if (asked == null) return;
    _waitedFor = value;
    _startCooldown(
      asked < _retryWait
          ? _retryWait
          : (asked > _retryWaitMax ? _retryWaitMax : asked),
      serverAsked: true,
    );
  }

  void _retry() {
    // Aynı karedeki ikinci dokunuş da buraya düşer: düğmenin kapanması bir
    // sonraki karede görünür.
    if (_retryCooldown != null) return;
    // Sunucu süresi hata görüldüğünde başladı ve doldu; burada yalnızca
    // ardışık dokunuşlara karşı kısa koruma kurulur.
    _startCooldown(_retryWait, serverAsked: false);
    setState(() {});
    widget.onRetry?.call();
  }

  @override
  Widget build(BuildContext context) {
    final value = widget.value;
    if (value is AsyncData<T> && !value.isLoading) _loadedKey = widget.dataKey;
    // Veri yokken yenilenen hata ekranı yükleniyor görünmezse dokunuşa geri
    // bildirim olmaz.
    return value.when(
      skipLoadingOnReload: value.hasValue,
      skipLoadingOnRefresh: value.hasValue,
      skipError: _loadedKey == widget.dataKey,
      data: widget.builder,
      loading: () => const Padding(
        padding: EdgeInsets.all(AppSpacing.xxxl),
        child: Center(child: CircularProgressIndicator.adaptive()),
      ),
      error: (error, _) {
        _waitIfServerAsked(value, error);
        final waiting = _retryCooldown != null;
        return EmptyState(
          icon: Icons.cloud_off_outlined,
          title: errorMessage(error),
          // Kapalı düğme ekran okuyucuya nedensiz görünmesin.
          message: waiting && _serverAsked
              ? 'Sunucu biraz beklemenizi istedi. Birazdan tekrar deneyebilirsiniz.'
              : null,
          actionLabel: widget.onRetry == null ? null : 'Tekrar dene',
          onAction: widget.onRetry == null || waiting ? null : _retry,
        );
      },
    );
  }
}

/// Aşağı çekince veriler yeniden istenir. İstek başarısız olursa eski veri
/// ekranda kaldığı için hata ayrıca bildirilir.
class PullToRefresh extends StatelessWidget {
  const PullToRefresh({
    super.key,
    required this.onRefresh,
    required this.child,
  });

  final Future<Object?> Function() onRefresh;
  final Widget child;

  @override
  Widget build(BuildContext context) => RefreshIndicator.adaptive(
    onRefresh: () async {
      try {
        await onRefresh();
      } catch (error) {
        if (context.mounted) showMessage(context, errorMessage(error));
      }
    },
    // RefreshIndicator içeriği gevşek kısıtlarla yerleştirir: kısa içerik (boş
    // durum) kendi genişliğine daralıp sola yaslanırdı. Alan tam doldurulur.
    child: LayoutBuilder(
      builder: (context, box) => ConstrainedBox(
        constraints: BoxConstraints(
          minWidth: box.hasBoundedWidth ? box.maxWidth : 0,
          minHeight: box.hasBoundedHeight ? box.maxHeight : 0,
        ),
        child: child,
      ),
    ),
  );
}

/// Doğrulama başarısız olunca ilk hatalı alanı hata yazısıyla birlikte görünür
/// kılar. Odaktaki alanın kaydırması yalnızca giriş kutusunu gösterir; hata
/// yazısı kutunun altında sonradan açıldığı için ekran dışında kalabilirdi.
void showFirstFormError(BuildContext? formContext) {
  if (formContext == null) return;
  WidgetsBinding.instance.addPostFrameCallback((_) {
    if (!formContext.mounted) return;
    BuildContext? target;
    void visit(Element element) {
      if (target != null) return;
      if (element is StatefulElement) {
        final state = element.state;
        if (state is FormFieldState && state.hasError) {
          target = element;
          return;
        }
      }
      element.visitChildren(visit);
    }

    (formContext as Element).visitChildren(visit);
    final found = target;
    if (found == null || !found.mounted) return;
    Scrollable.ensureVisible(
      found,
      alignment: 0.1,
      duration: const Duration(milliseconds: 250),
      curve: Curves.easeOut,
    );
  });
}

class EmptyState extends StatelessWidget {
  const EmptyState({
    super.key,
    required this.icon,
    required this.title,
    this.message,
    this.actionLabel,
    this.onAction,
  });

  final IconData icon;
  final String title;
  final String? message;
  final String? actionLabel;
  final VoidCallback? onAction;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final scheme = theme.colorScheme;
    return Padding(
      padding: const EdgeInsets.all(AppSpacing.xxxl),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          // Simge yumuşak bir tonal dairenin içinde: boş ekran soğuk değil
          // sakin görünür. Daire dolgu ile büyür, sabit boyutu yoktur.
          DecoratedBox(
            decoration: BoxDecoration(
              color: scheme.secondaryContainer,
              shape: BoxShape.circle,
            ),
            child: Padding(
              padding: const EdgeInsets.all(18),
              child: Icon(icon, size: 32, color: scheme.onSecondaryContainer),
            ),
          ),
          const SizedBox(height: AppSpacing.lg),
          Text(
            title,
            textAlign: TextAlign.center,
            style: theme.textTheme.titleMedium,
          ),
          if (message != null) ...[
            const SizedBox(height: AppSpacing.sm),
            Text(
              message!,
              textAlign: TextAlign.center,
              style: theme.textTheme.bodyMedium?.copyWith(
                color: scheme.onSurfaceVariant,
              ),
            ),
          ],
          if (actionLabel != null) ...[
            const SizedBox(height: AppSpacing.xl),
            FilledButton(onPressed: onAction, child: Text(actionLabel!)),
          ],
        ],
      ),
    );
  }
}

class SectionHeader extends StatelessWidget {
  const SectionHeader(this.title, {super.key, this.onSeeAll});

  final String title;
  final VoidCallback? onSeeAll;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.only(top: AppSpacing.xxl, bottom: AppSpacing.md),
    child: Row(
      children: [
        Expanded(
          child: Semantics(
            header: true,
            child: Text(
              title,
              style: Theme.of(context).textTheme.titleMedium
                  ?.copyWith(fontWeight: FontWeight.w800),
            ),
          ),
        ),
        if (onSeeAll != null)
          TextButton(onPressed: onSeeAll, child: const Text('Tümünü gör')),
      ],
    ),
  );
}

class UserAvatar extends StatelessWidget {
  const UserAvatar({
    super.key,
    required this.name,
    this.imageUrl,
    this.radius = 24,
    this.isCompany = false,
  });

  final String name;
  final String? imageUrl;
  final double radius;
  final bool isCompany;

  ImageProvider? get _image {
    final url = imageUrl;
    if (url == null) return null;
    if (url.startsWith('data:')) {
      return MemoryImage(base64Decode(url.substring(url.indexOf(',') + 1)));
    }
    return NetworkImage(url);
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final image = _image;
    return CircleAvatar(
      radius: radius,
      backgroundColor: scheme.secondaryContainer,
      foregroundImage: image,
      child: image != null
          ? null
          : Icon(
              isCompany ? Icons.business_rounded : Icons.person_rounded,
              size: radius,
              color: scheme.onSecondaryContainer,
              semanticLabel: name,
            ),
    );
  }
}

class InfoBanner extends StatelessWidget {
  const InfoBanner({
    super.key,
    required this.text,
    this.icon = Icons.info_outline,
  });

  final String text;
  final IconData icon;

  @override
  Widget build(BuildContext context) {
    // Pastel mavi zemin + koyu mavi yazı (tonal). Durum yalnızca renkle değil
    // simge ve metinle de verilir.
    final tone = context.tones.info;
    return Container(
      // Yatay dolgu bilerek dar: bilgi yazısı dar ekranda büyük yazı boyutunda
      // fazladan satıra bölünmesin; cömertlik dikey dolgudan gelir.
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 14),
      decoration: BoxDecoration(
        color: tone.container,
        borderRadius: AppRadius.inputBorder,
      ),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Icon(icon, size: 20, color: tone.onContainer),
          const SizedBox(width: 10),
          Expanded(
            child: Text(
              text,
              style: Theme.of(context).textTheme.bodyMedium
                  ?.copyWith(color: tone.onContainer),
            ),
          ),
        ],
      ),
    );
  }
}

void showMessage(BuildContext context, String message) {
  ScaffoldMessenger.of(context)
    ..hideCurrentSnackBar()
    ..showSnackBar(SnackBar(content: Text(message)));
}

Future<bool> confirm(
  BuildContext context, {
  required String title,
  required String message,
  required String confirmLabel,
  bool destructive = false,
}) async {
  final result = await showDialog<bool>(
    context: context,
    builder: (context) => AlertDialog.adaptive(
      title: Text(title),
      content: Text(message),
      actions: [
        TextButton(
          onPressed: () => Navigator.pop(context, false),
          child: const Text('Vazgeç'),
        ),
        TextButton(
          onPressed: () => Navigator.pop(context, true),
          style: destructive
              ? TextButton.styleFrom(
                  foregroundColor: Theme.of(context).colorScheme.error,
                )
              : null,
          child: Text(confirmLabel),
        ),
      ],
    ),
  );
  return result ?? false;
}

/// Giriş/üyelik ekranını açar; doğrulamadan sonra bu sayfaya dönülür.
void _openAuth(BuildContext context, WidgetRef ref, String path) {
  ref
      .read(returnLocationProvider.notifier)
      .remember(GoRouter.of(context).state.uri.toString());
  context.push(path);
}

/// Üyelik gerektiren işlemlerde misafire gösterilir.
class LoginPrompt extends ConsumerWidget {
  const LoginPrompt({super.key, required this.message});

  final String message;

  @override
  Widget build(BuildContext context, WidgetRef ref) => Padding(
    padding: const EdgeInsets.all(AppSpacing.xxl),
    child: Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        const Center(child: AppLogo(size: 64)),
        const SizedBox(height: AppSpacing.xl),
        Text(
          message,
          textAlign: TextAlign.center,
          style: Theme.of(context).textTheme.titleMedium,
        ),
        const SizedBox(height: AppSpacing.xxl),
        FilledButton(
          onPressed: () => _openAuth(context, ref, '/login'),
          child: const Text('Giriş Yap'),
        ),
        const SizedBox(height: AppSpacing.md),
        OutlinedButton(
          onPressed: () => _openAuth(context, ref, '/register'),
          child: const Text('Üye Ol'),
        ),
      ],
    ),
  );
}

Future<void> showLoginSheet(BuildContext context, String message) =>
    showModalBottomSheet<void>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      builder: (sheetContext) => SingleChildScrollView(
        child: _SheetLoginPrompt(message: message, parent: context),
      ),
    );

class _SheetLoginPrompt extends ConsumerWidget {
  const _SheetLoginPrompt({required this.message, required this.parent});

  final String message;
  final BuildContext parent;

  void _go(BuildContext context, WidgetRef ref, String path) {
    Navigator.pop(context);
    _openAuth(parent, ref, path);
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) => SafeArea(
    child: Padding(
      padding: const EdgeInsets.fromLTRB(
        AppSpacing.xxl,
        AppSpacing.xs,
        AppSpacing.xxl,
        AppSpacing.xxl,
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text(
            message,
            textAlign: TextAlign.center,
            style: Theme.of(context).textTheme.titleMedium,
          ),
          const SizedBox(height: AppSpacing.xxl),
          FilledButton(
            onPressed: () => _go(context, ref, '/login'),
            child: const Text('Giriş Yap'),
          ),
          const SizedBox(height: AppSpacing.md),
          OutlinedButton(
            onPressed: () => _go(context, ref, '/register'),
            child: const Text('Üye Ol'),
          ),
        ],
      ),
    ),
  );
}

/// Büyük yazı boyutunda düğme yazısı kelime ortasından bölünmesin: tek satırda
/// kalır, sığmazsa sığacağı kadar küçülür.
class ButtonLabel extends StatelessWidget {
  const ButtonLabel(this.text, {super.key});

  final String text;

  @override
  Widget build(BuildContext context) =>
      FittedBox(fit: BoxFit.scaleDown, child: Text(text, maxLines: 1));
}

/// Gönderimi engelleyen sorunu düğmenin hemen üstünde gösterir. Alttan çıkan
/// bildirim düğmeyi kapattığı için kullanılmaz.
class FormProblem extends StatelessWidget {
  const FormProblem(this.message, {super.key});

  final String message;

  @override
  Widget build(BuildContext context) {
    // Pastel kırmızı zemin + koyu kırmızı yazı (tonal hata etiketi).
    final tone = context.tones.error;
    return Padding(
      padding: const EdgeInsets.only(bottom: AppSpacing.md),
      child: Semantics(
        liveRegion: true,
        child: DecoratedBox(
          decoration: BoxDecoration(
            color: tone.container,
            borderRadius: AppRadius.inputBorder,
          ),
          child: Padding(
            padding: const EdgeInsets.symmetric(
              horizontal: AppSpacing.lg,
              vertical: AppSpacing.md,
            ),
            child: Text(
              message,
              textAlign: TextAlign.center,
              style: Theme.of(context).textTheme.bodyMedium?.copyWith(
                color: tone.onContainer,
                fontWeight: FontWeight.w600,
              ),
            ),
          ),
        ),
      ),
    );
  }
}

/// iOS onay kutusunun varsayılan çerçevesi çok soluk; onay alanları görünsün.
/// Kalınlık tema onay kutusuyla (2 px) aynıdır.
BorderSide checkboxSide(BuildContext context, {bool isError = false}) {
  final scheme = Theme.of(context).colorScheme;
  return BorderSide(color: isError ? scheme.error : scheme.outline, width: 2);
}

/// Yan yana yerleşimlerin alt alta dizilmesi gereken yazı boyutu.
bool isLargeText(BuildContext context) =>
    MediaQuery.textScalerOf(context).scale(1) > 1.3;
