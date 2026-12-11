import 'dart:convert';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../services/key_value_store.dart';
import 'core_providers.dart';
import 'session_provider.dart';

class AppSettings {
  const AppSettings({
    this.themeMode = ThemeMode.system,
    this.city,
    this.notifyNewListings = true,
    this.notifyExpiry = true,
    this.notifyContact = true,
  });

  static const storageKey = 'settings_v1';

  final ThemeMode themeMode;

  /// Ana sayfada seçilen şehir; null ise hesabın ili.
  final String? city;
  final bool notifyNewListings;
  final bool notifyExpiry;
  final bool notifyContact;

  static Future<AppSettings> load(KeyValueStore store) async {
    final saved = await store.read(storageKey);
    if (saved == null) return const AppSettings();
    final json = jsonDecode(saved) as Map<String, dynamic>;
    return AppSettings(
      themeMode: ThemeMode.values.byName(
        json['themeMode'] as String? ?? 'system',
      ),
      city: json['city'] as String?,
      notifyNewListings: json['notifyNewListings'] as bool? ?? true,
      notifyExpiry: json['notifyExpiry'] as bool? ?? true,
      notifyContact: json['notifyContact'] as bool? ?? true,
    );
  }

  AppSettings copyWith({
    ThemeMode? themeMode,
    String? city,
    bool? notifyNewListings,
    bool? notifyExpiry,
    bool? notifyContact,
  }) => AppSettings(
    themeMode: themeMode ?? this.themeMode,
    city: city ?? this.city,
    notifyNewListings: notifyNewListings ?? this.notifyNewListings,
    notifyExpiry: notifyExpiry ?? this.notifyExpiry,
    notifyContact: notifyContact ?? this.notifyContact,
  );

  /// [copyWith] null atayamadığı için ayrı: şehir seçimini kaldırır.
  AppSettings withoutCity() => AppSettings(
    themeMode: themeMode,
    notifyNewListings: notifyNewListings,
    notifyExpiry: notifyExpiry,
    notifyContact: notifyContact,
  );

  Map<String, dynamic> toJson() => {
    'themeMode': themeMode.name,
    'city': city,
    'notifyNewListings': notifyNewListings,
    'notifyExpiry': notifyExpiry,
    'notifyContact': notifyContact,
  };
}

final initialSettingsProvider = Provider<AppSettings>(
  (ref) => const AppSettings(),
);

class SettingsController extends Notifier<AppSettings> {
  @override
  AppSettings build() => ref.read(initialSettingsProvider);

  Future<void> update(AppSettings settings) async {
    state = settings;
    await ref
        .read(keyValueStoreProvider)
        .write(AppSettings.storageKey, jsonEncode(settings.toJson()));
  }

  Future<void> clearCity() async {
    if (state.city != null) await update(state.withoutCity());
  }
}

final settingsProvider = NotifierProvider<SettingsController, AppSettings>(
  SettingsController.new,
);

final selectedCityProvider = Provider<String>(
  (ref) =>
      ref.watch(settingsProvider).city ??
      ref.watch(accountProvider)?.user.province ??
      'İstanbul',
);
