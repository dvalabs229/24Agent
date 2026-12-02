using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DvaLabs.Agent24.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// A4.1 : crée la table du délai de renvoi des demandes de réinitialisation (PasswordResetThrottles). Une ligne par ADRESSE
    /// (clé = HMAC de l'adresse normalisée), jamais par compte : le délai s'applique de la même façon à une adresse inconnue.
    /// Table sans TenantId : elle sert avant toute connexion. Écrite à la main, sans fichier Designer, comme AddAuthCodes :
    /// les attributs ci-dessous suffisent à EF Core pour la reconnaître. Vérifier avec « dotnet ef migrations has-pending-model-changes ».
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261202080000_AddPasswordResetThrottle")]
    public partial class AddPasswordResetThrottle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PasswordResetThrottles",
                columns: table => new
                {
                    AddressHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    LastRequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PasswordResetThrottles", x => x.AddressHash);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PasswordResetThrottles");
        }
    }
}
