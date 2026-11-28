namespace DvaLabs.Agent24.Application.Abstractions;

public sealed record RegisterRequest(string CompanyName, string Email, string Password);

public sealed record RegistrationResult(bool Succeeded, Guid? UserId, IReadOnlyList<string> Errors)
{
    public static RegistrationResult Success(Guid userId) => new(true, userId, []);

    public static RegistrationResult Failure(params string[] errors) => new(false, null, errors);
}

public interface IRegistrationService
{
    /// <summary>Crée l'entreprise (Tenant) et son premier utilisateur, de façon atomique.</summary>
    Task<RegistrationResult> RegisterAsync(RegisterRequest request, CancellationToken ct = default);
}
