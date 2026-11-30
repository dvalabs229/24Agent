using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace DvaLabs.Agent24.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// A2.3 : crée DataProtectionKeys, la table des clés Data Protection (IDataProtectionKeyContext). Les clés protègent
    /// le cookie de connexion et les jetons : en base, elles survivent aux redémarrages. Table sans TenantId (utilisée
    /// avant toute connexion). Écrite à la main, sans fichier Designer, comme AddCatalog : les attributs ci-dessous
    /// suffisent à EF Core pour la reconnaître. Vérifier avec « dotnet ef migrations has-pending-model-changes ».
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261130120000_AddDataProtectionKeys")]
    public partial class AddDataProtectionKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DataProtectionKeys",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    FriendlyName = table.Column<string>(type: "text", nullable: true),
                    Xml = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataProtectionKeys", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DataProtectionKeys");
        }
    }
}
