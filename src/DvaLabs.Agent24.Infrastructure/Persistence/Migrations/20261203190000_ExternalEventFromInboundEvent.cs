using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DvaLabs.Agent24.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// LA-4b (ADR-020) : InboundEvents devient ExternalEvents, par renommage (aucune ligne perdue). ChannelId -> SourceId,
    /// ExternalMessageId -> ExternalEventId, nouvelle colonne Source (les lignes existantes sont des canaux : 1).
    /// La clé étrangère vers Channels disparaît (SourceId peut désigner un compte de paiement) ; l'unicité devient
    /// (Source, SourceId, ExternalEventId). Les événements non traités au moment de la migration reçoivent une tâche
    /// ProcessExternalEvent (clés identiques à ProcessExternalEventJob) : l'ancien worker ne tourne plus. Leur charge utile est
    /// l'ancien JSON normalisé, que le traitement sait encore lire. Écrite à la main, sans fichier Designer.
    /// Vérifier avec « dotnet ef migrations has-pending-model-changes ».
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261203190000_ExternalEventFromInboundEvent")]
    public partial class ExternalEventFromInboundEvent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_InboundEvents_Channels_ChannelId",
                table: "InboundEvents");

            migrationBuilder.DropIndex(
                name: "IX_InboundEvents_ChannelId_ExternalMessageId",
                table: "InboundEvents");

            migrationBuilder.RenameTable(
                name: "InboundEvents",
                newName: "ExternalEvents");

            migrationBuilder.RenameColumn(
                name: "ChannelId",
                table: "ExternalEvents",
                newName: "SourceId");

            migrationBuilder.RenameColumn(
                name: "ExternalMessageId",
                table: "ExternalEvents",
                newName: "ExternalEventId");

            migrationBuilder.AddColumn<int>(
                name: "Source",
                table: "ExternalEvents",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateIndex(
                name: "IX_ExternalEvents_Source_SourceId_ExternalEventId",
                table: "ExternalEvents",
                columns: new[] { "Source", "SourceId", "ExternalEventId" },
                unique: true);

            migrationBuilder.RenameIndex(
                name: "IX_InboundEvents_ProcessedAt",
                table: "ExternalEvents",
                newName: "IX_ExternalEvents_ProcessedAt");

            migrationBuilder.RenameIndex(
                name: "IX_InboundEvents_TenantId",
                table: "ExternalEvents",
                newName: "IX_ExternalEvents_TenantId");

            // RENAME CONSTRAINT : pas de reconstruction de la clé primaire ni de la clé étrangère, les données restent en place.
            migrationBuilder.Sql("""ALTER TABLE "ExternalEvents" RENAME CONSTRAINT "PK_InboundEvents" TO "PK_ExternalEvents";""");
            migrationBuilder.Sql("""ALTER TABLE "ExternalEvents" RENAME CONSTRAINT "FK_InboundEvents_Tenants_TenantId" TO "FK_ExternalEvents_Tenants_TenantId";""");

            // Reprise des événements en attente. Clés : mêmes formats que ProcessExternalEventJob (Type, Payload, SerializationKey, DedupKey).
            migrationBuilder.Sql("""
                INSERT INTO "BackgroundJobs" ("Id", "Type", "TenantId", "Payload", "Status", "RunAt", "Attempts", "SerializationKey", "DedupKey", "CreatedAt")
                SELECT gen_random_uuid(), 'ProcessExternalEvent', e."TenantId",
                       '{"externalEventId":"' || e."Id"::text || '"}', 0, now(), 0,
                       'channel:' || e."SourceId"::text, 'external-event:' || e."Id"::text, now()
                FROM "ExternalEvents" AS e
                WHERE e."ProcessedAt" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Retour arrière : seuls les événements de canal existaient, et les tâches de traitement n'ont plus de gestionnaire.
            // Les charges utiles brutes déjà enregistrées ne sont pas reconverties.
            migrationBuilder.Sql("""DELETE FROM "BackgroundJobs" WHERE "Type" = 'ProcessExternalEvent';""");
            migrationBuilder.Sql("""DELETE FROM "ExternalEvents" WHERE "Source" <> 1;""");

            migrationBuilder.DropIndex(
                name: "IX_ExternalEvents_Source_SourceId_ExternalEventId",
                table: "ExternalEvents");

            migrationBuilder.Sql("""ALTER TABLE "ExternalEvents" RENAME CONSTRAINT "FK_ExternalEvents_Tenants_TenantId" TO "FK_InboundEvents_Tenants_TenantId";""");
            migrationBuilder.Sql("""ALTER TABLE "ExternalEvents" RENAME CONSTRAINT "PK_ExternalEvents" TO "PK_InboundEvents";""");

            migrationBuilder.RenameIndex(
                name: "IX_ExternalEvents_TenantId",
                table: "ExternalEvents",
                newName: "IX_InboundEvents_TenantId");

            migrationBuilder.RenameIndex(
                name: "IX_ExternalEvents_ProcessedAt",
                table: "ExternalEvents",
                newName: "IX_InboundEvents_ProcessedAt");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "ExternalEvents");

            migrationBuilder.RenameColumn(
                name: "ExternalEventId",
                table: "ExternalEvents",
                newName: "ExternalMessageId");

            migrationBuilder.RenameColumn(
                name: "SourceId",
                table: "ExternalEvents",
                newName: "ChannelId");

            migrationBuilder.RenameTable(
                name: "ExternalEvents",
                newName: "InboundEvents");

            migrationBuilder.CreateIndex(
                name: "IX_InboundEvents_ChannelId_ExternalMessageId",
                table: "InboundEvents",
                columns: new[] { "ChannelId", "ExternalMessageId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_InboundEvents_Channels_ChannelId",
                table: "InboundEvents",
                column: "ChannelId",
                principalTable: "Channels",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
