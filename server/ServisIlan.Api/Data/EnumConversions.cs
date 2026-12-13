using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using ServisIlan.Api.Infrastructure.Json;

namespace ServisIlan.Api.Data;

/// <summary>Enum'u veritabanında tel adıyla (camelCase metin) saklar; SQL ile JSON aynı adları görür.</summary>
public sealed class EnumStringConverter<T>() : ValueConverter<T, string>(
    v => EnumNames<T>.ToName(v),
    s => EnumNames<T>.Parse(s)) where T : struct, Enum;

public static class EnumColumnExtensions
{
    /// <summary>Enum dizisini text[] olarak (camelCase adlarla) saklar; dizi karşılaştırması içeriğe bakar.</summary>
    public static PropertyBuilder<T[]> HasEnumArrayConversion<T>(this PropertyBuilder<T[]> builder) where T : struct, Enum
    {
        var converter = new ValueConverter<T[], string[]>(
            v => v.Select(EnumNames<T>.ToName).ToArray(),
            s => s.Select(EnumNames<T>.Parse).ToArray());
        var comparer = new ValueComparer<T[]>(
            (a, b) => a != null && b != null && a.SequenceEqual(b),
            v => v.Aggregate(0, (hash, item) => HashCode.Combine(hash, item)),
            v => v.ToArray());
        builder.HasConversion(converter, comparer);
        builder.HasColumnType("text[]");
        return builder;
    }

    /// <summary>string[] için içerik karşılaştırması (değişiklik izleme dizinin içini görsün).</summary>
    public static PropertyBuilder<string[]> HasStringArray(this PropertyBuilder<string[]> builder)
    {
        builder.HasColumnType("text[]");
        builder.Metadata.SetValueComparer(new ValueComparer<string[]>(
            (a, b) => a != null && b != null && a.SequenceEqual(b),
            v => v.Aggregate(0, (hash, item) => HashCode.Combine(hash, item)),
            v => v.ToArray()));
        return builder;
    }
}
