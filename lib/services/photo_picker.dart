import 'dart:typed_data';

import 'package:image_picker/image_picker.dart';

import '../core/errors/app_exception.dart';

typedef PickedPhoto = ({List<int> bytes, String name});

/// Galeriden fotoğraf seçer; yüklemeden önce küçültür ve konum (GPS) gibi
/// gömülü bilgileri siler.
class PhotoPicker {
  const PhotoPicker();

  Future<PickedPhoto?> pick() async {
    final file = await ImagePicker().pickImage(
      source: ImageSource.gallery,
      maxWidth: 512,
      maxHeight: 512,
      imageQuality: 80,
      requestFullMetadata: false,
    );
    if (file == null) return null;
    return (
      bytes: stripImageMetadata(await file.readAsBytes()),
      name: file.name,
    );
  }
}

const _jpegSignature = [0xFF, 0xD8];
const _pngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

/// "Exif\0\0"
const _exifHeader = [0x45, 0x78, 0x69, 0x66, 0x00, 0x00];

/// Görseli çizmek için gereken PNG parçaları; metin, tarih ve EXIF dışarıda.
const _pngImageChunks = {
  'IHDR',
  'PLTE',
  'IDAT',
  'IEND',
  'tRNS',
  'cHRM',
  'gAMA',
  'iCCP',
  'sBIT',
  'sRGB',
  'cICP',
  'bKGD',
  'pHYs',
  'acTL',
  'fcTL',
  'fdAT',
};

/// JPEG ve PNG dosyalarından EXIF (GPS dahil), XMP, yorum gibi üst verileri
/// siler. Görsel yeniden sıkıştırılmaz; EXIF'ten yalnızca yön bilgisi kalır,
/// böylece fotoğraf yan dönmez. Temizlenemeyen dosya yüklenmesin diye tanınmayan
/// ya da bozuk içerikte [AppException] atar.
Uint8List stripImageMetadata(Uint8List bytes) {
  if (_startsWith(bytes, _jpegSignature)) {
    final result = _stripJpeg(bytes);
    if (result != null) return result;
  } else if (_startsWith(bytes, _pngSignature)) {
    final result = _stripPng(bytes);
    if (result != null) return result;
  }
  throw const AppException(
    'Fotoğraf işlenemedi. JPEG veya PNG bir görsel seçin.',
  );
}

bool _startsWith(Uint8List bytes, List<int> prefix) {
  if (bytes.length < prefix.length) return false;
  for (var i = 0; i < prefix.length; i++) {
    if (bytes[i] != prefix[i]) return false;
  }
  return true;
}

/// Bozuk dosyada null döner.
Uint8List? _stripJpeg(Uint8List bytes) {
  final data = ByteData.sublistView(bytes);
  final out = BytesBuilder()..add(_jpegSignature);
  var i = _jpegSignature.length;
  while (i < bytes.length) {
    if (bytes[i] != 0xFF) return null;
    while (i < bytes.length && bytes[i] == 0xFF) {
      i++;
    }
    if (i == bytes.length) return null;
    final marker = bytes[i++];
    if (marker == 0xD9) {
      // Dosya sonu. Sonrasına eklenen veriler (ek görsel, video) atılır.
      out.add(const [0xFF, 0xD9]);
      break;
    }
    if (i + 2 > bytes.length) return null;
    final end = i + data.getUint16(i);
    if (end < i + 2 || end > bytes.length) return null;
    final payload = Uint8List.sublistView(bytes, i + 2, end);

    if (marker == 0xE1 && _startsWith(payload, _exifHeader)) {
      final orientation = _orientation(
        Uint8List.sublistView(payload, _exifHeader.length),
      );
      if (orientation != 1) {
        out
          ..add(const [0xFF, 0xE1, 0x00, 34])
          ..add(_exifHeader)
          ..add(_orientationTiff(orientation));
      }
    } else if (_keepJpegSegment(marker, payload)) {
      out
        ..add([0xFF, marker])
        ..add(Uint8List.sublistView(bytes, i, end));
    }
    i = end;

    if (marker == 0xDA) {
      // Sıkıştırılmış görüntü verisi: sıradaki gerçek işaretçiye kadar.
      while (i < bytes.length && !_isMarker(bytes, i)) {
        i++;
      }
      out.add(Uint8List.sublistView(bytes, end, i));
    }
  }
  return out.takeBytes();
}

