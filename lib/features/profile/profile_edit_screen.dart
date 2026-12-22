import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/errors/app_exception.dart';
import '../../core/theme/app_theme.dart';
import '../../core/utils/formatters.dart';
import '../../models/models.dart';
import '../../providers/listing_providers.dart';
import '../../providers/session_provider.dart';
import '../../shared/widgets/common.dart';
import '../auth/profile_form.dart';

class ProfileEditScreen extends ConsumerStatefulWidget {
  const ProfileEditScreen({super.key});

  @override
  ConsumerState<ProfileEditScreen> createState() => _ProfileEditScreenState();
}

class _ProfileEditScreenState extends ConsumerState<ProfileEditScreen> {
  final _form = GlobalKey<FormState>();
  late final Account? _account = ref.read(accountProvider);
  late final ProfileDraft? _draft = _account == null
      ? null
      : ProfileDraft.fromAccount(_account);
  var _submitted = false;
  var _busy = false;
  String? _problem;

  @override
  void dispose() {
    _draft?.dispose();
    super.dispose();
  }

  Future<void> _save() async {
    // Düğmenin kapanması bir sonraki karede görünür: ikinci dokunuş ikinci
    // kayıt isteği atmasın.
    final draft = _draft!;
    if (_busy || draft.uploading.value) return;
    final account = _account!;
    setState(() => _submitted = true);
    final fieldsValid = _form.currentState!.validate();
    if (!fieldsValid || !draft.selectionsValid) {
      setState(() => _problem = 'Lütfen eksik alanları tamamlayın.');
      showFirstFormError(_form.currentContext);
      return;
    }
    final updated = Account(
      user: User(
        id: account.user.id,
        role: account.user.role,
        phone: account.user.phone,
        createdAt: account.user.createdAt,
        fullName: draft.fullName.text.trim(),
        province: draft.province!,
        district: draft.district!,
        photoUrl: account.company == null ? draft.imageUrl : null,
      ),
      company: account.company == null
          ? null
          : Company(
              id: account.company!.id,
              name: draft.companyName.text.trim(),
              contactName: draft.fullName.text.trim(),
              province: draft.province!,
              district: draft.district!,
              logoUrl: draft.imageUrl,
            ),
      driver: draft.driverProfile,
      hostess: draft.hostessProfile,
    );
    final router = GoRouter.of(context);
    final messenger = ScaffoldMessenger.of(context);
    final revision = ref.read(dataRevisionProvider.notifier);
    setState(() => _busy = true);
    try {
      await ref.read(sessionProvider.notifier).updateAccount(updated);
      revision.bump();
      messenger.showSnackBar(
        const SnackBar(content: Text('Profiliniz güncellendi.')),
      );
      router.pop();
    } catch (error) {
      if (mounted) {
        setState(() => _busy = false);
        showMessage(context, errorMessage(error));
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final draft = _draft;
    return PopScope(
      // Kaydederken geri dönülmesin: geç gelen yanıt başka sayfayı kapatmasın.
      canPop: !_busy,
      child: Scaffold(
        appBar: AppBar(title: const Text('Profil Bilgilerim')),
        body: draft == null
            ? const SizedBox()
            : SafeArea(
                child: SingleChildScrollView(
                  keyboardDismissBehavior:
                      ScrollViewKeyboardDismissBehavior.onDrag,
                  padding: const EdgeInsets.fromLTRB(
                    AppSpacing.page,
                    0,
                    AppSpacing.page,
                    AppSpacing.xxl,
                  ),
                  child: Form(
                    key: _form,
                    autovalidateMode: _submitted
                        ? AutovalidateMode.onUserInteraction
                        : AutovalidateMode.disabled,
                    onChanged: () {
                      if (_problem != null) setState(() => _problem = null);
                    },
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        ProfileFields(draft: draft, showErrors: _submitted),
                        const SizedBox(height: AppSpacing.xl),
                        InfoBanner(
                          icon: Icons.phone_iphone,
                          text:
                              'Telefon: ${formatPhone(_account!.user.phone)}. '
                              'Numara değiştirilemez. Yeni numara için '
                              'hesabınızı silip yeniden üye olabilirsiniz; '
                              'ilanlarınız yeni hesaba geçmez.',
                        ),
                        const SizedBox(height: AppSpacing.xl),
                        if (_problem != null) FormProblem(_problem!),
                        ValueListenableBuilder(
                          valueListenable: draft.uploading,
                          builder: (context, uploading, _) => FilledButton(
                            onPressed: _busy || uploading ? null : _save,
                            child: const Text('Kaydet'),
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
              ),
      ),
    );
  }
}
