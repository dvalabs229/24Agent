using System.Text;
using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Application.Auth;

/// <summary>
/// Liste noire de mots de passe courants (anglais, français, Afrique de l'Ouest, marque) et leur détection.
/// Les entrées sont déjà « normalisées » : minuscules, sans accents, lettres et chiffres uniquement.
/// La comparaison, elle, est tolérante : voir <see cref="Candidates"/>.
/// </summary>
internal static class CommonPasswordList
{
    // Raw doit précéder Entries : les champs statiques sont initialisés dans l'ordre du texte.
    private static readonly string[] Raw =
    [
        "123456", "1234567", "12345678", "123456789", "1234567890", "12345", "111111", "11111111",
        "123123", "123321", "654321", "666666", "000000", "00000000", "987654321", "112233",
        "121212", "12341234", "11223344", "1q2w3e4r", "1q2w3e", "1qaz2wsx", "1qazxsw2", "1q2w3e4r5t",
        "qwerty", "qwerty123", "qwertyuiop", "qwertyui", "qwerty12", "qwerty1234", "qwertyuiop123", "azerty",
        "azertyuiop", "azerty123", "azertyui", "azerty1234", "azerty12", "qwertz", "qwertzuiop", "asdfgh",
        "asdfghjk", "asdfghjkl", "asdf1234", "zxcvbn", "zxcvbnm", "zxcvbnm123", "qazwsx", "qazwsxedc",
        "azsxdc", "1234qwer", "qwer1234", "azer1234", "azerazer", "qsdfghjk", "qsdfghjklm", "wxcvbn",
        "abcd1234", "abc12345", "abc123456", "abcdefgh", "abcdefg1", "abcdefghij", "abcdef123", "aaaaaaaa",
        "aaaaaa11", "password1234", "passwordpassword", "password", "password1", "password12", "password123", "passwort",
        "welcome", "welcome1", "welcome123", "admin", "admin1234", "admin123", "administrator", "adminadmin",
        "root", "rootroot", "toor", "login", "login123", "letmein", "letmein123", "master",
        "master123", "monkey", "dragon", "sunshine", "princess", "football", "baseball", "basketball",
        "soccer", "hockey", "shadow", "superman", "batman", "spiderman", "trustno1", "starwars",
        "michael", "jennifer", "jessica", "ashley", "charlie", "thomas", "daniel", "matthew",
        "andrew", "joshua", "george", "tigger", "robert", "access", "flower", "freedom",
        "whatever", "mustang", "secret", "summer", "winter", "spring", "autumn", "computer",
        "internet", "newyork", "samsung", "iphone", "android", "windows", "linux", "ubuntu",
        "hello", "hello123", "helloworld", "hellohello", "test", "test123", "testtest", "testing",
        "testing123", "guest", "guest123", "user", "user123", "default", "changeme", "changeit",
        "temp", "temp123", "default123", "qwerty1", "iloveyou", "iloveyou1", "iloveu", "loveyou",
        "lovely", "lover", "forever", "forever1", "angel", "angels", "beautiful", "butterfly",
        "cookie", "cookies", "chocolate", "orange", "purple", "yellow", "silver", "golden",
        "diamond", "pokemon", "naruto", "minecraft", "fortnite", "computer1", "killer", "killer123",
        "ninja", "pirate", "samurai", "warrior", "wizard", "matrix", "phoenix", "thunder",
        "lightning", "hammer", "rocket", "jackson", "london", "manchester", "chelsea", "arsenal",
        "liverpool", "barcelona", "realmadrid", "juventus", "bayern", "madrid", "motdepasse", "motdepasse1",
        "motdepasse123", "monmotdepasse", "bonjour", "bonjour1", "bonjour123", "bonsoir", "salut", "salut123",
        "salutation", "soleil", "soleil1", "chocolat", "doudou", "doudoune", "chouchou", "cheri",
        "cherie", "loulou", "mamour", "monamour", "jetaime", "jtaime", "jetaime1", "jemappelle",
        "france", "paris", "marseille", "lyon", "bordeaux", "toulouse", "nantes", "lille",
        "olympique", "parisien", "azertyazerty", "marseillais", "mademoiselle", "monsieur", "madame", "princesse",
        "chaton", "chaton1", "papillon", "etoile", "etoiles", "licorne", "dauphin", "bienvenue",
        "bienvenue1", "famille", "maman", "papa", "mamaman", "papapapa", "frere", "soeur",
        "amour", "amitie", "toujours", "maison", "argent", "travail", "bonheur", "liberte",
        "victoire", "gloire", "merci", "merci1", "secret1", "secretsecret", "hiver", "printemps",
        "automne", "vacances", "voiture", "ordinateur", "telephone", "portable", "internet1", "football1",
        "foot1234", "footballeur", "basket1", "azertyuiopqsdfghjklm", "benin", "cotonou", "portonovo", "parakou",
        "abomey", "ouidah", "bohicon", "lome", "togo", "abidjan", "cotedivoire", "senegal",
        "dakar", "mali", "bamako", "niger", "niamey", "burkina", "ouaga", "ouagadougou",
        "nigeria", "lagos", "ghana", "accra", "cameroun", "douala", "yaounde", "gabon",
        "libreville", "congo", "kinshasa", "brazzaville", "guinee", "conakry", "madagascar", "maroc",
        "casablanca", "tunisie", "algerie", "afrique", "africa", "dieu", "dieu123", "jesus",
        "jesus1", "jesus123", "jesuschrist", "jesussauve", "christ", "alleluia", "hallelujah", "amen",
        "bismillah", "allah", "allahuakbar", "mohamed", "mohammed", "muhammad", "bonheur1", "gracedieu",
        "mondieu", "dieuestgrand", "jehovah", "emmanuel", "24agent", "agent24", "dvalabs", "dvalabs24",
        "whatsapp", "facebook", "instagram", "tiktok", "youtube", "google", "gmail", "yahoo",
        "hotmail", "outlook", "linkedin", "twitter", "telegram", "boutique", "commerce", "entreprise",
        "societe", "bureau", "business", "company", "monentreprise", "entreprise1", "20202020", "20212021",
        "20222022", "20232023", "20242024", "20252025", "20262026", "azerty2024", "azerty2025", "azerty2026",
        "qwerty2024", "qwerty2025", "qwerty2026", "password2024", "password2025", "password2026", "motdepasse2024", "motdepasse2025",
        "motdepasse2026", "football123", "baseball1", "pass1234", "pass123", "passpass", "pass12345", "pa55word",
        "pa55w0rd", "secure", "secure123", "security", "private", "privacy", "qazqaz", "zaqwsx",
        "zaq12wsx", "1qaz1qaz", "1qazzaq1", "q1w2e3r4", "q1w2e3r4t5", "asdasd", "asdasd123", "asdqwe123",
        "qweasd", "qweasdzxc", "qweqwe", "qweqwe123", "poiuyt", "poiuytreza", "lkjhgf", "mnbvcx",
        "mnbvcxz", "lkjhgfdsa", "poiuytrewq", "0987654321", "1029384756", "qazwsxedcrfv", "zxcvbnm1", "passw0rd1",
        "p4ssword", "letmein1", "iloveme", "nothing", "anything", "everything", "something", "nobody",
        "everybody", "sweetheart", "honey", "honey123", "baby", "babygirl", "babyboy", "darling",
        "mylove", "mylove1", "family", "family1", "friends", "friend", "friendship", "happy",
        "happy123", "lucky", "lucky123", "money", "money123", "love123", "lovelove",
    ];

