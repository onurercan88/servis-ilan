import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/errors/app_exception.dart';
import '../../core/theme/app_theme.dart';
import '../../core/utils/formatters.dart';
import '../../models/models.dart';
import '../../providers/moderation_providers.dart';
import '../../providers/session_provider.dart';
import '../../shared/widgets/common.dart';
import '../../shared/widgets/tonal.dart';

/// Aramanın başlaması için en az karakter.
const _minQueryLength = 2;

/// Yazmayı bıraktıktan sonra aramanın gecikmesi.
const _searchDelay = Duration(milliseconds: 300);

/// Yöneticinin moderatör yetkisi verip aldığı ekran. Yönetici hesabında yetki
/// değişikliği yapılamaz; yönetici sunucuda atanır.
class ModeratorsScreen extends ConsumerStatefulWidget {
  const ModeratorsScreen({super.key});

  @override
  ConsumerState<ModeratorsScreen> createState() => _ModeratorsScreenState();
}

class _ModeratorsScreenState extends ConsumerState<ModeratorsScreen> {
  final _search = TextEditingController();
  Timer? _debounce;

  /// Aramada kullanılan, kırpılmış sorgu.
  var _query = '';

  /// İşlemi süren kullanıcılar (çift dokunuşa karşı).
  final _busy = <String>{};

  @override
  void dispose() {
    _debounce?.cancel();
    _search.dispose();
    super.dispose();
  }

  void _onChanged(String value) {
    // Temizleme düğmesi yazıya göre görünür.
    setState(() {});
    _debounce?.cancel();
    _debounce = Timer(_searchDelay, () {
      if (mounted) setState(() => _query = value.trim());
    });
  }

  void _clear() {
    _debounce?.cancel();
    _search.clear();
    setState(() => _query = '');
  }

  Future<void> _change(
    String userId, {
    required bool enabled,
    required String success,
  }) async {
    // Düğmenin kapanması bir sonraki karede görünür: ikinci dokunuş yok sayılır.
    if (_busy.contains(userId)) return;
    setState(() => _busy.add(userId));
    try {
      await ref
          .read(moderationActionsProvider)
          .setModerator(userId, enabled: enabled);
      if (mounted) showMessage(context, success);
    } catch (error) {
      if (mounted) showMessage(context, errorMessage(error));
    } finally {
      if (mounted) setState(() => _busy.remove(userId));
    }
  }

  Future<void> _revoke(User user) async {
    final approved = await confirm(
      context,
      title: 'Yetkiyi kaldır',
      message:
          '${user.fullName} artık ilanları onaylayıp reddedemeyecek. '
          'Kendisine bildirim gönderilir.',
      confirmLabel: 'Yetkiyi kaldır',
      destructive: true,
    );
    if (!approved || !mounted) return;
    await _change(
      user.id,
      enabled: false,
      success: '${user.fullName} için moderatör yetkisi kaldırıldı.',
    );
  }

  Future<void> _grant(Account account) => _change(
    account.user.id,
    enabled: true,
    success:
        '${account.displayName} artık moderatör. '
        'Kendisine bildirim gönderildi.',
  );

  Widget _searchResults() {
    if (_query.length < _minQueryLength) return const SizedBox.shrink();
    return AsyncView(
      value: ref.watch(userSearchProvider(_query)),
      onRetry: () => ref.invalidate(userSearchProvider(_query)),
      builder: (results) {
        if (results.isEmpty) {
          return Padding(
            padding: const EdgeInsets.symmetric(vertical: AppSpacing.md),
            child: Text(
              'Eşleşen kullanıcı bulunamadı.',
              style: _hintStyle(context),
            ),
          );
        }
        return _PersonList([
          for (final account in results)
            _PersonRow(
              name: account.displayName,
              detail: account.company != null
                  ? 'Firma · ${account.user.fullName}'
                  : account.user.role.label,
              phone: account.user.phone,
              isCompany: account.company != null,
              badge: switch (account.staffRole) {
                StaffRole.admin => 'Yönetici',
                StaffRole.moderator => 'Zaten moderatör',
                StaffRole.none => null,
              },
              action: account.staffRole == StaffRole.none
                  ? FilledButton.tonal(
                      onPressed: _busy.contains(account.user.id)
                          ? null
                          : () => _grant(account),
                      child: _PersonButtonLabel(
                        'Yetki ver',
                        person: account.displayName,
                      ),
                    )
                  : null,
            ),
        ]);
      },
    );
  }

