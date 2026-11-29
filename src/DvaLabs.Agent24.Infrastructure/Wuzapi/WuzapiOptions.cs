namespace DvaLabs.Agent24.Infrastructure.Wuzapi;

public sealed class WuzapiOptions
{
    public const string SectionName = "Wuzapi";

    /// <summary>Adresse de Wuzapi vue depuis l'application (sans chemin).</summary>
    public string BaseUrl { get; set; } = "http://localhost:8081";

    /// <summary>WUZAPI_ADMIN_TOKEN. Secret : variables d'environnement / user-secrets, jamais dans le dépôt.</summary>
    public string AdminToken { get; set; } = string.Empty;

    /// <summary>
    /// Secret maître (32 caractères minimum). Le token et la clé HMAC de chaque instance Wuzapi en sont dérivés :
    /// rien n'est stocké en base. Le changer oblige à recréer les instances.
    /// </summary>
    public string InstanceSecret { get; set; } = string.Empty;

    /// <summary>Adresse de l'application vue DEPUIS Wuzapi (ex. http://host.docker.internal:5080 en dev).</summary>
    public string WebhookBaseUrl { get; set; } = string.Empty;

    /// <summary>Plafond d'envois par canal et par minute (anti-bannissement).</summary>
    public int MaxSendsPerMinute { get; set; } = 20;

    /// <summary>Délai de « frappe » avant envoi : base + par caractère, plafonné. Mettre 0 pour désactiver.</summary>
    public int TypingDelayBaseMs { get; set; } = 800;
    public int TypingDelayPerCharMs { get; set; } = 25;
    public int TypingDelayMaxMs { get; set; } = 4000;
}
