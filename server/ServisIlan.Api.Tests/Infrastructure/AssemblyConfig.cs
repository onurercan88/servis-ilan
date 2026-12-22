using Xunit;

// Her test sınıfı kendi veritabanını açar (CREATE DATABASE + migration). Mantıksal işlemci sayısı kadar sınıfı aynı anda
// çalıştırmak yerel PostgreSQL kapsayıcısını bağlantı zaman aşımına sokuyordu; paralellik sınırlıdır.
[assembly: CollectionBehavior(MaxParallelThreads = 6)]

namespace ServisIlan.Api.Tests.Infrastructure;

/// <summary>
/// Süre sınırı olan işlemci ağırlıklı testler: paralel testler bittikten sonra tek başına koşar. Tek başına ~2 saniye süren
/// test (geliştirme makinesi), CI'da diğerleriyle aynı anda koşarken 11 saniye sürüp 10 saniyelik sınırı aştı.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class TimedTests
{
    public const string Name = "Süre ölçen testler";
}
