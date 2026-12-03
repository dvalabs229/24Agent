using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

/// <summary>
/// La personne cliente de l'entreprise (ADR-018), indépendamment du canal par lequel elle écrit : ses identités de canal
/// (<see cref="ChannelIdentity"/>) y sont rattachées. Les commandes et les notes s'accrochent à elle.
/// </summary>
public sealed class Customer : TenantEntity
{
    public const int DisplayNameMaxLength = 200;
    public const int PhoneMaxLength = 30;
    public const int EmailMaxLength = 254;
    public const int CityMaxLength = 100;
    public const int NoteMaxLength = 2000;

    // Bornes E.164 : un numéro international compte de 6 (au plus court en pratique) à 15 chiffres.
    private const int PhoneMinDigits = 6;
    private const int PhoneMaxDigits = 15;

    /// <summary>Nom connu du client. Facultatif : un client qui écrit sans nom d'affichage reste identifiable par son numéro.</summary>
    public string? DisplayName { get; private set; }
    public string? Phone { get; private set; }
    public string? Email { get; private set; }
    public string? City { get; private set; }
    /// <summary>Note libre du responsable (jamais lue à voix haute par l'agent sans consigne : c'est un pense-bête interne).</summary>
    public string? Note { get; private set; }
    /// <summary>Première apparition du client (premier message), en UTC.</summary>
    public DateTimeOffset FirstSeenAt { get; private set; }

    // Les paramètres portent le nom exact des propriétés : c'est ce qui permet à EF Core de construire l'entité.
    // firstSeenAt omis (valeur par défaut) = « maintenant ».
    public Customer(Guid tenantId, string? displayName = null, string? phone = null, string? email = null,
        string? city = null, string? note = null, DateTimeOffset firstSeenAt = default) : base(tenantId)
    {
        DisplayName = CleanName(displayName);
        Phone = CleanPhone(phone);
        Email = CleanEmail(email);
        City = CleanCity(city);
        Note = CleanNote(note);
        FirstSeenAt = firstSeenAt == default ? CreatedAt : firstSeenAt.ToUniversalTime();
    }

    public void Rename(string? displayName) => DisplayName = CleanName(displayName);

    /// <summary>Coordonnées : tout est validé avant d'être appliqué, une valeur invalide ne modifie rien.</summary>
    public void UpdateContactInfo(string? phone, string? email, string? city)
    {
        var cleanPhone = CleanPhone(phone);
        var cleanEmail = CleanEmail(email);
        var cleanCity = CleanCity(city);

        Phone = cleanPhone;
        Email = cleanEmail;
        City = cleanCity;
    }

    public void UpdateNote(string? note) => Note = CleanNote(note);

    private static string? CleanName(string? value) =>
        TextRules.CleanOptional(value, DisplayNameMaxLength, "Le nom");

    private static string? CleanCity(string? value) =>
        TextRules.CleanOptional(value, CityMaxLength, "La ville");

    private static string? CleanNote(string? value) =>
        TextRules.CleanOptional(value, NoteMaxLength, "La note");

    /// <summary>Numéro saisi tel quel (lisible), mais contrôlé : « + » en tête seulement, séparateurs usuels, 6 à 15 chiffres.</summary>
    private static string? CleanPhone(string? value)
    {
        var phone = TextRules.CleanOptional(value, PhoneMaxLength, "Le téléphone");
        if (phone is null) return null;
        if (!IsValidPhone(phone))
            throw new ArgumentException("Le numéro de téléphone n'est pas valide.");
        return phone;
    }

    /// <summary>Vrai si le numéro respecte les règles du champ. Permet à l'appelant de ne renseigner un numéro dérivé que s'il est acceptable.</summary>
    public static bool IsValidPhone(string? value)
    {
        var phone = value?.Trim();
        if (string.IsNullOrEmpty(phone) || phone.Length > PhoneMaxLength) return false;

        var digits = 0;
        for (var i = 0; i < phone.Length; i++)
        {
            var c = phone[i];
            if (char.IsAsciiDigit(c)) digits++;
            else if (c == '+' && i == 0) { }
            else if (c is ' ' or '-' or '.' or '(' or ')') { }
            else return false;
        }

        return digits is >= PhoneMinDigits and <= PhoneMaxDigits;
    }

    /// <summary>Contrôle volontairement simple (une seule arobase, un domaine avec un point, pas d'espace) : la vraie preuve d'une adresse est l'envoi.</summary>
    private static string? CleanEmail(string? value)
    {
        var email = TextRules.CleanOptional(value, EmailMaxLength, "L'adresse e-mail");
        if (email is null) return null;

        var at = email.IndexOf('@');
        var valid = at > 0 && at == email.LastIndexOf('@') && at < email.Length - 1 && !email.Any(char.IsWhiteSpace);
        if (valid)
        {
            var domain = email[(at + 1)..];
            valid = domain.Contains('.') && !domain.StartsWith('.') && !domain.EndsWith('.') && !domain.Contains("..", StringComparison.Ordinal);
        }

        if (!valid) throw new ArgumentException("L'adresse e-mail n'est pas valide.");
        return email;
    }
}
