using System.Reflection;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain.Common;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Auth;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DvaLabs.Agent24.Infrastructure.Persistence;

public sealed class AppDbContext : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>, IDataProtectionKeyContext
{
    private static readonly MethodInfo ConfigureTenantEntityMethod =
        typeof(AppDbContext).GetMethod(nameof(ConfigureTenantEntity), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private readonly ITenantContext _tenantContext;

    public AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenantContext) : base(options)
    {
        _tenantContext = tenantContext;
    }

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Channel> Channels => Set<Channel>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<ChannelIdentity> ChannelIdentities => Set<ChannelIdentity>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<MessageAttachment> MessageAttachments => Set<MessageAttachment>();
    public DbSet<CatalogItem> CatalogItems => Set<CatalogItem>();
    /// <summary>Webhooks bruts (canaux et paiements), enregistrés avant tout traitement (ADR-020).</summary>
    public DbSet<ExternalEvent> ExternalEvents => Set<ExternalEvent>();
    /// <summary>File de tâches durable (ADR-020) : non tenant (lue par le worker avant de fixer le tenant), donc sans filtre de requête.</summary>
    public DbSet<BackgroundJob> BackgroundJobs => Set<BackgroundJob>();
    public DbSet<CompanyProfile> CompanyProfiles => Set<CompanyProfile>();
    public DbSet<OpeningHours> OpeningHours => Set<OpeningHours>();
    public DbSet<FaqEntry> FaqEntries => Set<FaqEntry>();
    /// <summary>Outbox d'e-mails : non tenant (envois avant toute connexion), donc sans filtre de requête.</summary>
    public DbSet<OutboundEmail> OutboundEmails => Set<OutboundEmail>();
    /// <summary>Codes d'activation (hachés) : non tenant (utilisés avant toute connexion), donc sans filtre de requête.</summary>
    public DbSet<AuthCode> AuthCodes => Set<AuthCode>();
    /// <summary>Délai de renvoi des demandes de réinitialisation, par adresse hachée : non tenant (avant toute connexion), sans filtre de requête.</summary>
    public DbSet<PasswordResetThrottle> PasswordResetThrottles => Set<PasswordResetThrottle>();
    /// <summary>
    /// Clés Data Protection (cookie de connexion, jetons, antiforgery) : en base pour survivre aux redémarrages et
    /// à un déploiement multi-instances. Non tenant (utilisées avant toute connexion), donc sans filtre de requête.
    /// </summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    /// <summary>Utilisé par les filtres de requête. Guid.Empty ne correspond à aucune ligne : sans tenant, on ne voit rien.</summary>
    private Guid CurrentTenantId => _tenantContext.TenantId ?? Guid.Empty;

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Tenant>(e => e.Property(x => x.Name).HasMaxLength(200).IsRequired());

        builder.Entity<ApplicationUser>(e =>
        {
            e.Property(x => x.FullName).HasMaxLength(ApplicationUser.FullNameMaxLength);
            e.Property(x => x.TermsVersion).HasMaxLength(ApplicationUser.TermsVersionMaxLength);
            e.HasOne<Tenant>().WithMany().HasForeignKey(u => u.TenantId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Channel>(e =>
        {
            e.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
            e.Property(x => x.ExternalId).HasMaxLength(200);
        });

        builder.Entity<Customer>(e =>
        {
            e.Property(x => x.DisplayName).HasMaxLength(Customer.DisplayNameMaxLength);
            e.Property(x => x.Phone).HasMaxLength(Customer.PhoneMaxLength);
            e.Property(x => x.Email).HasMaxLength(Customer.EmailMaxLength);
            e.Property(x => x.City).HasMaxLength(Customer.CityMaxLength);
            e.Property(x => x.Note).HasMaxLength(Customer.NoteMaxLength);
            // Recherche d'un client par téléphone (rapprochement d'identités, fusion). Non unique : un numéro peut être partagé.
            e.HasIndex(x => new { x.TenantId, x.Phone });
        });

        builder.Entity<ChannelIdentity>(e =>
        {
            e.Property(x => x.ExternalId).HasMaxLength(ChannelIdentity.ExternalIdMaxLength).IsRequired();
            e.Property(x => x.DisplayName).HasMaxLength(ChannelIdentity.DisplayNameMaxLength);
            e.HasOne<Channel>().WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            // Une identité n'existe qu'une fois par canal (ADR-018) : c'est la clé de rapprochement des messages entrants.
            e.HasIndex(x => new { x.ChannelId, x.ExternalId }).IsUnique();
        });

        builder.Entity<Conversation>(e =>
        {
            e.Property(x => x.AttentionReason).HasMaxLength(Conversation.AttentionReasonMaxLength);
            e.Property(x => x.LastMessagePreview).HasMaxLength(200);
            e.HasOne<Channel>().WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ChannelIdentity>().WithMany().HasForeignKey(x => x.IdentityId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            // Un seul fil par identité de canal (docs/08).
            e.HasIndex(x => x.IdentityId).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.LastMessageAt });
        });

        builder.Entity<Message>(e =>
        {
            e.Property(x => x.Text).HasMaxLength(Message.TextMaxLength).IsRequired();
            e.Property(x => x.ExternalMessageId).HasMaxLength(200);
            // JSON stocké en texte brut (pas de jsonb : jamais interrogé côté base, et SQLite des tests n'en a pas).
            e.Property(x => x.MetadataJson);
            e.HasOne<Conversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Restrict);
            // Message cité : même table. Restrict, comme partout ; l'appartenance à la même conversation est vérifiée par le service.
            e.HasOne<Message>().WithMany().HasForeignKey(x => x.ReplyToMessageId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.ConversationId, x.CreatedAt });
            // Un message du canal n'existe qu'une fois par conversation (les NULL ne se comparent pas : messages sans identifiant autorisés).
            e.HasIndex(x => new { x.ConversationId, x.ExternalMessageId }).IsUnique();
        });

