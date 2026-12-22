import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../core/config/app_config.dart';
import '../../../core/errors/app_exception.dart';
import '../../../core/theme/app_theme.dart';
import '../../../core/utils/formatters.dart';
import '../../../core/utils/in_flight.dart';
import '../../../models/models.dart';
import '../../../providers/core_providers.dart';
import '../../../providers/listing_providers.dart';
import '../../../providers/session_provider.dart';
import '../../../shared/widgets/common.dart';
import '../../../shared/widgets/listing_card.dart';
import '../listing_info.dart';
import '../../../shared/widgets/tonal.dart';
import 'listing_draft.dart';
import 'listing_form.dart';

/// "İlan Ver" sekmesi.
class CreateListingScreen extends ConsumerWidget {
  const CreateListingScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final account = ref.watch(accountProvider);
    if (account == null) {
      return Scaffold(
        appBar: AppBar(title: const Text('İlan Ver')),
        body: const Center(
          child: SingleChildScrollView(
            child: LoginPrompt(
              message: 'İlan vermek için üye olun veya giriş yapın.',
            ),
          ),
        ),
      );
    }
    // Hesap değişince taslak sıfırlanır.
    return ListingWizard(key: ValueKey(account.user.id), account: account);
  }
}

class EditListingScreen extends ConsumerWidget {
  const EditListingScreen({super.key, required this.listingId});

  final String listingId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final account = ref.watch(accountProvider);
    final value = ref.watch(listingProvider(listingId));
    final listing = value.value;
    if (account != null &&
        listing != null &&
        listing.ownerId == account.user.id) {
      return ListingWizard(account: account, listing: listing);
    }
    return Scaffold(
      appBar: AppBar(title: const Text('İlanı Düzenle')),
      body: AsyncView(
        value: value,
        onRetry: () => ref.invalidate(listingProvider(listingId)),
        builder: (_) => const EmptyState(
          icon: Icons.lock_outline,
          title: 'Bu ilanı düzenleyemezsiniz.',
        ),
      ),
    );
  }
}

class ListingWizard extends ConsumerStatefulWidget {
  const ListingWizard({super.key, required this.account, this.listing});

  final Account account;

  /// Doluysa düzenleme modu.
  final Listing? listing;

  @override
  ConsumerState<ListingWizard> createState() => _ListingWizardState();
}

class _ListingWizardState extends ConsumerState<ListingWizard> {
  static const _titles = ['İlan tipi', 'İlan detayları', 'Ön izleme'];

  final _form = GlobalKey<FormState>();
  late ListingDraft _draft;

  /// Taslağın ilk dolduruluş hali.
  late String _pristine;
  late int _step;
  ListingInput? _input;
  final _flight = InFlight();
  var _busy = false;

  /// "Devam" engellenince düğmelerin üstünde gösterilir. Alttan çıkan
  /// bildirim düğmeyi kapattığı için kullanılmaz.
  String? _problem;

  bool get _editing => widget.listing != null;
  int get _firstStep => _editing ? 1 : 0;

  /// Yöneticinin ilanı onaya gitmeden yayınlanır.
  bool get _autoApproved => widget.account.isAdmin;

  /// Düzenlenen ilanın kaydedilmeden önceki onay durumu.
  ModerationStatus? get _wasModeration => widget.listing?.moderation;

  ContactPreference get _contact => ContactPreference(
    allowCall: _draft.allowCall,
    allowWhatsApp: _draft.allowWhatsApp,
  );

  /// Kaydetmek ilanı yeniden onaya göndermez: içerik aynı ya da yalnızca
  /// iletişim izni kapatıldı.
  bool get _keepsApproval {
    final saved = widget.listing;
    return saved != null &&
        saved.moderation != ModerationStatus.rejected &&
        _input!.copyWith(contact: _contact).keepsApprovalOf(saved.content);
  }

  String get _submitLabel {
    if (_autoApproved) return _editing ? 'Kaydet' : 'Yayınla';
    if (!_editing) return 'Onaya gönder';
    return _wasModeration == ModerationStatus.rejected
        ? 'Yeniden gönder'
        : 'Kaydet';
  }

