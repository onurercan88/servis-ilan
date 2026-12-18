using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

namespace ServisIlan.Api.Infrastructure.Errors;

/// <summary>
/// Model doğrulama hatasını <c>400 { code: "validation_error", message }</c> yapar.
/// İlk hatanın mesajı döner; JSON okuma hatalarında (sayı verilmiş enum, bozuk tarih...) çerçevenin
/// İngilizce metni yerine Türkçe, alan adı içeren genel bir mesaj verilir.
/// </summary>
public static class ValidationResponses
{
    /// <summary>Gövde okunamadığında ya da çözülemediğinde dönen genel Türkçe mesajlar (ara katmanlar da kullanır).</summary>
    public const string InvalidInput = "Gönderilen bilgiler geçersiz.";
    public const string UnreadableBody = "İstek gövdesi okunamadı. Gönderilen bilgileri kontrol edin.";
    public const string InvalidCharacters = "Gönderilen bilgilerde geçersiz karakter var.";

    public static IActionResult Create(ActionContext context)
    {
        var message = FirstMessage(context.ModelState);
        return new ObjectResult(new ApiError(ErrorCodes.ValidationError, message)) { StatusCode = StatusCodes.Status400BadRequest };
    }

    public static string FirstMessage(ModelStateDictionary modelState)
    {
        // Gövde okunamazsa MVC iki hata ekler: asıl neden ("$.role" anahtarı, JSON yolu) ve ikincil
        // "'input' alanı zorunludur". Sıralama garanti değildir; kök nedeni (JSON yolu) önce al.
        var entries = modelState.Where(e => e.Value is { Errors.Count: > 0 }).ToList();
        var chosen = entries.FirstOrDefault(e => IsBodyReadError(e.Key, e.Value!.Errors[0]));
        if (chosen.Value is null)
        {
            chosen = entries.FirstOrDefault();
        }

        if (chosen.Value is null)
        {
            return InvalidInput;
        }

        var error = chosen.Value.Errors[0];
        var field = FieldName(chosen.Key, error.Exception);
        var text = error.ErrorMessage;
        var usable = !string.IsNullOrWhiteSpace(text) && !LooksLikeFrameworkEnglish(text);

        if (IsBodyReadError(chosen.Key, error))
        {
            if (string.IsNullOrEmpty(field))
            {
                return UnreadableBody;
            }

            // Özel dönüştürücülerimizin Türkçe ayrıntısı korunur; çerçevenin İngilizce metni atılır.
            return usable ? $"'{field}' alanı geçersiz. {text}" : $"'{field}' alanı geçersiz.";
        }

        if (!usable)
        {
            return string.IsNullOrEmpty(field) ? InvalidInput : $"'{field}' alanı geçersiz.";
        }

        return text;
    }

    // JSON gövde okuma hatası: anahtar JSON yoludur ("$", "$.role", "$.types[1]") ya da istisna okuma hatasıdır.
    private static bool IsBodyReadError(string key, ModelError error) =>
        key == "$" || key.StartsWith("$.", StringComparison.Ordinal) || key.StartsWith("$[", StringComparison.Ordinal) ||
        Unwrap(error.Exception) is JsonException or FormatException or InvalidCastException;

    // MVC, JSON okuma hatasını InputFormatterException içine sarabilir; asıl istisna InnerException'dadır.
    private static Exception? Unwrap(Exception? exception) =>
        exception is Microsoft.AspNetCore.Mvc.Formatters.InputFormatterException { InnerException: { } inner } ? inner : exception;

    // Çerçevenin çevrilmemiş varsayılan metinleri ("The X field is required.", "A non-empty request body...").
    private static bool LooksLikeFrameworkEnglish(string text) =>
        text.StartsWith("The ", StringComparison.Ordinal) ||
        text.StartsWith("A non-empty", StringComparison.Ordinal) ||
        text.StartsWith("The input", StringComparison.Ordinal) ||
        text.Contains("could not be converted", StringComparison.Ordinal) ||
        text.Contains("is not valid", StringComparison.Ordinal);

