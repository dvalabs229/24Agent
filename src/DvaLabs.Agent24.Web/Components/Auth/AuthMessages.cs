using DvaLabs.Agent24.Infrastructure.Auth;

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

    // --- Création de compte ---
    public const string RegisterTitle = "Création du compte";
    public const string RegisterPageTitle = "Créer un compte - 24Agent";
    public const string FullNameLabel = "Nom complet";
    public const string FullNamePlaceholder = "Fatou Adjovi";
    public const string CompanyNameLabel = "Nom de l'entreprise";
    public const string CompanyNamePlaceholder = "Boutique Adjovi";
    public const string RegisterSubmit = "Créer le compte";
    public const string RegisterBusy = "Création en cours…";
    public const string AlreadyHaveAccount = "Déjà un compte ?";
    public const string SignIn = "Se connecter";

    public const string FullNameRequired = "Le nom complet est obligatoire.";
    public const string CompanyNameRequired = "Le nom de l'entreprise est obligatoire.";

    // Les bornes viennent du modèle (colonnes en base) : static readonly, pas const, pour les y lire sans les recopier.
    public static readonly string FullNameInvalid = $"Le nom complet est invalide ({ApplicationUser.FullNameMaxLength} caractères maximum).";
    public static readonly string CompanyNameInvalid = $"Le nom de l'entreprise est invalide ({RegistrationService.CompanyNameMaxLength} caractères maximum).";

    public const string TermsRequired = "Vous devez accepter les conditions d'utilisation et la politique de confidentialité pour créer un compte.";
    public const string RegisterRateLimited = "Trop de tentatives. Réessayez dans quelques minutes.";

    // Case à cocher : le texte est découpé autour des deux liens (/terms et /privacy).
    public const string AcceptTermsBefore = "J'accepte les ";
    public const string TermsLinkText = "conditions d'utilisation";
    public const string AcceptTermsBetween = " et la ";
    public const string PrivacyLinkText = "politique de confidentialité";
    public const string AcceptTermsAfter = ".";

    /// <summary>Lecteurs d'écran : les liens des CGU s'ouvrent à part pour ne pas faire perdre la saisie.</summary>
    public const string OpensInNewTab = "(s'ouvre dans un nouvel onglet)";

    /// <summary>
    /// Version des CGU enregistrée avec le consentement (TermsVersion, 32 caractères maximum, sans espace).
    /// À changer à chaque modification de fond des conditions ou de la politique, et à reprendre sur les pages /terms et /privacy.
    /// </summary>
    public const string TermsVersion = "2026-12-provisoire";

    // --- Pages légales provisoires (structure définitive, contenu à compléter) ---
    public const string LegalBackToRegister = "Retour à la création du compte";
    public const string LegalVersionLabel = "Version";
    public const string LegalUpdatedLabel = "Dernière mise à jour";
    public const string LegalToComplete = "À compléter";
    public const string LegalDraftNotice = "Document provisoire : le texte définitif sera publié avant l'ouverture du service.";
    public const string LegalSectionPlaceholder = "Texte à compléter.";

    public const string TermsPageTitle = "Conditions d'utilisation - 24Agent";
    public const string TermsTitle = "Conditions d'utilisation";

    public static readonly IReadOnlyList<string> TermsSections =
    [
        "Objet et acceptation",
        "Description du service",
        "Création et activation du compte",
        "Utilisation acceptable",
        "WhatsApp : limites et risques assumés",
        "Tarifs et paiement",
        "Données personnelles",
        "Responsabilité",
        "Résiliation et suppression du compte",
        "Droit applicable et litiges",
        "Contact",
    ];

    public const string PrivacyPageTitle = "Politique de confidentialité - 24Agent";
    public const string PrivacyTitle = "Politique de confidentialité";

    public static readonly IReadOnlyList<string> PrivacySections =
    [
        "Responsable du traitement",
        "Données collectées",
        "Finalités et bases légales",
        "Durées de conservation",
        "Destinataires et sous-traitants",
        "Transferts hors de votre pays",
        "Cookies et traceurs",
        "Sécurité",
        "Vos droits",
        "Contact",
    ];
}