  /// Önizlemede, göndermenin ne olacağını anlatan not.
  String get _reviewNote {
    final days = AppConfig.listingLifetime.inDays;
    if (_autoApproved) return 'İlanınız doğrudan yayınlanır.';
    return switch (_wasModeration) {
      null =>
        'Gönderdikten sonra ekibimiz ilanınızı inceler. Onaylanınca yayına '
            'girer ve $days gün görünür.',
      ModerationStatus.approved when _keepsApproval =>
        'İlan içeriğini değiştirmediniz; kaydettiğinizde yeniden incelenmez.',
      ModerationStatus.approved =>
        'Kaydettiğinizde ilanınız yeniden incelenir. Onaylanana kadar '
            'yayında görünmez.',
      ModerationStatus.rejected =>
        'Yeniden gönderdiğinizde ekibimiz ilanınızı tekrar inceler. '
            'Onaylanınca yayına girer ve $days gün görünür.',
      ModerationStatus.pending =>
        'İlanınız şu an inceleniyor. Yaptığınız değişiklikler de '
            'incelemede görülür.',
    };
  }

  /// Kayıttan dönen ilanın durumuna göre gösterilen ileti. [was]: kayıttan
  /// önceki onay durumu (kayıt sonrası ilan yenilenip değişebilir).
  String _savedMessage(Listing saved, ModerationStatus? was) {
    if (saved.moderation != ModerationStatus.pending) {
      return _editing
          ? 'İlanınız güncellendi.'
          : 'İlanınız yayında. '
                '${AppConfig.listingLifetime.inDays} gün görünecek.';
    }
    if (!_editing) return 'İlanınız onaya gönderildi.';
    return switch (was) {
      ModerationStatus.approved =>
        'Değişiklikler kaydedildi. İlanınız yeniden onaya gönderildi.',
      ModerationStatus.rejected => 'İlanınız yeniden onaya gönderildi.',
      _ => 'İlanınız güncellendi.',
    };
  }

  @override
  void initState() {
    super.initState();
    _reset();
  }

  void _reset() {
    final listing = widget.listing;
    _draft = listing == null
        ? (ListingDraft()..prefill(widget.account))
        : ListingDraft.fromListing(listing);
    _pristine = _draft.snapshot;
    _step = _firstStep;
    _input = null;
    _problem = null;
  }

  /// Profil değiştiyse ve forma henüz dokunulmadıysa yeni bilgilerle doldurur.
  @override
  void didUpdateWidget(ListingWizard oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (_editing || _busy || widget.account == oldWidget.account) return;
    final old = _draft;
    final fresh = ListingDraft()
      ..type = old.type
      ..prefill(widget.account);
    if (old.snapshot != _pristine || fresh.snapshot == _pristine) {
      fresh.dispose();
      return;
    }
    _draft = fresh;
    _pristine = fresh.snapshot;
    _problem = null;
    // Ön izleme eski bilgilerle kurulmuştu.
    if (_step == 2) _step = 1;
    // Eski form ağaçtan çıktıktan sonra denetleyicileri bırak.
    WidgetsBinding.instance.addPostFrameCallback((_) => old.dispose());
  }

  @override
  void dispose() {
    _draft.dispose();
    super.dispose();
  }

  void _goTo(int step) {
    FocusScope.of(context).unfocus();
    setState(() {
      _step = step;
      _problem = null;
    });
  }

  void _continue() {
    final fieldsValid = _form.currentState!.validate();
    final missing = _draft.missingSelection;
    if (!fieldsValid || missing != null) {
      setState(
        () => _problem = missing ?? 'Lütfen işaretli alanları düzeltin.',
      );
      showFirstFormError(_form.currentContext);
      return;
    }
    _input = _draft.build();
    _goTo(2);
  }

  /// Onay penceresi de dahil tek seferde çalışır: gönderim sürerken (ya da
  /// pencere açıkken) gelen ikinci dokunuş ikinci ilan oluşturmasın.
  Future<void> _publish() => _flight.run(_send);

