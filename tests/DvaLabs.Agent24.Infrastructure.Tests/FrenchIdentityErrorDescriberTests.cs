using System.Reflection;
using DvaLabs.Agent24.Infrastructure.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Messages Identity en français (A3.1) : aucun message anglais ne doit rester.</summary>
public sealed class FrenchIdentityErrorDescriberTests
{
    private static readonly IdentityErrorDescriber English = new();
    private static readonly FrenchIdentityErrorDescriber French = new();

    private static readonly MethodInfo[] DescriberMethods = typeof(IdentityErrorDescriber)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
        .Where(m => m.ReturnType == typeof(IdentityError))
        .ToArray();

    /// <summary>Arguments factices : une valeur reconnaissable pour les chaînes, 3 pour les entiers.</summary>
    private static object?[] Arguments(MethodInfo method) =>
        method.GetParameters().Select(p => p.ParameterType == typeof(int) ? (object?)3 : "valeur-de-test").ToArray();

    public static TheoryData<string> MethodNames()
    {
        var data = new TheoryData<string>();
        foreach (var method in DescriberMethods) data.Add(method.Name);
        return data;
    }

    [Fact]
    public void The_describer_exposes_the_expected_number_of_messages()
    {
        // Garde-fou : si une mise à jour d'ASP.NET Core ajoute un message, ce test échoue et il faut le traduire.
        Assert.Equal(22, DescriberMethods.Length);
    }

    [Theory]
    [MemberData(nameof(MethodNames))]
    public void Every_identity_message_is_overridden_in_french_with_the_same_code(string methodName)
    {
        var baseMethod = DescriberMethods.Single(m => m.Name == methodName);
        var parameterTypes = baseMethod.GetParameters().Select(p => p.ParameterType).ToArray();

        var overridden = typeof(FrenchIdentityErrorDescriber).GetMethod(methodName, parameterTypes);
        Assert.NotNull(overridden);
        Assert.Equal(typeof(FrenchIdentityErrorDescriber), overridden!.DeclaringType);

        var english = (IdentityError)baseMethod.Invoke(English, Arguments(baseMethod))!;
        var french = (IdentityError)overridden.Invoke(French, Arguments(baseMethod))!;

        Assert.Equal(english.Code, french.Code);
        Assert.False(string.IsNullOrWhiteSpace(french.Description));
        Assert.NotEqual(english.Description, french.Description);
    }

    [Fact]
    public void The_french_describer_is_the_registered_one()
    {
        using var host = new IdentityTestHost();
        using var scope = host.Provider.CreateScope();

        var describer = scope.ServiceProvider.GetRequiredService<IdentityErrorDescriber>();

        Assert.IsType<FrenchIdentityErrorDescriber>(describer);
    }

    [Fact]
    public void Password_messages_state_the_policy()
    {
        Assert.Equal("Le mot de passe doit contenir au moins 8 caractères.", French.PasswordTooShort(8).Description);
        Assert.Equal("Le mot de passe doit contenir au moins un chiffre.", French.PasswordRequiresDigit().Description);
        Assert.Equal(
            "Le mot de passe doit contenir au moins un caractère spécial (par exemple ! ou @).",
            French.PasswordRequiresNonAlphanumeric().Description);
        Assert.Equal("Le mot de passe doit contenir au moins une lettre minuscule.", French.PasswordRequiresLower().Description);
        Assert.Equal("Le mot de passe doit contenir au moins une lettre majuscule.", French.PasswordRequiresUpper().Description);
        Assert.Equal("Le mot de passe doit contenir au moins 4 caractères différents.", French.PasswordRequiresUniqueChars(4).Description);
    }

    [Fact]
    public void Account_messages_never_echo_the_email_address()
    {
        const string email = "awa@example.com";

        Assert.DoesNotContain(email, French.DuplicateEmail(email).Description);
        Assert.DoesNotContain(email, French.DuplicateUserName(email).Description);
        Assert.DoesNotContain(email, French.InvalidEmail(email).Description);
        Assert.DoesNotContain(email, French.InvalidUserName(email).Description);
        Assert.Equal("Cette adresse e-mail est déjà utilisée.", French.DuplicateEmail(email).Description);
        Assert.Equal(French.DuplicateEmail(email).Description, French.DuplicateUserName(email).Description);
    }

    [Fact]
    public void Role_messages_name_the_role()
    {
        Assert.Equal("Le rôle « Owner » existe déjà.", French.DuplicateRoleName("Owner").Description);
        Assert.Equal("L'utilisateur a déjà le rôle « Owner ».", French.UserAlreadyInRole("Owner").Description);
        Assert.Equal("L'utilisateur n'a pas le rôle « Owner ».", French.UserNotInRole("Owner").Description);
    }
}
