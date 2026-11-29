using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Tests;

public sealed class SearchTextTests
{
    [Theory]
    [InlineData("Café Crème", "cafe creme")]
    [InlineData("  ÉLÉGANT   Sac  ", "elegant sac")]
    [InlineData("Cœur d'Ève", "coeur d'eve")]
    [InlineData("Ça va, où ça ?", "ca va, ou ca ?")]
    [InlineData("l’iPhone", "l'iphone")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    public void Normalize_lowercases_and_removes_accents(string? input, string expected)
    {
        Assert.Equal(expected, SearchText.Normalize(input));
    }

    [Theory]
    [InlineData("noires", "noir")]    // s final puis e final
    [InlineData("noire", "noir")]
    [InlineData("noir", "noir")]
    [InlineData("chaussures", "chaussur")]
    [InlineData("sacs", "sac")]
    [InlineData("bijoux", "bijou")]
    [InlineData("nike", "nike")]      // 4 lettres : le e final est conservé
    [InlineData("air", "air")]
    [InlineData("pas", "pas")]        // 3 lettres : intact
    public void Stem_makes_plural_and_feminine_match(string word, string expected)
    {
        Assert.Equal(expected, SearchText.Stem(word));
    }

    [Fact]
    public void QueryWords_are_normalized_stemmed_and_distinct()
    {
        var words = SearchText.QueryWords("Chaussures NIKE noires, nike !");

        Assert.Equal(new[] { "chaussur", "nike", "noir" }, words);
    }

    [Fact]
    public void QueryWords_split_on_apostrophes_drop_single_letters_and_trim_dots()
    {
        // « l' » disparaît ; « iphone » est ramené à « iphon » (voir Stem), ce qui trouve toujours « iPhone ».
        Assert.Equal(new[] { "iphon", "15" }, SearchText.QueryWords("l'iPhone 15."));
    }

    [Fact]
    public void QueryWords_keep_a_lone_digit()
    {
        Assert.Equal(new[] { "taill", "5" }, SearchText.QueryWords("taille 5"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ?! ")]
    public void QueryWords_is_empty_for_an_empty_query(string? query)
    {
        Assert.Empty(SearchText.QueryWords(query));
    }

    [Fact]
    public void QueryWords_are_capped()
    {
        var words = SearchText.QueryWords("a1 b2 c3 d4 e5 f6 g7 h8 i9 j10");

        Assert.Equal(SearchText.MaxQueryWords, words.Count);
    }
}