  Future<void> _send() async {
    final contact = _contact;
    if (!contact.sharesPhone) {
      final (question, label) = _autoApproved
          ? ('yayınlansın mı?', 'Yine de yayınla')
          : _keepsApproval
          ? ('kaydedilsin mi?', 'Yine de kaydet')
          : ('onaya gönderilsin mi?', 'Yine de gönder');
      final proceed = await confirm(
        context,
        title: 'Telefonunuz paylaşılmayacak',
        message:
            'İletişim onayı vermediğiniz için kimse size ulaşamaz. Yine de '
            '$question',
        confirmLabel: label,
      );
      if (!proceed || !mounted) return;
    }
    final router = GoRouter.of(context);
    final messenger = ScaffoldMessenger.of(context);
    final actions = ref.read(listingActionsProvider);
    final was = _wasModeration;
    setState(() => _busy = true);
    try {
      final saved = await actions.save(
        _input!.copyWith(contact: contact),
        id: widget.listing?.id,
      );
      messenger.showSnackBar(
        SnackBar(content: Text(_savedMessage(saved, was))),
      );
      if (_editing) {
        router.pop();
      } else {
        final old = _draft;
        setState(_reset);
        // Eski form ağaçtan çıktıktan sonra denetleyicileri bırak.
        WidgetsBinding.instance.addPostFrameCallback((_) => old.dispose());
        router.push('/listing/${saved.id}');
      }
    } catch (error) {
      if (mounted) showMessage(context, errorMessage(error));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Widget _typeStep() => ListView(
    padding: const EdgeInsets.fromLTRB(
      AppSpacing.page,
      AppSpacing.sm,
      AppSpacing.page,
      AppSpacing.xxl,
    ),
    children: [
      for (final type in ListingType.allowedFor(widget.account.user.role))
        Padding(
          padding: const EdgeInsets.only(bottom: AppSpacing.md),
          child: Card(
            child: ListTile(
              contentPadding: const EdgeInsets.symmetric(
                horizontal: AppSpacing.lg,
                vertical: AppSpacing.sm,
              ),
              leading: TonalIcon(
                listingTypeIcon(type),
                tone: listingTypeTone(context, type),
                iconSize: 28,
              ),
              title: Text(
                type.label,
                style: Theme.of(context).textTheme.titleMedium,
              ),
              trailing: const Icon(Icons.chevron_right),
              onTap: () {
                _draft.type = type;
                _goTo(1);
              },
            ),
          ),
        ),
    ],
  );

  Widget _detailStep() => SingleChildScrollView(
    key: const ValueKey('details'),
    keyboardDismissBehavior: ScrollViewKeyboardDismissBehavior.onDrag,
    padding: const EdgeInsets.fromLTRB(
      AppSpacing.page,
      0,
      AppSpacing.page,
      AppSpacing.xxl,
    ),
    child: Form(
      key: _form,
      autovalidateMode: _problem != null
          ? AutovalidateMode.onUserInteraction
          : AutovalidateMode.disabled,
      child: ListingFormFields(key: ValueKey(_draft.type), draft: _draft),
    ),
  );

  Widget _previewStep() {
    final now = ref.read(clockProvider)();
    final account = widget.account;
    final preview = Listing(
      id: 'preview',
      ownerId: account.user.id,
      ownerName: account.company?.name ?? account.user.publicName,
      companyId: account.company?.id,
      content: _input!,
      createdAt: now,
      publishedAt: widget.listing?.publishedAt ?? now,
      expiresAt:
          widget.listing?.expiresAt ?? now.add(AppConfig.listingLifetime),
    );
    final phone = formatPhone(account.user.phone);

    return SingleChildScrollView(
      key: const ValueKey('preview'),
      padding: const EdgeInsets.fromLTRB(
        AppSpacing.page,
        0,
        AppSpacing.page,
        AppSpacing.xxl,
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          InfoBanner(text: 'İlanınız aşağıdaki gibi görünecek. $_reviewNote'),
          const SizedBox(height: AppSpacing.lg),
          ListingCard(preview, onTap: () {}),
          const SizedBox(height: AppSpacing.xl),
          Card(
            child: Column(
              children: [
                ListTile(
                  leading: TonalIcon(
                    Icons.shield_outlined,
                    tone: context.tones.info,
                  ),
                  title: const Text('İletişim onayı'),
                  subtitle: Text(
                    '$phone numaranız yalnızca giriş yapan üyelere ve '
                    'seçtiğiniz yollarla gösterilir.',
                  ),
                ),
                CheckboxListTile.adaptive(
                  controlAffinity: ListTileControlAffinity.leading,
                  side: checkboxSide(context),
                  title: const Text('Telefonla aranmayı onaylıyorum'),
                  value: _draft.allowCall,
                  onChanged: (v) => setState(() => _draft.allowCall = v!),
                ),
                CheckboxListTile.adaptive(
                  controlAffinity: ListTileControlAffinity.leading,
                  side: checkboxSide(context),
                  title: const Text('WhatsApp’tan yazılmasını onaylıyorum'),
                  subtitle: const Text(
                    'Bir üye WhatsApp düğmesine dokununca numaranız ve ilan '
                    'başlığınız, yurt dışındaki WhatsApp’a iletilir.',
                  ),
                  value: _draft.allowWhatsApp,
                  onChanged: (v) => setState(() => _draft.allowWhatsApp = v!),
                ),
              ],
            ),
          ),
          const SectionHeader('Detay görünümü'),
          ListingInfo(preview),
        ],
      ),
    );
  }

  Widget? _bottomBar() {
    if (_step == 0) return null;
    final isPreview = _step == 2;
    return SoftBottomBar(
      padding: EdgeInsets.fromLTRB(
        AppSpacing.page,
        AppSpacing.md,
        AppSpacing.page,
        AppSpacing.md + MediaQuery.viewInsetsOf(context).bottom,
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          if (_problem != null) FormProblem(_problem!),
          Row(
            children: [
              if (_step > _firstStep) ...[
                Expanded(
                  child: OutlinedButton(
                    onPressed: _busy ? null : () => _goTo(_step - 1),
                    child: ButtonLabel(isPreview ? 'Düzenle' : 'Geri'),
                  ),
                ),
                const SizedBox(width: AppSpacing.md),
              ],
              Expanded(
                flex: 2,
                child: FilledButton(
                  onPressed: _busy
                      ? null
                      : isPreview
                      ? _publish
                      : _continue,
                  child: ButtonLabel(isPreview ? _submitLabel : 'Devam'),
                ),
              ),
            ],
          ),
        ],
      ),
    );
  }

