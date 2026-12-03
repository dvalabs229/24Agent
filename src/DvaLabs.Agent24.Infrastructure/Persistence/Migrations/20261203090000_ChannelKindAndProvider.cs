using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DvaLabs.Agent24.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// LA-1 (ADR-017) : la colonne « Type » de Channels est remplacée par « Kind » (canal) et « Provider » (fournisseur).
    /// Conversion des valeurs existantes : 1 (WhatsAppUnofficial) → WhatsApp + Wuzapi ; 2 (WhatsAppCloud) → WhatsApp + WhatsAppCloud.
    /// Les deux nouvelles colonnes sont créées avec un défaut SQL temporaire (lignes existantes), retiré aussitôt : le modèle
    /// n'en déclare pas (l'application renseigne toujours les valeurs). Écrite à la main, sans fichier Designer, comme
    /// AddPasswordResetThrottle. Vérifier avec « dotnet ef migrations has-pending-model-changes ».
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261203090000_ChannelKindAndProvider")]
    public partial class ChannelKindAndProvider : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Valeurs de ChannelKind : WhatsApp = 1. Valeurs de ChannelProvider : Wuzapi = 1, WhatsAppCloud = 2.
            migrationBuilder.AddColumn<int>(
                name: "Kind",
                table: "Channels",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "Provider",
                table: "Channels",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            // Toute valeur inattendue de l'ancienne colonne retombe sur Wuzapi (le seul fournisseur réellement utilisé jusqu'ici).
            migrationBuilder.Sql("UPDATE \"Channels\" SET \"Provider\" = CASE \"Type\" WHEN 2 THEN 2 ELSE 1 END;");

            migrationBuilder.Sql("ALTER TABLE \"Channels\" ALTER COLUMN \"Kind\" DROP DEFAULT;");
            migrationBuilder.Sql("ALTER TABLE \"Channels\" ALTER COLUMN \"Provider\" DROP DEFAULT;");

            migrationBuilder.DropColumn(
                name: "Type",
                table: "Channels");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Type",
                table: "Channels",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            // Retour arrière : seuls WhatsApp/Wuzapi (1) et WhatsApp/WhatsAppCloud (2) existaient. Les autres combinaisons,
            // créées après cette migration, n'ont pas d'équivalent : elles retombent sur 1.
            migrationBuilder.Sql("UPDATE \"Channels\" SET \"Type\" = CASE WHEN \"Kind\" = 1 AND \"Provider\" = 2 THEN 2 ELSE 1 END;");

            migrationBuilder.Sql("ALTER TABLE \"Channels\" ALTER COLUMN \"Type\" DROP DEFAULT;");

            migrationBuilder.DropColumn(
                name: "Provider",
                table: "Channels");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Channels");
        }
    }
}
