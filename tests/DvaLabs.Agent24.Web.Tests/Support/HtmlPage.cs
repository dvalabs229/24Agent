using System.Net;
using System.Text.RegularExpressions;

namespace DvaLabs.Agent24.Web.Tests.Support;

/// <summary>
/// Lecture minimale du HTML rendu par Blazor (SSR) : texte visible et formulaires. Volontairement sans bibliothèque :
/// les pages d'authentification sont statiques et leur balisage est maîtrisé ; on n'extrait que ce dont les scénarios ont besoin.
/// </summary>
public sealed class HtmlPage
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant;

    private static readonly Regex FormRegex = new(@"<form\b(?<attrs>[^>]*)>(?<body>.*?)</form>", Options);
    private static readonly Regex InputRegex = new(@"<input\b(?<attrs>[^>]*?)/?>", Options);
    private static readonly Regex AttributeRegex = new(
        @"(?<name>[^\s=/>""']+)(?:\s*=\s*(?:""(?<v1>[^""]*)""|'(?<v2>[^']*)'|(?<v3>[^\s""'>]+)))?", Options);
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.CultureInvariant);

    private HtmlPage(string html, string text, IReadOnlyList<HtmlForm> forms)
    {
        Html = html;
        Text = text;
        Forms = forms;
    }

    public string Html { get; }

    /// <summary>Texte visible : balises retirées, entités décodées (Razor écrit « é » en &amp;#xE9;), espaces réduits à un seul.</summary>
    public string Text { get; }

    public IReadOnlyList<HtmlForm> Forms { get; }

    /// <summary>Jeton anti-contrefaçon du premier formulaire qui en porte un, ou null.</summary>
    public string? AntiforgeryToken => Forms.Select(f => f.AntiforgeryToken).FirstOrDefault(t => t is not null);

    public static HtmlPage Parse(string html)
    {
        ArgumentNullException.ThrowIfNull(html);

        // Commentaires et scripts retirés d'abord : un « <form> » cité dans un script ne doit pas ouvrir un formulaire.
        var markup = StripNonContent(html);

        var forms = new List<HtmlForm>();
        foreach (Match form in FormRegex.Matches(markup))
        {
            var attributes = ParseAttributes(form.Groups["attrs"].Value);
            var fields = new List<KeyValuePair<string, string>>();

            foreach (Match input in InputRegex.Matches(form.Groups["body"].Value))
            {
                var field = ParseInput(ParseAttributes(input.Groups["attrs"].Value));
                if (field is { } value)
                    fields.Add(value);
            }

            forms.Add(new HtmlForm(attributes.GetValueOrDefault("method"), attributes.GetValueOrDefault("action"), fields));
        }

        return new HtmlPage(html, ExtractText(html), forms);
    }

    /// <summary>Le formulaire dont le champ caché « _handler » porte ce nom (FormName / @formname de Blazor).</summary>
    public HtmlForm Form(string handler)
    {
        var form = Forms.FirstOrDefault(f => f.Handler == handler);
        if (form is null)
        {
            var found = string.Join(", ", Forms.Select(f => f.Handler ?? "(sans _handler)"));
            throw new InvalidOperationException($"Aucun formulaire « {handler} » dans la page. Formulaires trouvés : [{found}].");
        }

        return form;
    }

    public bool ContainsText(string expected) => Text.Contains(Normalize(expected), StringComparison.Ordinal);

    public static string Normalize(string text) => Whitespace.Replace(text, " ").Trim();

    private static string ExtractText(string html)
    {
        var text = StripNonContent(html);
        // Balises de bloc : une coupure. Balises en ligne (strong, span, a…) : retirées sans espace, pour que
        // « <strong>awa@x.test</strong>. » reste « awa@x.test. » comme dans le message source.
        text = Regex.Replace(
            text,
            @"</?(?:p|div|h[1-6]|li|ul|ol|br|button|label|form|section|header|footer|main|nav|table|tr|td|title)\b[^>]*>",
            " ",
            Options);
        text = Regex.Replace(text, @"<[^>]+>", "", Options);
        return Normalize(WebUtility.HtmlDecode(text));
    }

    private static string StripNonContent(string html)
    {
        var text = Regex.Replace(html, @"<!--.*?-->", " ", Options);
        return Regex.Replace(text, @"<(script|style)\b.*?</\1>", " ", Options);
    }

    private static Dictionary<string, string> ParseAttributes(string attributes)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in AttributeRegex.Matches(attributes))
        {
            var value = match.Groups["v1"].Success ? match.Groups["v1"].Value
                : match.Groups["v2"].Success ? match.Groups["v2"].Value
                : match.Groups["v3"].Success ? match.Groups["v3"].Value
                : "";
            result[match.Groups["name"].Value] = WebUtility.HtmlDecode(value);
        }

        return result;
    }

    /// <summary>Ce qu'un navigateur enverrait pour ce champ (null : rien).</summary>
    private static KeyValuePair<string, string>? ParseInput(Dictionary<string, string> attributes)
    {
        if (!attributes.TryGetValue("name", out var name) || name.Length == 0 || attributes.ContainsKey("disabled"))
            return null;

        var type = attributes.GetValueOrDefault("type", "text").ToLowerInvariant();
        switch (type)
        {
            case "submit" or "button" or "image" or "reset" or "file":
                return null;
            case "checkbox" or "radio":
                // Une case non cochée n'envoie rien ; cochée sans valeur, le navigateur envoie « on ».
                return attributes.ContainsKey("checked")
                    ? new KeyValuePair<string, string>(name, attributes.GetValueOrDefault("value", "on"))
                    : null;
            default:
                return new KeyValuePair<string, string>(name, attributes.GetValueOrDefault("value", ""));
        }
    }
}

