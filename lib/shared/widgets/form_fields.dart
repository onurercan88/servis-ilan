import 'package:cupertino_ui/cupertino_ui.dart'
    show CupertinoDatePicker, CupertinoDatePickerMode;
import 'package:material_ui/material_ui.dart';

import '../../core/data/turkey_locations.dart';
import '../../core/theme/app_theme.dart';
import '../../core/utils/formatters.dart';
import '../../core/utils/turkish.dart';
import 'common.dart';

/// Form bölüm başlığı.
class FieldLabel extends StatelessWidget {
  const FieldLabel(this.text, {super.key});

  final String text;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.only(top: AppSpacing.xl, bottom: AppSpacing.sm),
    child: Text(text, style: Theme.of(context).textTheme.titleSmall),
  );
}

/// Çip dizilerinde satır arası boşluk. ChoiceChip/FilterChip'in dokunma alanı
/// 48 px, görünen hap ise ~36 px'tir; normal yazıda satırlar zaten dikeyde
/// ~12 px aralıkla durur ve ek boşluk grubu dağınık gösterir. Yazı büyüyünce
/// (≈×1,3 ve üstü) hap dokunma alanını aşar, satırlar birbirine yapışır; bu
/// durumda yatay aralık (8) kadar boşluk verilir.
double chipRunSpacing(BuildContext context) =>
    MediaQuery.textScalerOf(context).scale(14) > 14 * 1.3 ? AppSpacing.sm : 0;

class SingleChips<T> extends StatelessWidget {
  const SingleChips({
    super.key,
    required this.values,
    required this.labelOf,
    required this.selected,
    required this.onChanged,
    this.allowClear = false,
    this.scrollPadding,
  });

  final List<T> values;
  final String Function(T) labelOf;
  final T? selected;
  final ValueChanged<T?> onChanged;
  final bool allowClear;

  /// Verilirse çipler alt alta sarılmak yerine TEK satırda yatay kayar; dolgu
  /// kaydırma alanının içine uygulanır (çipler ekran kenarına kadar kayar). Üstte
  /// sabit duran süzgeç çipleri çok satıra sarılıp listeyi aşağı itmesin diye.
  final EdgeInsetsGeometry? scrollPadding;

  @override
  Widget build(BuildContext context) {
    final chips = [
      for (final value in values)
        ChoiceChip(
          label: Text(labelOf(value)),
          selected: value == selected,
          onSelected: (isSelected) {
            if (isSelected) {
              onChanged(value);
            } else if (allowClear) {
              onChanged(null);
            }
          },
        ),
    ];
    final padding = scrollPadding;
    if (padding != null) {
      return SingleChildScrollView(
        scrollDirection: Axis.horizontal,
        padding: padding,
        child: Row(spacing: AppSpacing.sm, children: chips),
      );
    }
    return Wrap(
      spacing: AppSpacing.sm,
      runSpacing: chipRunSpacing(context),
      children: chips,
    );
  }
}

class MultiChips<T> extends StatelessWidget {
  const MultiChips({
    super.key,
    required this.values,
    required this.labelOf,
    required this.selected,
    required this.onChanged,
  });

  final List<T> values;
  final String Function(T) labelOf;
  final Set<T> selected;
  final ValueChanged<Set<T>> onChanged;

  @override
  Widget build(BuildContext context) => Wrap(
    spacing: AppSpacing.sm,
    runSpacing: chipRunSpacing(context),
    children: [
      for (final value in values)
        FilterChip(
          label: Text(labelOf(value)),
          selected: selected.contains(value),
          onSelected: (isSelected) => onChanged(
            isSelected
                ? {...selected, value}
                : selected.where((v) => v != value).toSet(),
          ),
        ),
    ],
  );
}

/// Dokununca seçim açan alan. [errorText] form doğrulamasında kullanılır.
class PickerField extends StatelessWidget {
  const PickerField({
    super.key,
    required this.label,
    required this.value,
    required this.onTap,
    this.icon = Icons.expand_more,
    this.errorText,
  });

