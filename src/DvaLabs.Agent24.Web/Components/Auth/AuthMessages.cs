using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Auth;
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
    public const string PasswordToggle = "Afficher le mot de passe";
    public const string LoginBusy = "Connexion en cours…";

    public const string EmailRequired = "L’adresse e-mail est obligatoire.";
    public const string EmailInvalid = "Adresse e-mail invalide.";
    public const string PasswordRequired = "Le mot de passe est obligatoire.";
    public const string LoginInvalidCredentials = "E-mail ou mot de passe incorrect.";
    public const string LoginLockedOut = "Compte temporairement verrouillé. Réessayez dans quelques minutes.";

    // --- Création de compte ---
    public const string RegisterTitle = "Création du compte";
    public const string RegisterPageTitle = "Créer un compte - 24Agent";
    public const string FullNameLabel = "Nom complet";
    public const string FullNamePlaceholder = "Fatou Adjovi";
    public const string CompanyNameLabel = "Nom de l’entreprise";
    public const string CompanyNamePlaceholder = "Boutique Adjovi";
    public const string RegisterSubmit = "Créer le compte";
    public const string RegisterBusy = "Création en cours…";
    public const string AlreadyHaveAccount = "Déjà un compte ?";
    public const string SignIn = "Se connecter";

    /// <summary>Même texte que celui du service (RegistrationResult.Errors) : une seule rédaction.</summary>
    public const string EmailAlreadyUsed = RegistrationResult.EmailAlreadyUsedMessage;

    public const string FullNameRequired = "Le nom complet est obligatoire.";
    public const string CompanyNameRequired = "Le nom de l’entreprise est obligatoire.";

    // Les bornes viennent du modèle (colonnes en base) : static readonly, pas const, pour les y lire sans les recopier.
    public static readonly string FullNameInvalid = $"Le nom complet est invalide ({ApplicationUser.FullNameMaxLength} caractères maximum).";
    public static readonly string CompanyNameInvalid = $"Le nom de l’entreprise est invalide ({RegistrationService.CompanyNameMaxLength} caractères maximum).";

    public const string TermsRequired = "Vous devez accepter les conditions d’utilisation et la politique de confidentialité pour créer un compte.";
    public const string RegisterRateLimited = "Trop de tentatives. Réessayez dans quelques minutes.";

    // Case à cocher : le texte est découpé autour des deux liens (/terms et /privacy).
    public const string AcceptTermsBefore = "J’accepte les ";
    public const string TermsLinkText = "conditions d’utilisation";
    public const string AcceptTermsBetween = " et la ";
    public const string PrivacyLinkText = "politique de confidentialité";
    public const string AcceptTermsAfter = ".";

    /// <summary>Lecteurs d'écran : les liens des CGU s'ouvrent à part pour ne pas faire perdre la saisie.</summary>
    public const string OpensInNewTab = "(s’ouvre dans un nouvel onglet)";

    /// <summary>
    /// Version des CGU enregistrée avec le consentement (TermsVersion, 32 caractères maximum, sans espace).
    /// À changer à chaque modification de fond des conditions ou de la politique, et à reprendre sur les pages /terms et /privacy.
    /// </summary>
    public const string TermsVersion = "2026-12-provisoire";

    // --- Activation du compte ---
    public const string ActivatePageTitle = "Activer votre compte - 24Agent";
    public const string ActivateTitle = "Activer votre compte";

    // Phrase d'introduction coupée autour de l'adresse (affichée en gras) ; la longueur du code vient de la règle, pas d'un « 6 » recopié.
    public const string ActivateIntroBefore = "Nous avons envoyé à ";
    public static readonly string ActivateIntroAfter = $" un code à {ActivationCodePolicy.CodeLength} chiffres. Saisissez-le pour activer votre compte.";

    public static readonly string CodeLabel = $"Code d’activation à {ActivationCodePolicy.CodeLength} chiffres";
    public const string ActivateSubmit = "Activer";
    public const string ActivateBusy = "Activation en cours…";
    public const string ResendCode = "Renvoyer le code";
    public const string ChangeEmail = "Modifier l’e-mail";
    public const string BackToRegister = "Retour à la création du compte";

    // « Renvoyer le code » entre guillemets, espaces insécables : le nom du bouton ne se coupe pas en fin de ligne.
    private const string ResendCodeQuoted = "«\u00A0Renvoyer le code\u00A0»";

    public static readonly string CodeMalformed = $"Saisissez les {ActivationCodePolicy.CodeLength} chiffres du code reçu par e-mail.";
    public const string CodeExpired = "Ce code a expiré. Demandez-en un nouveau avec " + ResendCodeQuoted + ".";
    public const string CodeBlocked = "Trop d’essais incorrects : ce code n’est plus valable. Demandez-en un nouveau avec " + ResendCodeQuoted + ".";

    /// <summary>Code faux : dit combien d'essais restent (le service bloque le code au cinquième échec).</summary>
    public static string CodeWrong(int? attemptsRemaining) => attemptsRemaining switch
    {
        null or <= 0 => "Code incorrect.",
        1 => "Code incorrect. Il vous reste 1 essai.",
        var remaining => $"Code incorrect. Il vous reste {remaining} essais.",
    };

    public static string ActivateRateLimited(TimeSpan wait) =>
        $"Trop de tentatives. Réessayez dans {ActivationCountdown.Describe(wait)}.";

    public static string ResendSent(string email) =>
        $"Un nouveau code a été envoyé à {email}. Le précédent n’est plus valable.";

    public static string ResendTooSoon(TimeSpan wait) =>
        $"Un code vient d’être envoyé. Vous pourrez en demander un nouveau dans {ActivationCountdown.Describe(wait)}.";

    public static string ResendRateLimited(TimeSpan wait) =>
        $"Trop de demandes de code. Réessayez dans {ActivationCountdown.Describe(wait)}.";

    // « Modifier l'e-mail » : écran à part (aucune maquette : même gabarit que l'activation).
    public const string ChangeEmailPageTitle = "Modifier l’adresse e-mail - 24Agent";
    public const string ChangeEmailTitle = "Modifier l’adresse e-mail";
    public const string ChangeEmailIntro = "Saisissez la bonne adresse : nous y enverrons un nouveau code. Le code précédent ne sera plus valable.";
    public const string NewEmailLabel = "Nouvelle adresse e-mail";
    public const string ChangeEmailSubmit = "Envoyer un nouveau code";
    public const string ChangeEmailBusy = "Envoi en cours…";
    public const string BackToActivation = "Retour à l’activation";
    public const string ChangeEmailSame = "Cette adresse est déjà celle de votre compte.";

    public static string EmailChanged(string email) =>
        $"Adresse modifiée. Un nouveau code a été envoyé à {email} ; le précédent n’est plus valable.";

    public static string ChangeEmailRateLimited(TimeSpan wait) =>
        $"Trop de demandes. Réessayez dans {ActivationCountdown.Describe(wait)}.";

    // --- Mot de passe oublié (A4.2a) : demande du lien, puis « E-mail envoyé » ---
    // Aucun texte ne dit si un compte existe : la réponse est la même pour toute adresse (ADR-015).
    public const string ForgotPasswordLink = "Mot de passe oublié\u00A0?";
    public const string ForgotPageTitle = "Mot de passe oublié - 24Agent";
    public const string ForgotTitle = "Mot de passe oublié\u00A0?";
    public const string ForgotIntro = "Saisissez l’adresse e-mail associée à votre compte. Nous vous enverrons un lien de réinitialisation.";
    public const string ForgotSubmit = "Envoyer le lien";
    public const string ForgotBusy = "Envoi en cours…";
    public const string BackToLogin = "Retour à la connexion";

    public static string ForgotRateLimited(TimeSpan wait) =>
        $"Trop de demandes. Réessayez dans {ActivationCountdown.Describe(wait)}.";

    public const string SentPageTitle = "E-mail envoyé - 24Agent";
    public const string SentTitle = "E-mail envoyé";

    // Phrase coupée autour de l'adresse (affichée en gras) ; la durée vient de la règle, pas d'un « 30 » recopié.
    public const string SentIntroBefore = "Si un compte est associé à ";
    public static readonly string SentIntroAfter = $", vous recevrez un e-mail de réinitialisation. Le lien est valable {PasswordResetPolicy.ValidityMinutes} minutes.";

    public const string ResendEmail = "Renvoyer l’e-mail";

    public static string ResetResendSent(string email) =>
        $"Si un compte est associé à {email}, un nouvel e-mail vient d’être envoyé.";

    public static string ResetResendTooSoon(TimeSpan wait) =>
        $"Une demande vient d’être prise en compte. Vous pourrez renvoyer l’e-mail dans {ActivationCountdown.Describe(wait)}.";

    public static string ResetResendRateLimited(TimeSpan wait) =>
        $"Trop de demandes. Réessayez dans {ActivationCountdown.Describe(wait)}.";

    // --- Nouveau mot de passe, « Lien expiré », « Mot de passe modifié » (A4.2b) ---
    public const string ResetPageTitle = "Nouveau mot de passe - 24Agent";
    public const string ResetTitle = "Nouveau mot de passe";

    // Phrase coupée autour de l'adresse du compte (affichée en gras).
    public const string ResetIntroBefore = "Choisissez un nouveau mot de passe pour ";
    public const string ResetIntroAfter = ".";

    public const string ResetPasswordLabel = "Nouveau mot de passe";
    public const string ResetConfirmLabel = "Confirmer le mot de passe";
    public const string ResetSubmit = "Réinitialiser le mot de passe";
    public const string ResetBusy = "Réinitialisation en cours…";
    public const string PasswordConfirmationRequired = "Confirmez le nouveau mot de passe.";
    public const string PasswordsDoNotMatch = "Les deux mots de passe ne sont pas identiques.";

    public const string ResetExpiredPageTitle = "Lien expiré - 24Agent";
    public const string ResetExpiredTitle = "Lien expiré";
    public const string ResetExpiredText = "Ce lien de réinitialisation a expiré ou a déjà été utilisé.";
    public const string ResetRequestNewLink = "Demander un nouveau lien";

    public const string ResetDonePageTitle = "Mot de passe modifié - 24Agent";
    public const string ResetDoneTitle = "Mot de passe modifié";
    public const string ResetDoneText = "Votre mot de passe a été réinitialisé. Vous pouvez maintenant vous connecter.";

    // --- Pages légales provisoires (structure définitive, contenu à compléter) ---
    public const string LegalBackToRegister = "Retour à la création du compte";
    public const string LegalVersionLabel = "Version";
    public const string LegalUpdatedLabel = "Dernière mise à jour";
    public const string LegalToComplete = "À compléter";
    public const string LegalDraftNotice = "Document provisoire : le texte définitif sera publié avant l’ouverture du service.";
    public const string LegalSectionPlaceholder = "Texte à compléter.";

    public const string TermsPageTitle = "Conditions d’utilisation - 24Agent";
    public const string TermsTitle = "Conditions d’utilisation";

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
