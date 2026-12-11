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