  final String label;
  final String? value;
  final VoidCallback? onTap;
  final IconData icon;
  final String? errorText;

  @override
  Widget build(BuildContext context) => Semantics(
    button: true,
    child: InkWell(
      onTap: onTap,
      borderRadius: AppRadius.inputBorder,
      child: InputDecorator(
        isEmpty: value == null,
        decoration: InputDecoration(
          labelText: label,
          errorText: errorText,
          enabled: onTap != null,
          suffixIcon: Icon(icon),
        ),
        child: value == null ? null : Text(value!),
      ),
    ),
  );
}

/// Aranabilir liste. Tekli seçimde dokunulan öğeyi, çoklu seçimde "Tamam"
/// ile seçilen kümeyi döner. Vazgeçilirse null.
Future<Set<String>?> showSelectionSheet(
  BuildContext context, {
  required String title,
  required List<String> items,
  Set<String> selected = const {},
  bool multiple = false,
}) => showModalBottomSheet<Set<String>>(
  context: context,
  isScrollControlled: true,
  useSafeArea: true,
  useRootNavigator: true,
  builder: (context) => _SelectionSheet(
    title: title,
    items: items,
    selected: selected,
    multiple: multiple,
  ),
);

class _SelectionSheet extends StatefulWidget {
  const _SelectionSheet({
    required this.title,
    required this.items,
    required this.selected,
    required this.multiple,
  });

  final String title;
  final List<String> items;
  final Set<String> selected;
  final bool multiple;

  @override
  State<_SelectionSheet> createState() => _SelectionSheetState();
}

class _SelectionSheetState extends State<_SelectionSheet> {
  late final Set<String> _selected = {...widget.selected};
  var _query = '';

  @override
  Widget build(BuildContext context) {
    final key = searchKey(_query);
    final items = widget.items
        .where((item) => searchKey(item).contains(key))
        .toList();
    final keyboard = MediaQuery.viewInsetsOf(context).bottom;
    // Başlık ve düğmeler ile en az bir satırın sığacağı yükseklik.
    final minHeight = 120 + MediaQuery.textScalerOf(context).scale(120);

    return Padding(
      padding: EdgeInsets.only(bottom: keyboard),
      child: LayoutBuilder(
        builder: (context, constraints) {
          // Yer dardsa başlık gizlenir. Klavye de açıksa yalnızca arama ve
          // liste kalır. Klavye kapalıyken düğmeler hep durur: onlarsız çoklu
          // seçim onaylanamaz.
          final compact = constraints.maxHeight < minHeight;
          return FractionallySizedBox(
            heightFactor: compact ? 1 : 0.85,
            child: Column(
              children: [
                Padding(
                  padding: const EdgeInsets.fromLTRB(
                    AppSpacing.page,
                    0,
                    AppSpacing.page,
                    AppSpacing.sm,
                  ),
                  child: Column(
                    children: [
                      if (!compact) ...[
                        Text(
                          widget.title,
                          style: Theme.of(context).textTheme.titleMedium,
                        ),
                        const SizedBox(height: AppSpacing.md),
                      ],
                      TextField(
                        decoration: const InputDecoration(
                          hintText: 'Ara',
                          prefixIcon: Icon(Icons.search),
                        ),
                        onChanged: (value) => setState(() => _query = value),
                      ),
                    ],
                  ),
                ),
                Expanded(
                  child: ListView.builder(
                    // Seçili satırın yumuşak zemini ekran kenarına yapışmasın.
                    padding: const EdgeInsets.symmetric(
                      horizontal: AppSpacing.sm,
                    ),
                    keyboardDismissBehavior:
                        ScrollViewKeyboardDismissBehavior.onDrag,
                    itemCount: items.length,
                    itemBuilder: (context, index) {
                      final item = items[index];
                      if (!widget.multiple) {
                        final isSelected = widget.selected.contains(item);
                        return ListTile(
                          title: Text(item),
                          // Seçili öğe tema renkleriyle yumuşakça vurgulanır.
                          selected: isSelected,
                          trailing: isSelected ? const Icon(Icons.check) : null,
                          onTap: () => Navigator.pop(context, {item}),
                        );
                      }
                      return CheckboxListTile.adaptive(
                        side: checkboxSide(context),
                        title: Text(item),
                        value: _selected.contains(item),
                        onChanged: (checked) => setState(
                          () => checked == true
                              ? _selected.add(item)
                              : _selected.remove(item),
                        ),
                      );
                    },
                  ),
                ),
                if (widget.multiple && !(compact && keyboard > 0))
                  SafeArea(
                    top: false,
                    child: Padding(
                      padding: const EdgeInsets.fromLTRB(
                        AppSpacing.page,
                        AppSpacing.sm,
                        AppSpacing.page,
                        AppSpacing.lg,
                      ),
                      child: Row(
                        children: [
                          TextButton(
                            onPressed: () => setState(_selected.clear),
                            child: const Text('Temizle'),
                          ),
                          const SizedBox(width: AppSpacing.md),
                          Expanded(
                            child: FilledButton(
                              onPressed: () =>
                                  Navigator.pop(context, _selected),
                              // Çok büyük yazıda etiket satırlara bölünmez,
                              // sığacağı kadar küçülür.
                              child: ButtonLabel(
                                _selected.isEmpty
                                    ? 'Tamam'
                                    : 'Tamam (${_selected.length})',
                              ),
                            ),
                          ),
                        ],
                      ),
                    ),
                  ),
              ],
            ),
          );
        },
      ),
    );
  }
}