        builder.Entity<MessageAttachment>(e =>
        {
            e.Property(x => x.MimeType).HasMaxLength(MessageAttachment.MimeTypeMaxLength).IsRequired();
            e.Property(x => x.StorageKey).HasMaxLength(MessageAttachment.StorageKeyMaxLength);
            e.Property(x => x.FileName).HasMaxLength(MessageAttachment.FileNameMaxLength);
            e.Property(x => x.Description).HasMaxLength(MessageAttachment.DescriptionMaxLength);
            e.HasOne<Message>().WithMany().HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<ExternalEvent>(e =>
        {
            e.Property(x => x.EventType).HasMaxLength(50).IsRequired();
            e.Property(x => x.ExternalEventId).HasMaxLength(200).IsRequired();
            e.Property(x => x.Payload).IsRequired();
            e.Property(x => x.LastError).HasMaxLength(500);
            // SourceId désigne un canal OU un compte de paiement selon Source : pas de clé étrangère (référence polymorphe).
            // Idempotence : un webhook rejoué ne crée jamais de doublon.
            e.HasIndex(x => new { x.Source, x.SourceId, x.ExternalEventId }).IsUnique();
            e.HasIndex(x => x.ProcessedAt);
        });

        builder.Entity<BackgroundJob>(e =>
        {
            e.Property(x => x.Type).HasMaxLength(BackgroundJob.TypeMaxLength).IsRequired();
            e.Property(x => x.Payload).IsRequired();
            e.Property(x => x.SerializationKey).HasMaxLength(BackgroundJob.KeyMaxLength);
            e.Property(x => x.DedupKey).HasMaxLength(BackgroundJob.KeyMaxLength);
            e.Property(x => x.LastError).HasMaxLength(BackgroundJob.LastErrorMaxLength);
            // Le worker cherche les tâches échues par état puis échéance.
            e.HasIndex(x => new { x.Status, x.RunAt });
            // Déduplication : une seule tâche par clé. Les NULL ne se comparent pas : les tâches sans clé ne se gênent pas.
            e.HasIndex(x => x.DedupKey).IsUnique();
        });

        builder.Entity<OutboundEmail>(e =>
        {
            e.Property(x => x.Recipient).HasMaxLength(OutboundEmail.RecipientMaxLength).IsRequired();
            e.Property(x => x.Subject).HasMaxLength(OutboundEmail.SubjectMaxLength).IsRequired();
            e.Property(x => x.LastError).HasMaxLength(OutboundEmail.LastErrorMaxLength);
            // Le worker cherche les e-mails échus (non envoyés, non abandonnés).
            e.HasIndex(x => x.NextAttemptAt);
        });

        builder.Entity<AuthCode>(e =>
        {
            e.Property(x => x.CodeHash).HasMaxLength(AuthCode.CodeHashLength).IsRequired();
            // Jeton de concurrence : deux requêtes parallèles ne peuvent pas consommer le même code (usage unique).
            e.Property(x => x.ConsumedAt).IsConcurrencyToken();
            // Un seul code actif par utilisateur et par usage (ADR-015) : un renvoi remplace la ligne.
            e.HasIndex(x => new { x.UserId, x.Purpose }).IsUnique();
            // Supprimer un utilisateur supprime ses codes (purge des comptes non activés).
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<PasswordResetThrottle>(e =>
        {
            // Clé = HMAC de l'adresse normalisée : une seule ligne par adresse, jamais par compte.
            e.HasKey(x => x.AddressHash);
            e.Property(x => x.AddressHash).HasMaxLength(PasswordResetThrottle.AddressHashLength);
            // Jeton de concurrence : de deux demandes simultanées pour la même adresse, une seule prend le créneau.
            e.Property(x => x.LastRequestedAt).IsConcurrencyToken();
        });

        builder.Entity<CatalogItem>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(CatalogItem.NameMaxLength).IsRequired();
            e.Property(x => x.Category).HasMaxLength(CatalogItem.CategoryMaxLength);
            e.Property(x => x.Description).HasMaxLength(CatalogItem.DescriptionMaxLength);
            e.Property(x => x.Price).HasPrecision(18, 2);
            e.Property(x => x.Currency).HasMaxLength(3).IsRequired();
            e.Property(x => x.SearchKey).HasMaxLength(CatalogItem.SearchKeyMaxLength).IsRequired();
        });

        builder.Entity<CompanyProfile>(e =>
        {
            e.Property(x => x.DisplayName).HasMaxLength(CompanyProfile.DisplayNameMaxLength);
            e.Property(x => x.About).HasMaxLength(CompanyProfile.AboutMaxLength);
            e.Property(x => x.Tone).HasMaxLength(CompanyProfile.ToneMaxLength);
            e.Property(x => x.NeverPromise).HasMaxLength(CompanyProfile.NeverPromiseMaxLength);
            e.Property(x => x.Delivery).HasMaxLength(CompanyProfile.DeliveryMaxLength);
            e.Property(x => x.Payment).HasMaxLength(CompanyProfile.PaymentMaxLength);
            e.Property(x => x.Policies).HasMaxLength(CompanyProfile.PoliciesMaxLength);
            e.Property(x => x.Currency).HasMaxLength(3).IsRequired();
            e.Property(x => x.TimeZoneId).HasMaxLength(CompanyProfile.TimeZoneIdMaxLength).IsRequired();
            // Un seul profil par entreprise (remplace l'index simple sur TenantId).
            e.HasIndex(x => x.TenantId).IsUnique();
        });

        builder.Entity<FaqEntry>(e =>
        {
            e.Property(x => x.Question).HasMaxLength(FaqEntry.QuestionMaxLength).IsRequired();
            e.Property(x => x.Answer).HasMaxLength(FaqEntry.AnswerMaxLength).IsRequired();
        });

        // Filet de sécurité : toute entité héritant de TenantEntity reçoit automatiquement
        // le filtre de tenant et la clé étrangère vers Tenant. Impossible de l'oublier.
        var tenantEntityTypes = builder.Model.GetEntityTypes()
            .Where(t => typeof(TenantEntity).IsAssignableFrom(t.ClrType))
            .Select(t => t.ClrType)
            .ToList();
        foreach (var clrType in tenantEntityTypes)
            ConfigureTenantEntityMethod.MakeGenericMethod(clrType).Invoke(this, [builder]);

        // SQLite (tests uniquement) ne sait ni trier ni comparer des DateTimeOffset : on les stocke en entier.
        // PostgreSQL garde timestamptz, la migration n'est pas concernée.
        if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            foreach (var entityType in builder.Model.GetEntityTypes())
            {
                foreach (var property in entityType.GetProperties()
                             .Where(p => p.ClrType == typeof(DateTimeOffset) || p.ClrType == typeof(DateTimeOffset?)))
                {
                    property.SetValueConverter(new DateTimeOffsetToBinaryConverter());
                }
            }
        }
    }

    private void ConfigureTenantEntity<T>(ModelBuilder builder) where T : TenantEntity
    {
        builder.Entity<T>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<T>().HasOne<Tenant>().WithMany().HasForeignKey(e => e.TenantId).OnDelete(DeleteBehavior.Restrict);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnforceTenantOnWrites();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnforceTenantOnWrites();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>On n'écrit jamais une donnée de tenant sans tenant courant, ni pour un autre tenant.</summary>
    private void EnforceTenantOnWrites()
    {
        var changed = ChangeTracker.Entries<TenantEntity>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();
        if (changed.Count == 0) return;

        if (_tenantContext.TenantId is not { } current)
            throw new InvalidOperationException("Écriture de données de tenant sans tenant courant.");

        if (changed.Any(e => e.Entity.TenantId != current))
            throw new InvalidOperationException("Écriture de données appartenant à un autre tenant.");
    }
}
