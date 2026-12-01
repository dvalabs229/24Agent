namespace DvaLabs.Agent24.Application.Abstractions;

public enum LoginOutcome
{
    /// <summary>Identifiants exacts, compte activé : le cookie de connexion est posé.</summary>
    Succeeded,

    /// <summary>Adresse inconnue ou mot de passe faux (même réponse : aucune fuite d'existence de compte).</summary>
    InvalidCredentials,

    /// <summary>Compte temporairement verrouillé après trop d'échecs.</summary>
    LockedOut,

    /// <summary>Mot de passe exact mais compte non activé : un nouveau code a été envoyé (si les limites le permettent). Aucune session.</summary>
    NotActivated,
}

public interface ILoginService
{
    /// <summary>
    /// Convertit le résultat de la connexion Identity en <see cref="LoginOutcome"/>. Un compte non activé n'est signalé
    /// qu'APRÈS vérification du mot de passe (sinon la connexion révélerait quelles adresses attendent une activation).
    /// <paramref name="ipAddress"/> sert à limiter l'envoi du code. Le cookie de session est posé par cet appel :
    /// il exige une requête HTTP (rendu statique).
    /// </summary>
    Task<LoginOutcome> LoginAsync(string email, string password, string? ipAddress = null, CancellationToken ct = default);
}
