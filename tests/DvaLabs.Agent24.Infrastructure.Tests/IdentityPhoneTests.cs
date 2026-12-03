using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Infrastructure.Inbox;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public class IdentityPhoneTests
{
    [Theory]
    [InlineData("22961000000@s.whatsapp.net", "+22961000000")]
    [InlineData("33612345678@s.whatsapp.net", "+33612345678")]
    [InlineData("22961000000:12@s.whatsapp.net", "+22961000000")]   // appareil secondaire
    [InlineData("123456@s.whatsapp.net", "+123456")]                // borne basse : 6 chiffres
    [InlineData("123456789012345@s.whatsapp.net", "+123456789012345")] // borne haute : 15 chiffres
    public void A_whatsapp_user_id_gives_an_international_number(string externalId, string expected)
    {
        Assert.Equal(expected, IdentityPhone.FromExternalId(ChannelKind.WhatsApp, externalId));
    }

    [Theory]
    [InlineData("12345@s.whatsapp.net")]              // trop court
    [InlineData("1234567890123456@s.whatsapp.net")]   // 16 chiffres
    [InlineData("2296100000a@s.whatsapp.net")]        // lettre
    [InlineData("abc@s.whatsapp.net")]
    [InlineData("@s.whatsapp.net")]                   // partie utilisateur vide
    [InlineData(":12@s.whatsapp.net")]
    [InlineData("123456789@lid")]                     // identifiant masqué : pas de numéro
    [InlineData("12036304@g.us")]                     // groupe
    [InlineData("22961000000")]                       // pas un JID
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void An_id_without_a_usable_number_gives_nothing(string? externalId)
    {
        Assert.Null(IdentityPhone.FromExternalId(ChannelKind.WhatsApp, externalId));
    }

    [Theory]
    [InlineData(ChannelKind.Telegram, "22961000000")]
    [InlineData(ChannelKind.Messenger, "22961000000@s.whatsapp.net")]
    [InlineData(ChannelKind.Instagram, "22961000000")]
    [InlineData(ChannelKind.Email, "awa@example.com")]
    public void Other_channels_do_not_provide_a_number(ChannelKind kind, string externalId)
    {
        Assert.Null(IdentityPhone.FromExternalId(kind, externalId));
    }
}
