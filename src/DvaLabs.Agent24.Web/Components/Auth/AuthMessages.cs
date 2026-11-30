namespace DvaLabs.Agent24.Web.Components.Auth;

/// <summary>
/// Textes de l'authentification, centralisés (français). Des constantes, pour pouvoir
/// s'en servir aussi dans les attributs de validation (DataAnnotations).
/// Les espaces insécables ( ) évitent les coupures de ligne avant « ? », « s » et « FCFA ».
/// </summary>
public static class AuthMessages
{
    // --- Général ---
    public const string BrandName = "24Agent";

    // --- Panneau de présentation ---
    public const string ShowcaseLabel = "Présentation de 24Agent";
    public const string ShowcaseTitleLead = "Votre entreprise répond.";
    public const string ShowcaseTitleAccent = "Même quand vous êtes indisponible.";
    public const string ShowcaseSubtitle = "Un agent qui répond, prend les commandes et encaisse par mobile money 24 h/24.";
    public const string DemoCustomerMessage = "Bonsoir, puis-je avoir des informations par rapport au sac en cuir que vous vendez ?";
    public const string DemoAgentMessage = "Bonsoir monsieur, bien sûr. Le sac en cuir est disponible en noir (4 en stock) et en marron (3 en stock), au prix de 35 000 FCFA.";
    public const string DemoAgentMeta = "Agent · 02:14 · 4 s";

    // --- Connexion ---
    public const string LoginTitle = "Connexion";
    public const string LoginPageTitle = "Connexion - 24Agent";
    public const string EmailLabel = "Adresse e-mail";
    public const string PasswordLabel = "Mot de passe";
    public const string LoginSubmit = "Se connecter";
    public const string NoAccountYet = "Pas encore de compte ?";
    public const string CreateAccount = "Créer un compte";
    public const string EmailPlaceholder = "vous@entreprise.com";
    public const string PasswordShow = "Afficher le mot de passe";
    public const string PasswordHide = "Masquer le mot de passe";
    public const string LoginBusy = "Connexion en cours…";

    public const string EmailRequired = "L'adresse e-mail est obligatoire.";
    public const string EmailInvalid = "Adresse e-mail invalide.";
    public const string PasswordRequired = "Le mot de passe est obligatoire.";
    public const string LoginInvalidCredentials = "E-mail ou mot de passe incorrect.";
    public const string LoginLockedOut = "Compte temporairement verrouillé. Réessayez dans quelques minutes.";
}
