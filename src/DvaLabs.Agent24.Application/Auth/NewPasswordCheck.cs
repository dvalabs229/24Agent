namespace DvaLabs.Agent24.Application.Auth;

/// <summary>
/// Contrôle de la saisie « nouveau mot de passe + confirmation » de l'écran de réinitialisation (A4.2b). Fonction pure, sans texte
/// d'interface : l'écran associe chaque indicateur à son message (AuthMessages) ; les règles de mot de passe viennent de
/// <see cref="PasswordRules"/> (déjà en français). Le service de réinitialisation reste l'autorité : il revérifie les règles.
/// </summary>
/// <param name="PasswordMissing">Aucun mot de passe saisi.</param>
/// <param name="RuleMessages">Toutes les règles non respectées (vide si le champ est vide : « obligatoire » suffit).</param>
/// <param name="ConfirmationMissing">Confirmation vide.</param>
/// <param name="Mismatch">Les deux saisies sont renseignées mais différentes (comparaison exacte, casse comprise).</param>
public sealed record NewPasswordCheck(
    bool PasswordMissing,
    IReadOnlyList<string> RuleMessages,
    bool ConfirmationMissing,
    bool Mismatch)
{
    public bool IsValid => !PasswordMissing && RuleMessages.Count == 0 && !ConfirmationMissing && !Mismatch;

    public static NewPasswordCheck Evaluate(string? password, string? confirmation)
    {
        var passwordMissing = string.IsNullOrEmpty(password);
        var confirmationMissing = string.IsNullOrEmpty(confirmation);

        IReadOnlyList<string> rules = passwordMissing
            ? Array.Empty<string>()
            : PasswordRules.Validate(password).Select(PasswordRules.Describe).ToArray();

        var mismatch = !passwordMissing && !confirmationMissing
                       && !string.Equals(password, confirmation, StringComparison.Ordinal);

        return new NewPasswordCheck(passwordMissing, rules, confirmationMissing, mismatch);
    }
}
