using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DvaLabs.Agent24.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// A3.1 : enrichit l'utilisateur (FullName, TermsAcceptedAt, TermsVersion, CreatedAt), crée le rôle Owner et marque les
    /// comptes existants comme confirmés (EmailConfirmed = true) : RequireConfirmedAccount passe à true et personne ne doit
    /// être enfermé dehors. Écrite à la main, sans fichier Designer, comme AddCatalog : les attributs ci-dessous suffisent
    /// à EF Core pour la reconnaître. Vérifier avec « dotnet ef migrations has-pending-model-changes ».
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261130150000_AddUserProfileAndOwnerRole")]
    public partial class AddUserProfileAndOwnerRole : Migration
    {
        // Identifiant fixe du rôle Owner : la migration doit être rejouable à l'identique sur chaque base.
        private const string OwnerRoleId = "5b0c7e4a-3f6d-4c1e-9a52-8d7f1b2e6a90";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // CreatedAt : les comptes existants reçoivent la date de la migration ; le défaut SQL est retiré ensuite,
            // le modèle n'en déclare pas (l'application renseigne toujours la valeur).
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CreatedAt",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.Sql("ALTER TABLE \"AspNetUsers\" ALTER COLUMN \"CreatedAt\" DROP DEFAULT;");

            migrationBuilder.AddColumn<string>(
                name: "FullName",
                table: "AspNetUsers",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "TermsAcceptedAt",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TermsVersion",
                table: "AspNetUsers",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            // Les comptes qui existent à cet instant sont réputés activés ; ceux créés ensuite le seront par code (A3.2).
            migrationBuilder.Sql("UPDATE \"AspNetUsers\" SET \"EmailConfirmed\" = TRUE;");

            // Rôle Owner (valeurs d'Identity : NormalizedName en majuscules). Sans effet s'il existe déjà.
            migrationBuilder.Sql(
                "INSERT INTO \"AspNetRoles\" (\"Id\", \"Name\", \"NormalizedName\", \"ConcurrencyStamp\") " +
                $"VALUES ('{OwnerRoleId}', 'Owner', 'OWNER', 'b7d1f0c2-6a43-4e8b-9c15-2f3a4d5e6b71') " +
                "ON CONFLICT DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // L'ancien état de EmailConfirmed n'est pas conservé : il n'est pas restauré.
            migrationBuilder.Sql($"DELETE FROM \"AspNetRoles\" WHERE \"Id\" = '{OwnerRoleId}';");

            migrationBuilder.DropColumn(
                name: "TermsVersion",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "TermsAcceptedAt",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "FullName",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "AspNetUsers");
        }
    }
}