    private static string FieldName(string key, Exception? exception)
    {
        var path = key;
        if (string.IsNullOrEmpty(path) || path == "$")
        {
            path = (Unwrap(exception) as JsonException)?.Path ?? string.Empty;
        }

        path = path.TrimStart('$', '.');
        if (path.Length == 0)
        {
            return string.Empty;
        }

        // Özellik adı PascalCase gelirse JSON'daki camelCase karşılığını göster.
        var segments = path.Split('.', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Length > 0 && char.IsUpper(s[0]) ? JsonNamingPolicy.CamelCase.ConvertName(s) : s);
        return string.Join('.', segments);
    }

    /// <summary>MVC'nin bağlama (binding) hata metinlerini Türkçeleştirir.</summary>
    public static void LocalizeBindingMessages(DefaultModelBindingMessageProvider provider)
    {
        provider.SetMissingBindRequiredValueAccessor(field => $"'{field}' alanı zorunludur.");
        provider.SetMissingKeyOrValueAccessor(() => "Bir değer gerekli.");
        provider.SetMissingRequestBodyRequiredValueAccessor(() => "İstek gövdesi boş olamaz.");
        provider.SetValueMustNotBeNullAccessor(field => $"'{field}' alanı zorunludur.");
        provider.SetAttemptedValueIsInvalidAccessor((_, field) => $"'{field}' alanı geçersiz.");
        provider.SetNonPropertyAttemptedValueIsInvalidAccessor(_ => "Gönderilen değer geçersiz.");
        provider.SetUnknownValueIsInvalidAccessor(field => $"'{field}' alanı geçersiz.");
        provider.SetNonPropertyUnknownValueIsInvalidAccessor(() => "Gönderilen değer geçersiz.");
        provider.SetValueIsInvalidAccessor(_ => "Gönderilen değer geçersiz.");
        provider.SetValueMustBeANumberAccessor(field => $"'{field}' alanı sayı olmalıdır.");
        provider.SetNonPropertyValueMustBeANumberAccessor(() => "Değer sayı olmalıdır.");
    }
}

/// <summary>
/// DataAnnotations özniteliklerinin <c>ErrorMessage</c> değeri yazılmamışsa Türkçe varsayılan atar
/// ("'phone' alanı zorunludur."). DTO'larda yine de alana özgü Türkçe mesaj yazmak daha iyidir.
/// </summary>
public sealed class TurkishValidationMetadataProvider : IValidationMetadataProvider
{
    public void CreateValidationMetadata(ValidationMetadataProviderContext context)
    {
        var name = context.Key.Name;
        if (string.IsNullOrEmpty(name))
        {
            return;
        }

        var field = JsonNamingPolicy.CamelCase.ConvertName(name);
        foreach (var metadata in context.ValidationMetadata.ValidatorMetadata)
        {
            if (metadata is not ValidationAttribute { ErrorMessage: null, ErrorMessageResourceName: null, ErrorMessageResourceType: null } attribute)
            {
                continue;
            }

            attribute.ErrorMessage = attribute switch
            {
                RequiredAttribute => $"'{field}' alanı zorunludur.",
                StringLengthAttribute { MinimumLength: > 0 } => $"'{field}' alanı {{2}} ile {{1}} karakter arasında olmalıdır.",
                StringLengthAttribute => $"'{field}' alanı en fazla {{1}} karakter olabilir.",
                MaxLengthAttribute => $"'{field}' alanı en fazla {{1}} uzunlukta olabilir.",
                MinLengthAttribute => $"'{field}' alanı en az {{1}} uzunlukta olmalıdır.",
                RangeAttribute => $"'{field}' alanı {{1}} ile {{2}} arasında olmalıdır.",
                RegularExpressionAttribute => $"'{field}' alanı geçersiz biçimde.",
                _ => $"'{field}' alanı geçersiz.",
            };
        }
    }
}
