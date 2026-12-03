using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Domain.Tests;

public class CustomerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();

    [Fact]
    public void A_customer_can_be_created_with_nothing_but_a_tenant()
    {
        var c = new Customer(TenantId);

        Assert.Null(c.DisplayName);
        Assert.Null(c.Phone);
        Assert.Null(c.Email);
        Assert.Null(c.City);
        Assert.Null(c.Note);
        Assert.Equal(c.CreatedAt, c.FirstSeenAt);
    }

    [Fact]
    public void Fields_are_trimmed_and_kept()
    {
        var seen = new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.FromHours(1));

        var c = new Customer(TenantId, "  Awa Koné ", " +229 61 00 00 00 ", " awa@example.com ", " Cotonou ", " Préfère WhatsApp ", seen);

        Assert.Equal("Awa Koné", c.DisplayName);
        Assert.Equal("+229 61 00 00 00", c.Phone);
        Assert.Equal("awa@example.com", c.Email);
        Assert.Equal("Cotonou", c.City);
        Assert.Equal("Préfère WhatsApp", c.Note);
        Assert.Equal(seen.ToUniversalTime(), c.FirstSeenAt);
        Assert.Equal(TimeSpan.Zero, c.FirstSeenAt.Offset);
    }

    [Fact]
    public void Blank_optional_fields_become_null()
    {
        var c = new Customer(TenantId, "  ", "", " ", "  ", "");

        Assert.Null(c.DisplayName);
        Assert.Null(c.Phone);
        Assert.Null(c.Email);
        Assert.Null(c.City);
        Assert.Null(c.Note);
    }

    [Fact]
    public void A_tenant_is_required()
    {
        Assert.Throws<ArgumentException>(() => new Customer(Guid.Empty));
    }

    [Fact]
    public void Rename_updates_and_clears_the_name()
    {
        var c = new Customer(TenantId, "Awa");

        c.Rename(" Awa K. ");
        Assert.Equal("Awa K.", c.DisplayName);

        c.Rename(null);
        Assert.Null(c.DisplayName);
    }

    [Fact]
    public void Rename_rejects_a_name_that_is_too_long_and_keeps_the_old_one()
    {
        var c = new Customer(TenantId, "Awa");

        Assert.Throws<ArgumentException>(() => c.Rename(new string('a', Customer.DisplayNameMaxLength + 1)));

        Assert.Equal("Awa", c.DisplayName);
    }

    [Fact]
    public void UpdateContactInfo_replaces_phone_email_and_city()
    {
        var c = new Customer(TenantId, "Awa", "+22961000000", "a@b.fr", "Cotonou");

        c.UpdateContactInfo("+22962000000", "awa@example.com", "Porto-Novo");

        Assert.Equal("+22962000000", c.Phone);
        Assert.Equal("awa@example.com", c.Email);
        Assert.Equal("Porto-Novo", c.City);
    }

    [Fact]
    public void UpdateContactInfo_with_an_invalid_value_changes_nothing()
    {
        var c = new Customer(TenantId, "Awa", "+22961000000", "a@b.fr", "Cotonou");

        Assert.Throws<ArgumentException>(() => c.UpdateContactInfo("+22962000000", "pas-un-email", "Porto-Novo"));

        Assert.Equal("+22961000000", c.Phone);
        Assert.Equal("a@b.fr", c.Email);
        Assert.Equal("Cotonou", c.City);
    }

    [Theory]
    [InlineData("+22961000000")]
    [InlineData("0612345678")]
    [InlineData("+33 6 12 34 56 78")]
    [InlineData("(229) 61-00.00.00")]
    [InlineData("123456")]
    [InlineData("+123456789012345")]
    public void Valid_phone_numbers_are_accepted(string phone)
    {
        Assert.Equal(phone, new Customer(TenantId, phone: phone).Phone);
        Assert.True(Customer.IsValidPhone(phone));
    }

    [Theory]
    [InlineData("12345")]               // trop court
    [InlineData("+1234567890123456")]   // 16 chiffres
    [InlineData("abc123456")]           // lettres
    [InlineData("229+61000000")]        // « + » ailleurs qu'en tête
    [InlineData("61000000#12")]         // caractère interdit
    public void Invalid_phone_numbers_are_rejected(string phone)
    {
        Assert.Throws<ArgumentException>(() => new Customer(TenantId, phone: phone));
        Assert.False(Customer.IsValidPhone(phone));
    }

    [Fact]
    public void A_phone_that_is_too_long_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => new Customer(TenantId, phone: "+" + new string('1', Customer.PhoneMaxLength)));
    }

    [Theory]
    [InlineData("awa@example.com")]
    [InlineData("awa.k+promo@mail.example.co")]
    public void Valid_emails_are_accepted(string email)
    {
        Assert.Equal(email, new Customer(TenantId, email: email).Email);
    }

    [Theory]
    [InlineData("awa")]
    [InlineData("@example.com")]
    [InlineData("awa@")]
    [InlineData("awa@example")]
    [InlineData("awa@@example.com")]
    [InlineData("awa@example..com")]
    [InlineData("awa@.example.com")]
    [InlineData("awa@example.com.")]
    [InlineData("a wa@example.com")]
    public void Invalid_emails_are_rejected(string email)
    {
        Assert.Throws<ArgumentException>(() => new Customer(TenantId, email: email));
    }

    [Fact]
    public void Fields_over_their_limit_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => new Customer(TenantId, displayName: new string('a', Customer.DisplayNameMaxLength + 1)));
        Assert.Throws<ArgumentException>(() => new Customer(TenantId, city: new string('a', Customer.CityMaxLength + 1)));
        Assert.Throws<ArgumentException>(() => new Customer(TenantId, note: new string('a', Customer.NoteMaxLength + 1)));
        Assert.Throws<ArgumentException>(() => new Customer(TenantId, email: new string('a', Customer.EmailMaxLength) + "@x.fr"));
    }

    [Fact]
    public void Fields_at_their_limit_are_accepted()
    {
        var c = new Customer(TenantId, new string('a', Customer.DisplayNameMaxLength), city: new string('b', Customer.CityMaxLength),
            note: new string('c', Customer.NoteMaxLength));

        Assert.Equal(Customer.DisplayNameMaxLength, c.DisplayName!.Length);
        Assert.Equal(Customer.NoteMaxLength, c.Note!.Length);
    }

    [Fact]
    public void UpdateNote_sets_trims_and_clears_the_note()
    {
        var c = new Customer(TenantId);

        c.UpdateNote("  Livrer après 18 h ");
        Assert.Equal("Livrer après 18 h", c.Note);

        c.UpdateNote("  ");
        Assert.Null(c.Note);
    }

    [Fact]
    public void UpdateNote_rejects_a_note_that_is_too_long_and_keeps_the_old_one()
    {
        var c = new Customer(TenantId, note: "ancienne");

        Assert.Throws<ArgumentException>(() => c.UpdateNote(new string('a', Customer.NoteMaxLength + 1)));

        Assert.Equal("ancienne", c.Note);
    }
}
