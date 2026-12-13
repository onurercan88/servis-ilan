using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Tests.Text;

/// <summary>Vakalar test/data_test.dart "Türkçe arama ve sıralama" ve lib/core/utils/turkish.dart ile eşleşir.</summary>
public class TurkishTextTests
{
    [Theory]
    [InlineData("Şişli İSTANBUL", "sisli istanbul")]
    [InlineData("ISPARTA", "isparta")]       // I -> ı -> katlanınca i
    [InlineData("Çankırı", "cankiri")]
    [InlineData("ÖĞRENCİ", "ogrenci")]
    [InlineData("Üsküdar", "uskudar")]
    [InlineData("", "")]
    public void Fold_matches_the_client_searchKey(string input, string expected) =>
        Assert.Equal(expected, TurkishText.Fold(input));

    [Fact]
    public void Lower_follows_turkish_i_rules()
    {
        Assert.Equal("istanbul", TurkishText.Lower("İSTANBUL"));
        Assert.Equal("ısparta", TurkishText.Lower("ISPARTA"));
    }

    [Fact]
    public void Compare_orders_by_the_turkish_alphabet()
    {
        Assert.True(TurkishText.Compare("Çankırı", "Denizli") < 0);
        Assert.True(TurkishText.Compare("Isparta", "İstanbul") < 0);
        Assert.True(TurkishText.Compare("Ardahan", "Çorum") < 0);
        Assert.True(TurkishText.Compare("Siirt", "Şırnak") < 0);
        Assert.Equal(0, TurkishText.Compare("Ankara", "ankara"));
        Assert.True(TurkishText.Compare("Bur", "Burdur") < 0);
    }

    [Fact]
    public void Words_splits_and_drops_blanks() =>
        Assert.Equal(["sisli", "istanbul"], TurkishText.Words("  Şişli   İSTANBUL "));

    [Theory]
    [InlineData("istanbul", "İstanbul")]
    [InlineData("ısparta", "Isparta")]
    [InlineData("ayşe", "Ayşe")]
    public void UpperFirst_follows_turkish_rules(string input, string expected) =>
        Assert.Equal(expected, TurkishText.UpperFirst(input));
}

public class NameMaskerTests
{
    [Theory]
    [InlineData("Elif Demir", "Elif D.")]
    [InlineData("Mehmet Kaya", "Mehmet K.")]
    [InlineData("  Ayşe   Fatma  Yılmaz ", "Ayşe Fatma Y.")]
    [InlineData("İlker İnce", "İlker İ.")]
    [InlineData("Ali ışık", "Ali I.")]
    [InlineData("Ahmet", "Ahmet")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Mask_matches_the_client_publicName(string? fullName, string expected) =>
        Assert.Equal(expected, NameMasker.Mask(fullName));
}
