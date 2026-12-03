using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DvaLabs.Agent24.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// LA-2a (ADR-018) : « Contacts » est remplacée par « Customers » (la personne) et « ChannelIdentities » (son identité sur un canal).
    /// Chaque contact existant devient UN client et UNE identité qui reprennent l'identifiant du contact ; les conversations sont
    /// renseignées avec cet identifiant (IdentityId = CustomerId = ancien ContactId). Le téléphone du client est repris de
    /// l'identifiant WhatsApp quand c'est un numéro classique. « NeedsAttention » (booléen) devient « AttentionKind » : une attention
    /// en cours est classée « Autre » (7) car l'ancien modèle n'avait pas de motif, et démarre à la date du dernier message.
    /// Les colonnes IdentityId et CustomerId sont d'abord créées nullables (lignes existantes), remplies, puis rendues obligatoires.
    /// Écrite à la main, sans fichier Designer, comme ChannelKindAndProvider. Vérifier avec « dotnet ef migrations has-pending-model-changes ».
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261203120000_CustomerAndChannelIdentity")]
    public partial class CustomerAndChannelIdentity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Customers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    City = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    FirstSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Customers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Customers_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChannelIdentities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChannelIdentities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChannelIdentities_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalTable: "Channels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChannelIdentities_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChannelIdentities_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Customers_TenantId_Phone",
                table: "Customers",
                columns: new[] { "TenantId", "Phone" });

            migrationBuilder.CreateIndex(
                name: "IX_ChannelIdentities_ChannelId_ExternalId",
                table: "ChannelIdentities",
                columns: new[] { "ChannelId", "ExternalId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChannelIdentities_CustomerId",
                table: "ChannelIdentities",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelIdentities_TenantId",
                table: "ChannelIdentities",
                column: "TenantId");

            // Nouvelles colonnes de Conversations. IdentityId et CustomerId restent nullables jusqu'à la copie des données.
            migrationBuilder.AddColumn<Guid>(
                name: "IdentityId",
                table: "Conversations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CustomerId",
                table: "Conversations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AttentionKind",
                table: "Conversations",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AttentionSince",
                table: "Conversations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AssignedUserId",
                table: "Conversations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "TakenOverAt",
                table: "Conversations",
                type: "timestamp with time zone",
                nullable: true);

            // Un contact = un client + une identité, sous le même identifiant. Le téléphone n'est repris que pour un numéro
            // WhatsApp classique (6 à 15 chiffres, comme la règle du domaine) ; la première apparition est la création du contact.
            migrationBuilder.Sql("""
                INSERT INTO "Customers" ("Id", "TenantId", "CreatedAt", "DisplayName", "Phone", "FirstSeenAt")
                SELECT c."Id", c."TenantId", c."CreatedAt", c."DisplayName",
                       CASE WHEN c."ExternalId" ~ '^[0-9]{6,15}@s\.whatsapp\.net$'
                            THEN '+' || split_part(c."ExternalId", '@', 1) END,
                       c."CreatedAt"
                FROM "Contacts" c;
                """);

            migrationBuilder.Sql("""
                INSERT INTO "ChannelIdentities" ("Id", "TenantId", "CreatedAt", "ChannelId", "CustomerId", "ExternalId", "DisplayName")
                SELECT c."Id", c."TenantId", c."CreatedAt", c."ChannelId", c."Id", c."ExternalId", c."DisplayName"
                FROM "Contacts" c;
                """);

            migrationBuilder.Sql("""
                UPDATE "Conversations"
                SET "IdentityId" = "ContactId",
                    "CustomerId" = "ContactId",
                    "AttentionKind" = CASE WHEN "NeedsAttention" THEN 7 END,
                    "AttentionSince" = CASE WHEN "NeedsAttention" THEN "LastMessageAt" END;
                """);

            migrationBuilder.Sql("ALTER TABLE \"Conversations\" ALTER COLUMN \"IdentityId\" SET NOT NULL;");
            migrationBuilder.Sql("ALTER TABLE \"Conversations\" ALTER COLUMN \"CustomerId\" SET NOT NULL;");

            // Retrait de l'ancien modèle.
            migrationBuilder.DropForeignKey(
                name: "FK_Conversations_Contacts_ContactId",
                table: "Conversations");

            migrationBuilder.DropIndex(
                name: "IX_Conversations_ChannelId_ContactId",
                table: "Conversations");

            migrationBuilder.DropIndex(
                name: "IX_Conversations_ContactId",
                table: "Conversations");

            migrationBuilder.DropColumn(
                name: "ContactId",
                table: "Conversations");

            migrationBuilder.DropColumn(
                name: "NeedsAttention",
                table: "Conversations");

            migrationBuilder.DropTable(
                name: "Contacts");

            // Index et clés étrangères du nouveau modèle.
            migrationBuilder.CreateIndex(
                name: "IX_Conversations_ChannelId",
                table: "Conversations",
                column: "ChannelId");

            migrationBuilder.CreateIndex(
                name: "IX_Conversations_CustomerId",
                table: "Conversations",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_Conversations_IdentityId",
                table: "Conversations",
                column: "IdentityId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Conversations_ChannelIdentities_IdentityId",
                table: "Conversations",
                column: "IdentityId",
                principalTable: "ChannelIdentities",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Conversations_Customers_CustomerId",
                table: "Conversations",
                column: "CustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Retour arrière : on retrouve un contact par identité de canal. Les coordonnées, notes et regroupements de clients
            // créés depuis n'ont pas d'équivalent et sont perdus ; un identifiant externe de plus de 100 caractères est tronqué.
            migrationBuilder.CreateTable(
                name: "Contacts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Contacts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Contacts_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalTable: "Channels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Contacts_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddColumn<Guid>(
                name: "ContactId",
                table: "Conversations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "NeedsAttention",
                table: "Conversations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql("""
                INSERT INTO "Contacts" ("Id", "TenantId", "CreatedAt", "ChannelId", "ExternalId", "DisplayName")
                SELECT i."Id", i."TenantId", i."CreatedAt", i."ChannelId", left(i."ExternalId", 100), i."DisplayName"
                FROM "ChannelIdentities" i;
                """);

            migrationBuilder.Sql("""
                UPDATE "Conversations"
                SET "ContactId" = "IdentityId",
                    "NeedsAttention" = ("AttentionKind" IS NOT NULL);
                """);

            migrationBuilder.Sql("ALTER TABLE \"Conversations\" ALTER COLUMN \"ContactId\" SET NOT NULL;");

            migrationBuilder.DropForeignKey(
                name: "FK_Conversations_ChannelIdentities_IdentityId",
                table: "Conversations");

            migrationBuilder.DropForeignKey(
                name: "FK_Conversations_Customers_CustomerId",
                table: "Conversations");

            migrationBuilder.DropIndex(
                name: "IX_Conversations_ChannelId",
                table: "Conversations");

            migrationBuilder.DropIndex(
                name: "IX_Conversations_CustomerId",
                table: "Conversations");

            migrationBuilder.DropIndex(
                name: "IX_Conversations_IdentityId",
                table: "Conversations");

            migrationBuilder.DropColumn(
                name: "IdentityId",
                table: "Conversations");

            migrationBuilder.DropColumn(
                name: "CustomerId",
                table: "Conversations");

            migrationBuilder.DropColumn(
                name: "AttentionKind",
                table: "Conversations");

            migrationBuilder.DropColumn(
                name: "AttentionSince",
                table: "Conversations");

            migrationBuilder.DropColumn(
                name: "AssignedUserId",
                table: "Conversations");

            migrationBuilder.DropColumn(
                name: "TakenOverAt",
                table: "Conversations");

            migrationBuilder.DropTable(
                name: "ChannelIdentities");

            migrationBuilder.DropTable(
                name: "Customers");

            migrationBuilder.CreateIndex(
                name: "IX_Contacts_ChannelId_ExternalId",
                table: "Contacts",
                columns: new[] { "ChannelId", "ExternalId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Contacts_TenantId",
                table: "Contacts",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Conversations_ChannelId_ContactId",
                table: "Conversations",
                columns: new[] { "ChannelId", "ContactId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Conversations_ContactId",
                table: "Conversations",
                column: "ContactId");

            migrationBuilder.AddForeignKey(
                name: "FK_Conversations_Contacts_ContactId",
                table: "Conversations",
                column: "ContactId",
                principalTable: "Contacts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
