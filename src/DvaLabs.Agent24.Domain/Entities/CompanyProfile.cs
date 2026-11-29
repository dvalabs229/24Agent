using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

/// <summary>
/// Les paramètres de l'entreprise : une seule ligne par tenant, créée à la première sauvegarde (sans ligne, la lecture
/// renvoie les valeurs par défaut). Deuxième source de vérité de l'agent après le catalogue (ADR-012) : chaque
/// information n'existe qu'ici, il n'y a pas de copie « fiche ».
/// Les champs lus à chaque réponse (présentation, ton, règles) ont des limites courtes : ils coûtent des tokens à chaque message.
/// Les messages d'erreur sont destinés à l'écran : ils sont en français et sans nom de paramètre.
/// </summary>
public sealed class CompanyProfile : TenantEntity
{
    public const string DefaultCurrency = "XOF";
    public const int DisplayNameMaxLength = 200;
    public const int AboutMaxLength = 600;
    public const int ToneMaxLength = 400;
    public const int NeverPromiseMaxLength = 1000;
    public const int DeliveryMaxLength = 1500;
    public const int PaymentMaxLength = 1500;
    public const int PoliciesMaxLength = 3000;
    public const int TimeZoneIdMaxLength = 64;

    /// <summary>Nom affiché aux clients (peut différer du nom du compte).</summary>
    public string? DisplayName { get; private set; }
    /// <summary>Qui est l'entreprise, en quelques phrases.</summary>
    public string? About { get; private set; }
    /// <summary>Comment l'agent s'exprime (« chaleureux, vouvoiement, phrases courtes »).</summary>
    public string? Tone { get; private set; }
    /// <summary>Ce que l'agent ne doit jamais promettre (« jamais de remise », « jamais de délai précis »).</summary>
    public string? NeverPromise { get; private set; }
    public string? Delivery { get; private set; }
    public string? Payment { get; private set; }
    public string? Policies { get; private set; }

    /// <summary>Devise par défaut des nouveaux articles du catalogue (code ISO 4217 en majuscules).</summary>
    public string Currency { get; private set; } = DefaultCurrency;
    /// <summary>Identifiant IANA d'un fuseau de <see cref="CompanyTimeZones"/>.</summary>
    public string TimeZoneId { get; private set; } = CompanyTimeZones.Default;

    public CompanyProfile(Guid tenantId) : base(tenantId)
    {
    }

    public void UpdateGeneral(string? displayName, string? about, string currency, string timeZoneId)
    {
        // Tout est validé avant de modifier quoi que ce soit : un échec ne laisse jamais le profil à moitié changé.
        var cleanName = TextRules.CleanOptional(displayName, DisplayNameMaxLength, "Le nom affiché");
        var cleanAbout = TextRules.CleanOptional(about, AboutMaxLength, "La présentation");

        var cleanCurrency = (currency ?? string.Empty).Trim().ToUpperInvariant();
        if (cleanCurrency.Length != 3 || !cleanCurrency.All(c => c is >= 'A' and <= 'Z'))
            throw new ArgumentException("La devise doit comporter 3 lettres (ex. XOF).");

        if (!CompanyTimeZones.IsSupported(timeZoneId))
            throw new ArgumentException("Ce fuseau horaire n'est pas proposé.");

        DisplayName = cleanName;
        About = cleanAbout;
        Currency = cleanCurrency;
        TimeZoneId = timeZoneId;
    }

    public void UpdateToneAndRules(string? tone, string? neverPromise)
    {
        var cleanTone = TextRules.CleanOptional(tone, ToneMaxLength, "Le ton");
        var cleanRules = TextRules.CleanOptional(neverPromise, NeverPromiseMaxLength, "Les règles");

        Tone = cleanTone;
        NeverPromise = cleanRules;
    }

    public void UpdateDelivery(string? text) =>
        Delivery = TextRules.CleanOptional(text, DeliveryMaxLength, "Les informations de livraison");

    public void UpdatePayment(string? text) =>
        Payment = TextRules.CleanOptional(text, PaymentMaxLength, "Les informations de paiement");

    public void UpdatePolicies(string? text) =>
        Policies = TextRules.CleanOptional(text, PoliciesMaxLength, "Les politiques");
}
