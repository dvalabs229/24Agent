using DvaLabs.Agent24.Application.Auth;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Infrastructure.Auth;
using DvaLabs.Agent24.Infrastructure.Options;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public class CodeHasherTests
{
    private const string Pepper = "test-pepper-0123456789-abcdefghijklmnopqrstuvwxyz";
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static CodeHasher Create(string pepper = Pepper) =>
        new(MsOptions.Create(new AuthOptions { CodePepper = pepper }));

    [Fact]
    public void Generated_codes_have_six_digits_and_zeros_are_kept()
    {
        var seen = new HashSet<string>();
        for (var i = 0; i < 500; i++)
        {
            var code = CodeHasher.GenerateCode();
            Assert.Equal(ActivationCodePolicy.CodeLength, code.Length);
            Assert.All(code, c => Assert.InRange(c, '0', '9'));
            seen.Add(code);
        }

        // 500 tirages dans un million : pas une constante (un doublon est possible, mais pas 500 identiques).
        Assert.True(seen.Count > 400);
    }

    [Fact]
    public void Hash_is_64_lowercase_hex_characters_and_deterministic()
    {
        var hasher = Create();

        var h1 = hasher.Hash(AuthCodePurpose.Activation, UserA, "123456");
        var h2 = hasher.Hash(AuthCodePurpose.Activation, UserA, "123456");

        Assert.Equal(h1, h2);
        Assert.Equal(64, h1.Length);
        Assert.Matches("^[0-9a-f]{64}$", h1);
        Assert.DoesNotContain("123456", h1);
    }

    [Fact]
    public void Hash_depends_on_code_user_purpose_and_pepper()
    {
        var hasher = Create();
        var baseline = hasher.Hash(AuthCodePurpose.Activation, UserA, "123456");

        Assert.NotEqual(baseline, hasher.Hash(AuthCodePurpose.Activation, UserA, "123457"));
        Assert.NotEqual(baseline, hasher.Hash(AuthCodePurpose.Activation, UserB, "123456"));
        Assert.NotEqual(baseline, hasher.Hash((AuthCodePurpose)2, UserA, "123456"));
        Assert.NotEqual(baseline, Create(Pepper + "x").Hash(AuthCodePurpose.Activation, UserA, "123456"));
    }

    [Fact]
    public void Verify_accepts_the_right_code_only_for_the_right_user_and_purpose()
    {
        var hasher = Create();
        var stored = hasher.Hash(AuthCodePurpose.Activation, UserA, "123456");

        Assert.True(hasher.Verify(AuthCodePurpose.Activation, UserA, "123456", stored));
        Assert.False(hasher.Verify(AuthCodePurpose.Activation, UserA, "654321", stored));
        Assert.False(hasher.Verify(AuthCodePurpose.Activation, UserB, "123456", stored));
        Assert.False(hasher.Verify((AuthCodePurpose)2, UserA, "123456", stored));
    }

    [Fact]
    public void Verify_is_false_with_another_pepper()
    {
        var stored = Create().Hash(AuthCodePurpose.Activation, UserA, "123456");

        Assert.False(Create(Pepper + "x").Verify(AuthCodePurpose.Activation, UserA, "123456", stored));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000")]
    public void Verify_is_false_for_a_malformed_or_foreign_stored_hash(string stored)
    {
        Assert.False(Create().Verify(AuthCodePurpose.Activation, UserA, "123456", stored));
    }

    [Fact]
    public void Verify_is_false_for_a_stored_hash_with_different_letter_case()
    {
        var hasher = Create();
        var stored = hasher.Hash(AuthCodePurpose.Activation, UserA, "123456");

        Assert.False(hasher.Verify(AuthCodePurpose.Activation, UserA, "123456", stored.ToUpperInvariant()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("0123456789012345678901234567890")] // 31 caractères
    public void The_constructor_refuses_a_missing_or_short_pepper(string? pepper)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Create(pepper!));

        Assert.Contains("Auth:CodePepper", ex.Message);
        if (!string.IsNullOrEmpty(pepper))
            Assert.DoesNotContain(pepper, ex.Message); // jamais la valeur du secret
    }

    [Fact]
    public void The_constructor_accepts_a_pepper_of_exactly_32_characters()
    {
        var hasher = Create(new string('p', 32));

        Assert.Equal(64, hasher.Hash(AuthCodePurpose.Activation, UserA, "123456").Length);
    }

    [Theory]
    [InlineData("123456", "123456")]
    [InlineData("  123456  ", "123456")]
    [InlineData("123 456", "123456")]
    [InlineData("123\u00A0456", "123456")]
    [InlineData("000123", "000123")]
    public void TryNormalize_accepts_six_digits_ignoring_spaces(string input, string expected)
    {
        Assert.True(CodeHasher.TryNormalize(input, out var code));
        Assert.Equal(expected, code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12345a")]
    [InlineData("12-456")]
    [InlineData("١٢٣٤٥٦")] // chiffres arabo-indiens : seuls les chiffres ASCII comptent
    public void TryNormalize_refuses_everything_else(string? input)
    {
        Assert.False(CodeHasher.TryNormalize(input, out var code));
        Assert.Equal(string.Empty, code);
    }
}
