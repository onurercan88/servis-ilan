import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/utils/validators.dart';

class PhoneField extends StatelessWidget {
  const PhoneField({super.key, required this.controller, this.onSubmitted});

  final TextEditingController controller;
  final VoidCallback? onSubmitted;

  @override
  Widget build(BuildContext context) => TextFormField(
    controller: controller,
    keyboardType: TextInputType.phone,
    autofillHints: const [AutofillHints.telephoneNumberNational],
    inputFormatters: [
      FilteringTextInputFormatter.allow(RegExp(r'[\d +]')),
      LengthLimitingTextInputFormatter(17),
      const PhoneDigitLimiter(),
    ],
    decoration: const InputDecoration(
      labelText: 'Cep telefonu',
      hintText: '5XX XXX XX XX',
      prefixIcon: Icon(Icons.phone_iphone),
    ),
    validator: validatePhone,
    onFieldSubmitted: (_) => onSubmitted?.call(),
  );
}

/// Numara tamamlanınca fazladan haneyi yazdırmaz: 5 ile başlayan 10, 0 ile
/// başlayan 11, +90 ile başlayan 12 hanedir.
///
/// Yapıştırılan uzun metin kırpılmaz: son haneleri sessizce atmak başka birinin
/// numarasını bırakabilir. Olduğu gibi kalır, hatayı [validatePhone] gösterir.
class PhoneDigitLimiter extends TextInputFormatter {
  const PhoneDigitLimiter();

  @override
  TextEditingValue formatEditUpdate(
    TextEditingValue oldValue,
    TextEditingValue newValue,
  ) {
    final digits = _digits(newValue.text);
    final limit = digits.startsWith('9')
        ? 12
        : digits.startsWith('0')
        ? 11
        : 10;
    final typedOne = digits.length == _digits(oldValue.text).length + 1;
    return typedOne && digits.length > limit ? oldValue : newValue;
  }

  static String _digits(String text) => text.replaceAll(RegExp(r'\D'), '');
}