final List<String> sortedProvinces = [...provincesByPlate]
  ..sort(compareTurkish);

class ProvinceField extends StatelessWidget {
  const ProvinceField({
    super.key,
    required this.value,
    required this.onChanged,
    this.label = 'İl',
    this.errorText,
  });

  final String? value;
  final ValueChanged<String> onChanged;
  final String label;
  final String? errorText;

  @override
  Widget build(BuildContext context) => PickerField(
    label: label,
    value: value,
    errorText: errorText,
    onTap: () async {
      final result = await showSelectionSheet(
        context,
        title: label,
        items: sortedProvinces,
        selected: {?value},
      );
      if (result != null && result.isNotEmpty) onChanged(result.first);
    },
  );
}

class DistrictField extends StatelessWidget {
  const DistrictField({
    super.key,
    required this.province,
    required this.value,
    required this.onChanged,
    this.errorText,
  });

  final String? province;
  final String? value;
  final ValueChanged<String> onChanged;
  final String? errorText;

  @override
  Widget build(BuildContext context) => PickerField(
    label: 'İlçe',
    value: value,
    errorText: errorText,
    onTap: province == null
        ? null
        : () async {
            final result = await showSelectionSheet(
              context,
              title: '$province ilçeleri',
              items: districtsOf(province),
              selected: {?value},
            );
            if (result != null && result.isNotEmpty) onChanged(result.first);
          },
  );
}

/// Birden fazla ilçe seçimi.
class DistrictsField extends StatelessWidget {
  const DistrictsField({
    super.key,
    required this.province,
    required this.selected,
    required this.onChanged,
    this.label = 'İlçeler',
    this.errorText,
  });

  final String? province;
  final List<String> selected;
  final ValueChanged<List<String>> onChanged;
  final String label;
  final String? errorText;

  @override
  Widget build(BuildContext context) => PickerField(
    label: label,
    value: selected.isEmpty ? null : selected.join(', '),
    errorText: errorText,
    onTap: province == null
        ? null
        : () async {
            final result = await showSelectionSheet(
              context,
              title: '$province ilçeleri',
              items: districtsOf(province),
              selected: selected.toSet(),
              multiple: true,
            );
            if (result == null) return;
            onChanged(districtsOf(province).where(result.contains).toList());
          },
  );
}

