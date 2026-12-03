# 08 — Modèle de domaine v2

> Remplace `02-domain-model.md` pour la cible. Toutes les entités héritent de `TenantEntity` sauf mention contraire. Les champs listés sont les **champs clés** ; le détail (longueurs, index) est décidé à chaque livraison. Entités des Lots F (commerce) : modèle **provisoire**, à confirmer avec les maquettes.

## Noyau existant (conservé)
`Tenant` (non tenant-scopé), `ApplicationUser`, `AuthCode`, `PasswordResetThrottle`, `OutboundEmail` (convergera vers la file de tâches), `CatalogItem`, `CompanyProfile`, `OpeningHours`, `FaqEntry`.

## Canaux et clients (Lot A)

| Entité | Rôle | Champs clés |
|---|---|---|
| **Channel** *(modifié)* | Un canal connecté | `Kind`, `Provider`, DisplayName, Status, ExternalId, AgentEnabled |
| **Customer** *(nouveau)* | La personne | DisplayName, Phone, Email, City, Note, FirstSeenAt |
| **ChannelIdentity** *(remplace Contact)* | Identité du client sur un canal | CustomerId, ChannelId, ExternalId, DisplayName ; unique (ChannelId, ExternalId) |
| **Conversation** *(modifié)* | Fil unique par identité | ChannelId, IdentityId, CustomerId, Mode, `AttentionKind`, AttentionReason, AttentionSince, AssignedUserId, TakenOverAt, LastMessageAt, LastMessagePreview, UnreadCount |
| **ConversationSession** *(nouveau)* | Fenêtre de 24 h, unité du quota | ConversationId, StartedAt, ExpiresAt, CountedForQuota |
| **Message** *(modifié)* | Un message du fil | SessionId, Direction, Sender, `AuthorUserId`, `Kind`, Text, Status, ExternalMessageId, ReplyToMessageId, Metadata (JSON) |
| **MessageAttachment** *(nouveau)* | Pièce jointe | MessageId, Kind, MimeType, SizeBytes, StorageKey, DurationSeconds, ProcessingStatus, Transcript, Description |

Énumérations : `ChannelKind` (WhatsApp, Messenger, Instagram, Telegram, Email), `ChannelProvider` (Wuzapi, WhatsAppCloud, MetaGraph, TelegramBot, Smtp), `MessageKind` (Text, Image, Audio, Document, Sticker, System), `AttentionKind` (HumanRequested, Complaint, OutOfPolicy, AgentUnsure, PaymentIssue, QuotaExceeded, Other).

## Plateforme (Lot A)

| Entité | Rôle | Champs clés |
|---|---|---|
| **ExternalEvent** *(remplace InboundEvent)* | Webhook brut, idempotent (canaux et paiements) | Source, SourceId, EventType, ExternalEventId, Payload, ReceivedAt, ProcessedAt ; unique (Source, SourceId, ExternalEventId) |
| **BackgroundJob** *(nouveau)* | Tâche durable | Type, TenantId (nullable), Payload, Status, RunAt, Attempts, LockedUntil, SerializationKey, DedupKey, LastError (type) — **non tenant-scopé** (lu par le worker avant de fixer le tenant) |
| **UsageEvent** *(nouveau)* | Registre d'usage, ajout seul | Kind, Quantity, Unit, EstimatedCostMicros, RefType, RefId, OccurredAt |
| **TenantSubscription** *(nouveau)* | Forfait | PlanCode, MonthlyConversationQuota, PeriodStart, PeriodEnd |
| **QuotaTopUp** / **TopUpRequest** *(nouveaux)* | Recharge accordée / demandée | Conversations, Reason, ValidUntil ; Status (Pending, Granted, Rejected) |
| **AgentSettings** *(nouveau, une ligne par tenant)* | Identité et état de l'agent | AgentName, IsActive, PausedAt, PausedByUserId, AttentionAlertMinutes (10), HoldingMessage (facultatif) |