/// Görüntü verisindeki `FF 00` ve yeniden başlatma işaretçileri veriye dahildir.
bool _isMarker(Uint8List bytes, int i) {
  if (bytes[i] != 0xFF || i + 1 >= bytes.length) return false;
  final next = bytes[i + 1];
  return next != 0x00 && next != 0xFF && (next < 0xD0 || next > 0xD7);
}

/// Tablolar ve kareler, JFIF, renk profili (ICC) ve Adobe renk dönüşümü kalır;
/// diğer APP ve yorum bölümleri atılır.
bool _keepJpegSegment(int marker, Uint8List payload) => switch (marker) {
  0xE0 => _startsWith(payload, 'JFIF\x00'.codeUnits),
  0xE2 => _startsWith(payload, 'ICC_PROFILE\x00'.codeUnits),
  0xEE => _startsWith(payload, 'Adobe'.codeUnits),
  _ => marker >= 0xC0 && marker < 0xE0,
};

/// Bozuk dosyada null döner.
Uint8List? _stripPng(Uint8List bytes) {
  final data = ByteData.sublistView(bytes);
  final out = BytesBuilder()..add(_pngSignature);
  var i = _pngSignature.length;
  // Her parça: uzunluk (4), ad (4), veri, CRC (4).
  while (i + 12 <= bytes.length) {
    final end = i + 12 + data.getUint32(i);
    if (end > bytes.length) return null;
    final type = String.fromCharCodes(bytes, i + 4, i + 8);

    if (type == 'eXIf') {
      final orientation = _orientation(
        Uint8List.sublistView(bytes, i + 8, end - 4),
      );
      if (orientation != 1) {
        out.add(_pngChunk(type, _orientationTiff(orientation)));
      }
    } else if (_pngImageChunks.contains(type)) {
      out.add(Uint8List.sublistView(bytes, i, end));
    }
    // IEND sonrasına eklenen veriler atılır.
    if (type == 'IEND') return out.takeBytes();
    i = end;
  }
  return null;
}

/// EXIF'in TIFF yapısındaki yön etiketi (1-8); okunamazsa 1 (düz).
int _orientation(Uint8List tiff) {
  if (tiff.length < 8) return 1;
  final endian = tiff[0] == 0x49 ? Endian.little : Endian.big;
  final data = ByteData.sublistView(tiff);
  final directory = data.getUint32(4, endian);
  if (directory + 2 > tiff.length) return 1;
  final count = data.getUint16(directory, endian);
  for (var n = 0; n < count; n++) {
    final entry = directory + 2 + n * 12;
    if (entry + 12 > tiff.length) break;
    if (data.getUint16(entry, endian) == 0x0112) {
      final value = data.getUint16(entry + 8, endian);
      return value >= 1 && value <= 8 ? value : 1;
    }
  }
  return 1;
}

/// Yalnızca yön etiketini taşıyan en küçük TIFF yapısı (26 bayt).
List<int> _orientationTiff(int orientation) => [
  0x4D, 0x4D, 0x00, 0x2A, 0x00, 0x00, 0x00, 0x08, // başlık
  0x00, 0x01, // tek etiket
  0x01, 0x12, 0x00, 0x03, 0x00, 0x00, 0x00, 0x01, // yön: tek SHORT
  0x00, orientation, 0x00, 0x00, // değeri
  0x00, 0x00, 0x00, 0x00, // başka dizin yok
];

Uint8List _pngChunk(String type, List<int> payload) {
  final chunk = Uint8List(12 + payload.length)
    ..setAll(4, type.codeUnits)
    ..setAll(8, payload);
  final crcAt = 8 + payload.length;
  ByteData.sublistView(chunk)
    ..setUint32(0, payload.length)
    ..setUint32(crcAt, _crc32(Uint8List.sublistView(chunk, 4, crcAt)));
  return chunk;
}

int _crc32(Uint8List bytes) {
  var crc = 0xFFFFFFFF;
  for (final byte in bytes) {
    crc ^= byte;
    for (var bit = 0; bit < 8; bit++) {
      crc = crc.isOdd ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
    }
  }
  return crc ^ 0xFFFFFFFF;
}