/// iOS'ta tekerlek seçici için alt sayfa.
Future<DateTime?> _showWheel(
  BuildContext context, {
  required CupertinoDatePickerMode mode,
  required DateTime initial,
  DateTime? minimum,
  DateTime? maximum,
}) {
  var selected = initial;
  return showModalBottomSheet<DateTime>(
    context: context,
    // Yatay telefonda varsayılan yükseklik sınırı "Tamam"ı ekran dışında bırakır.
    isScrollControlled: true,
    useSafeArea: true,
    useRootNavigator: true,
    builder: (context) => SafeArea(
      child: SingleChildScrollView(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            SizedBox(
              height: 220,
              child: CupertinoDatePicker(
                mode: mode,
                use24hFormat: true,
                initialDateTime: initial,
                minimumDate: minimum,
                maximumDate: maximum,
                onDateTimeChanged: (value) => selected = value,
              ),
            ),
            Padding(
              padding: const EdgeInsets.fromLTRB(
                AppSpacing.page,
                AppSpacing.sm,
                AppSpacing.page,
                AppSpacing.lg,
              ),
              child: SizedBox(
                width: double.infinity,
                child: FilledButton(
                  onPressed: () => Navigator.pop(context, selected),
                  child: const Text('Tamam'),
                ),
              ),
            ),
          ],
        ),
      ),
    ),
  );
}

bool _isApple(BuildContext context) {
  final platform = Theme.of(context).platform;
  return platform == TargetPlatform.iOS || platform == TargetPlatform.macOS;
}

class TimeField extends StatelessWidget {
  const TimeField({
    super.key,
    required this.label,
    required this.minutes,
    required this.onChanged,
  });

  final String label;
  final int minutes;
  final ValueChanged<int> onChanged;

  Future<void> _pick(BuildContext context) async {
    if (_isApple(context)) {
      final result = await _showWheel(
        context,
        mode: CupertinoDatePickerMode.time,
        initial: DateTime(2000, 1, 1, minutes ~/ 60, minutes % 60),
      );
      if (result != null) onChanged(result.hour * 60 + result.minute);
      return;
    }
    final result = await showTimePicker(
      context: context,
      initialTime: TimeOfDay(hour: minutes ~/ 60, minute: minutes % 60),
      builder: (context, child) => MediaQuery(
        data: MediaQuery.of(context).copyWith(alwaysUse24HourFormat: true),
        child: child!,
      ),
    );
    if (result != null) onChanged(result.hour * 60 + result.minute);
  }

  @override
  Widget build(BuildContext context) => PickerField(
    label: label,
    value: formatMinutes(minutes),
    icon: Icons.schedule,
    onTap: () => _pick(context),
  );
}

class DateField extends StatelessWidget {
  const DateField({
    super.key,
    required this.label,
    required this.value,
    required this.first,
    required this.onChanged,
  });

  final String label;
  final DateTime? value;
  final DateTime first;

  /// Tarih kaldırılınca null alır.
  final ValueChanged<DateTime?> onChanged;

  Future<void> _pick(BuildContext context) async {
    final start = DateTime(first.year, first.month, first.day);
    final last = start.add(const Duration(days: 365));
    final current = value;
    final initial = current == null || current.isBefore(start)
        ? start
        : current;
    final result = _isApple(context)
        ? await _showWheel(
            context,
            mode: CupertinoDatePickerMode.date,
            initial: initial,
            minimum: start,
            maximum: last,
          )
        : await showDatePicker(
            context: context,
            initialDate: initial,
            firstDate: start,
            lastDate: last,
          );
    if (result != null) onChanged(result);
  }

  @override
  Widget build(BuildContext context) => Column(
    crossAxisAlignment: CrossAxisAlignment.stretch,
    children: [
      PickerField(
        label: label,
        value: value == null ? null : formatDate(value!),
        icon: Icons.calendar_today_outlined,
        onTap: () => _pick(context),
      ),
      if (value != null)
        Align(
          alignment: AlignmentDirectional.centerStart,
          child: TextButton(
            onPressed: () => onChanged(null),
            child: const Text('Tarihi kaldır'),
          ),
        ),
    ],
  );
}