  Widget _moderatorList(List<User> people) {
    final onlyAdmins = people.every((user) => user.staffRole.isAdmin);
    final scheme = Theme.of(context).colorScheme;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        _PersonList([
          for (final user in people)
            _PersonRow(
              name: user.fullName,
              detail: user.role.label,
              phone: user.phone,
              isCompany: user.role == UserRole.company,
              badge: user.staffRole.isAdmin ? 'Yönetici' : null,
              action: user.staffRole.isAdmin
                  ? null
                  : TextButton(
                      style: TextButton.styleFrom(
                        foregroundColor: scheme.error,
                      ),
                      onPressed: _busy.contains(user.id)
                          ? null
                          : () => _revoke(user),
                      child: _PersonButtonLabel(
                        'Yetkiyi kaldır',
                        person: user.fullName,
                      ),
                    ),
            ),
        ]),
        if (onlyAdmins)
          Padding(
            padding: const EdgeInsets.only(top: AppSpacing.md),
            child: Text(
              'Henüz moderatör yok. Yukarıdaki aramayla bir kullanıcıya '
              'yetki verebilirsiniz.',
              style: _hintStyle(context),
            ),
          ),
      ],
    );
  }

  /// Boş durum ve yönlendirme yazıları: ikincil renk.
  TextStyle? _hintStyle(BuildContext context) {
    final theme = Theme.of(context);
    return theme.textTheme.bodyMedium?.copyWith(
      color: theme.colorScheme.onSurfaceVariant,
    );
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Moderatörler')),
      body: PullToRefresh(
        onRefresh: () => ref.refresh(moderatorsProvider.future),
        child: ListView(
          physics: const AlwaysScrollableScrollPhysics(),
          keyboardDismissBehavior: ScrollViewKeyboardDismissBehavior.onDrag,
          padding: const EdgeInsets.fromLTRB(
            AppSpacing.page,
            AppSpacing.sm,
            AppSpacing.page,
            AppSpacing.xxl,
          ),
          children: [
            const InfoBanner(
              text:
                  'Moderatörler ilanları ve şikâyetleri inceler. Yönetici '
                  'yetkisi uygulamadan verilmez.',
            ),
            const SectionHeader('Moderatör ekle'),
            TextField(
              controller: _search,
              textInputAction: TextInputAction.search,
              onChanged: _onChanged,
              onSubmitted: (value) {
                _debounce?.cancel();
                setState(() => _query = value.trim());
              },
              decoration: InputDecoration(
                labelText: 'Telefon ya da ad ile ara',
                hintText: '5XX XXX XX XX veya ad',
                helperText: 'En az $_minQueryLength karakter yazın',
                prefixIcon: const Icon(Icons.search),
                suffixIcon: _search.text.isEmpty
                    ? null
                    : IconButton(
                        tooltip: 'Aramayı temizle',
                        icon: const Icon(Icons.close),
                        onPressed: _clear,
                      ),
              ),
            ),
            const SizedBox(height: AppSpacing.md),
            _searchResults(),
            const SectionHeader('Yetkililer'),
            AsyncView(
              value: ref.watch(moderatorsProvider),
              dataKey: ref.watch(accountProvider)?.user.id,
              onRetry: () => ref.invalidate(moderatorsProvider),
              builder: (people) {
                if (people.isEmpty) {
                  return Text(
                    'Yetkili bulunamadı.',
                    style: _hintStyle(context),
                  );
                }
                return _moderatorList(people);
              },
            ),
          ],
        ),
      ),
    );
  }
}

/// Aralarında ince, içeriden başlayan çizgi olan kişi satırları.
class _PersonList extends StatelessWidget {
  const _PersonList(this.rows);

  final List<_PersonRow> rows;

  @override
  Widget build(BuildContext context) => Card(
    child: Column(
      children: [
        for (final (index, row) in rows.indexed) ...[
          if (index > 0)
            const Divider(indent: AppSpacing.xl, endIndent: AppSpacing.xl),
          row,
        ],
      ],
    ),
  );
}

/// Ad, hesap türü ve telefon (yönetici içindir). Yetkili listesinde ve tam
/// numarayla aramada telefon açıktır; ad ya da numara parçasıyla aramada sunucu
/// maskeli ("5** *** ** 67") gönderir ve olduğu gibi gösterilir. Düğme, büyük
/// yazıda da sıkışmasın diye metnin altında yer alır.
class _PersonRow extends StatelessWidget {
  const _PersonRow({
    required this.name,
    required this.detail,
    required this.phone,
    required this.isCompany,
    this.badge,
    this.action,
  });

  final String name;
  final String detail;
  final String phone;
  final bool isCompany;

  /// "Yönetici", "Zaten moderatör" gibi işlem yapılamayan durum etiketi.
  final String? badge;
  final Widget? action;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final scheme = theme.colorScheme;
    return Padding(
      padding: const EdgeInsets.all(AppSpacing.xl),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              UserAvatar(name: name, isCompany: isCompany),
              const SizedBox(width: AppSpacing.lg),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(name, style: theme.textTheme.titleMedium),
                    Text(
                      detail,
                      style: theme.textTheme.bodyMedium?.copyWith(
                        color: scheme.onSurfaceVariant,
                      ),
                    ),
                    Text(
                      formatPhone(phone),
                      style: theme.textTheme.bodyMedium?.copyWith(
                        color: scheme.onSurfaceVariant,
                      ),
                    ),
                  ],
                ),
              ),
            ],
          ),
          if (badge != null) ...[
            const SizedBox(height: AppSpacing.md),
            Align(
              alignment: Alignment.centerLeft,
              child: TonalLabel(
                badge!,
                tone: context.tones.info,
                icon: Icons.verified_user_outlined,
                style: theme.textTheme.labelMedium,
              ),
            ),
          ],
          if (action != null) ...[
            const SizedBox(height: AppSpacing.md),
            Align(alignment: Alignment.centerRight, child: action),
          ],
        ],
      ),
    );
  }
}

/// Listedeki aynı adlı düğmeler ekran okuyucuda kime ait olduğu belli olsun:
/// "Elif Demir için Yetki ver".
class _PersonButtonLabel extends StatelessWidget {
  const _PersonButtonLabel(this.text, {required this.person});

  final String text;
  final String person;

  @override
  Widget build(BuildContext context) => Semantics(
    label: '$person için $text',
    excludeSemantics: true,
    child: ButtonLabel(text),
  );
}
