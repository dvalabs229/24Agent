namespace DvaLabs.Agent24.Application.Auth;

/// <summary>
/// Règles du code d'activation (ADR-015), source unique pour les services et les écrans :
/// code à 6 chiffres, valable 15 minutes, 5 essais, un renvoi au plus toutes les 60 secondes.
/// </summary>
public static class ActivationCodePolicy
{
    public const int CodeLength = 6;
    public const int ValidityMinutes = 15;
    public const int MaxAttempts = 5;
    public const int ResendCooldownSeconds = 60;

    public static readonly TimeSpan Validity = TimeSpan.FromMinutes(ValidityMinutes);
    public static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(ResendCooldownSeconds);
}