/// <summary>Un formulaire HTML tel que le navigateur l'enverrait : champs cachés (dont _handler et jeton) et saisies.</summary>
public sealed class HtmlForm
{
    public const string HandlerField = "_handler";
    public const string AntiforgeryField = "__RequestVerificationToken";

    private readonly List<KeyValuePair<string, string>> _fields;

    internal HtmlForm(string? method, string? action, List<KeyValuePair<string, string>> fields)
    {
        Method = method;
        Action = action;
        _fields = fields;
    }

    public string? Method { get; }

    /// <summary>Attribut action s'il existe ; sinon le formulaire repart vers l'adresse de la page (comme le navigateur).</summary>
    public string? Action { get; }

    public IReadOnlyList<KeyValuePair<string, string>> Fields => _fields;

    public string? Handler => Get(HandlerField);

    public string? AntiforgeryToken => Get(AntiforgeryField);

    /// <summary>Valeur d'un champ désigné par son nom exact, ou null.</summary>
    public string? Get(string name) => _fields.FirstOrDefault(f => f.Key == name).Value;

    /// <summary>
    /// Renseigne un champ existant. Le nom peut être le nom complet (« Input.Email ») ou son dernier segment (« Email ») :
    /// le préfixe dépend de la propriété du composant, pas du scénario. Un champ introuvable ou ambigu est une erreur
    /// (sinon une faute de frappe enverrait silencieusement un formulaire vide).
    /// </summary>
    public HtmlForm Set(string name, string value)
    {
        var matches = Enumerable.Range(0, _fields.Count)
            .Where(i => _fields[i].Key == name || _fields[i].Key.EndsWith("." + name, StringComparison.Ordinal))
            .ToList();

        if (matches.Count == 0)
            throw new InvalidOperationException($"Champ « {name} » introuvable. Champs du formulaire : [{string.Join(", ", _fields.Select(f => f.Key))}].");
        if (matches.Count > 1)
            throw new InvalidOperationException($"Champ « {name} » ambigu : [{string.Join(", ", matches.Select(i => _fields[i].Key))}].");

        _fields[matches[0]] = new KeyValuePair<string, string>(_fields[matches[0]].Key, value);
        return this;
    }

    /// <summary>Coche une case (nom exact) : ajoutée à l'envoi avec la valeur « true », comme le fait le navigateur.</summary>
    public HtmlForm Check(string name, string value = "true")
    {
        _fields.RemoveAll(f => f.Key == name);
        _fields.Add(new KeyValuePair<string, string>(name, value));
        return this;
    }

    public FormUrlEncodedContent ToContent() => new(_fields);
}