## Notifications et activité (Lot A pour le socle, Lot D pour les écrans)

| Entité | Rôle | Champs clés |
|---|---|---|
| **Notification** | Alerte durable | RecipientUserId (null = tous les membres), Kind, Payload, RefType, RefId, CreatedAt, ReadAt |
| **NotificationDelivery** | Une distribution | NotificationId, Via (InApp, Sms, Push), Status, AttemptedAt |
| **ActivityEntry** | Fil d'activité et audit | ActorKind (Customer, Agent, User, System), ActorUserId, Kind, RefType, RefId, Data (JSON), OccurredAt |

## Agent (Lot B)

| Entité | Rôle | Champs clés |
|---|---|---|
| **AgentRun** | Un tour d'agent | ConversationId, TriggerMessageId, Status, Outcome (Replied, Escalated, Silent, Failed, Aborted), Model, InputTokens, OutputTokens, CachedTokens, StartedAt, FinishedAt |
| **AgentToolCall** | Un appel d'outil | RunId, Name, Arguments (assainis), ResultSummary, DurationMs, Succeeded |
| **UnansweredQuestion** | Question sans réponse à compléter | ConversationId, Text, Status (Open, Resolved), CreatedAt |

## Catalogue (Lot A ou C, selon l'écran)
`CatalogItemMedia` : images d'un produit (ItemId, StorageKey, SortOrder, Alt). L'agent envoie ces images ; elles passent par `IMediaStorage`.

## Commerce (Lot F, provisoire)

| Entité | Rôle | Champs clés |
|---|---|---|
| **Order** | Devis puis commande | CustomerId, ConversationId, Number (par tenant), Status (Quote, Confirmed, AwaitingPayment, Paid, Cancelled, Expired), Currency, Total |
| **OrderLine** | Ligne | OrderId, CatalogItemId, NameSnapshot, UnitPriceSnapshot, Quantity |
| **Payment** | Tentative de paiement | OrderId, Provider, ProviderReference, Amount, Status, PublicToken (hash), ExpiresAt, PaidAt |
| **PaymentProviderAccount** | Compte d'agrégateur de l'entreprise | Provider, Credentials (chiffrés), IsActive |

## Règles métier clés
1. L'agent répond si `Agent.IsActive`, `Channel.AgentEnabled`, `Conversation.Mode == Agent`, quota restant, cadence respectée.
2. Un message d'un humain (console ou téléphone du propriétaire) ⇒ `TakeOver()` ; reprise par `ResumeAgent()` explicite.
3. `ChannelIdentity` unique par (canal, identifiant) ; `Message` unique par (conversation, identifiant externe).
4. Une session s'ouvre au premier message entrant sans session ouverte et expire 24 h plus tard ; son ouverture crée un `UsageEvent` (une fois).
5. Un seul `AgentTurn` à la fois par conversation (clé de sérialisation).
6. `RaiseAttention` exige un `AttentionKind` ; `TakeOver` efface l'attention.
7. Prix, remises, totaux, stock : calculés par le code ; les lignes de commande gardent un **instantané**.
8. Aucun montant, code ou jeton dans les journaux.

## Migration depuis l'existant
| Existant | Devient | Remarque |
|---|---|---|
| `ChannelType` | `ChannelKind` + `ChannelProvider` | `WhatsAppUnofficial` → (WhatsApp, Wuzapi) |
| `Contact` | `Customer` + `ChannelIdentity` | données de développement : base réinitialisable |
| `InboundEvent` | `ExternalEvent` | renommage + colonne `Source` |
| `Message.Text` | `Message.Text` (caption) + `Kind` + pièces jointes | texte conservé |
| `Conversation.AttentionReason` | `AttentionKind` + `AttentionReason` | |
Pas de condensation des migrations : elles sont écrites à la main, les nouvelles s'empilent. La base de développement est réinitialisée.
