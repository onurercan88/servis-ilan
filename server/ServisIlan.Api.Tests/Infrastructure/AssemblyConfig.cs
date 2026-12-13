using Xunit;

// Her test sınıfı kendi veritabanını açar (CREATE DATABASE + migration). Mantıksal işlemci sayısı kadar sınıfı aynı anda
// çalıştırmak yerel PostgreSQL kapsayıcısını bağlantı zaman aşımına sokuyordu; paralellik sınırlıdır.
[assembly: CollectionBehavior(MaxParallelThreads = 6)]