    public static readonly HashSet<string> Entries = new(Raw, StringComparer.Ordinal);

    /// <summary>
    /// Formes sous lesquelles un mot de passe est comparé à la liste, pour attraper les variantes simples
    /// (« Password1! », « P@ssw0rd », « Mot de passe 2024 ») que la règle « lettre + chiffre + symbole » laisserait passer :
    /// casse et accents ignorés, chiffres et symboles de début ou de fin retirés, substitutions courantes
    /// (@ → a, 0 → o, 3 → e, $ → s, 1 → i ou l…) et ponctuation intérieure supprimée.
    /// </summary>
    public static IEnumerable<string> Candidates(string password)
    {
        var folded = SearchText.Normalize(password);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var seed in new[] { folded, TrimNonLetters(folded) })
        {
            foreach (var form in new[] { seed, Decode(seed, 'i'), Decode(seed, 'l') })
            {
                var alphanumeric = KeepAlphanumeric(form);
                foreach (var candidate in new[] { form, TrimNonLetters(form), alphanumeric, TrimNonLetters(alphanumeric) })
                {
                    if (candidate.Length > 0 && seen.Add(candidate)) yield return candidate;
                }
            }
        }
    }

    /// <summary>Retire les caractères qui ne sont pas des lettres au début et à la fin (« password1! » → « password »).</summary>
    private static string TrimNonLetters(string value)
    {
        var start = 0;
        var end = value.Length;
        while (start < end && !char.IsLetter(value[start])) start++;
        while (end > start && !char.IsLetter(value[end - 1])) end--;
        return value[start..end];
    }

    private static string KeepAlphanumeric(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (char.IsLetterOrDigit(c)) sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Remplace les chiffres et symboles qui miment une lettre ; « 1 » devient <paramref name="one"/> (i ou l).</summary>
    private static string Decode(string value, char one)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            sb.Append(c switch
            {
                '@' or '4' => 'a',
                '3' => 'e',
                '1' => one,
                '!' => 'i',
                '0' => 'o',
                '$' or '5' => 's',
                '7' or '+' => 't',
                _ => c
            });
        }
        return sb.ToString();
    }
}