  @override
  Widget build(BuildContext context) => PopScope(
    // Kaydederken geri dönülmesin: geç gelen yanıt başka sayfayı kapatmasın.
    canPop: !_busy && _step == _firstStep,
    onPopInvokedWithResult: (didPop, _) {
      if (!didPop && !_busy) _goTo(_step - 1);
    },
    child: Scaffold(
      appBar: AppBar(
        title: Text(_editing ? 'İlanı Düzenle' : 'İlan Ver'),
        bottom: PreferredSize(
          // Tema, ilerleme çubuğunu 6 px yapar; yanlarda sayfa boşluğu kalır.
          preferredSize: const Size.fromHeight(6),
          child: Padding(
            padding: const EdgeInsets.symmetric(horizontal: AppSpacing.page),
            child: LinearProgressIndicator(value: (_step + 1) / 3),
          ),
        ),
      ),
      body: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(
              AppSpacing.page,
              AppSpacing.lg,
              AppSpacing.page,
              AppSpacing.md,
            ),
            child: Text(
              'Adım ${_step + 1}/3 · ${_titles[_step]}'
              '${_step > 0 ? ' · ${_draft.type!.label}' : ''}',
              style: Theme.of(context).textTheme.labelLarge?.copyWith(
                color: Theme.of(context).colorScheme.onSurfaceVariant,
              ),
            ),
          ),
          Expanded(
            child: switch (_step) {
              0 => _typeStep(),
              1 => _detailStep(),
              _ => _previewStep(),
            },
          ),
        ],
      ),
      bottomNavigationBar: _bottomBar(),
    ),
  );
}
