import 'package:material_ui/material_ui.dart';

import 'app.dart';
import 'core/config/app_config.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  // API modunda oturum ağdan geri yüklenir; bu sırada ekran boş kalmasın.
  if (const AppConfig().useApi) runApp(const LoadingApp());
  runApp(await bootstrapApp());
}
