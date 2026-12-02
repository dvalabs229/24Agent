using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Auth;

/// <summary>
/// Options PROPRES au fournisseur de jeton de réinitialisation (durée de vie, nom). Un type distinct de
/// <see cref="DataProtectionTokenProviderOptions"/> : c'est ce qui permet une durée de 30 minutes sans toucher aux autres jetons.
/// </summary>
public sealed class PasswordResetTokenProviderOptions : DataProtectionTokenProviderOptions;

/// <summary>
/// Fournisseur de jeton « PasswordReset » : protégé par Data Protection, valable 30 minutes, lié à l'utilisateur et à son
/// SecurityStamp (le jeton cesse de valoir dès que le mot de passe change : usage unique). Le nom d'options
/// (<c>Name</c>) donne à ce fournisseur son propre protecteur : un jeton d'un autre fournisseur n'y est jamais accepté.
/// </summary>
public sealed class PasswordResetTokenProvider<TUser>(
    IDataProtectionProvider dataProtectionProvider,
    IOptions<PasswordResetTokenProviderOptions> options,
    ILogger<DataProtectorTokenProvider<TUser>> logger)
    : DataProtectorTokenProvider<TUser>(dataProtectionProvider, options, logger)
    where TUser : class;
