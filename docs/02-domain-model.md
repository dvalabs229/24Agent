# 02 — Modèle de domaine (MVP)

Toutes les entités sauf `Tenant` héritent de `TenantEntity` (`TenantId` obligatoire).

| Entité | Rôle | Champs clés |
|---|---|---|
| **Tenant** | L'entreprise cliente | Name, IsActive |
| **Channel** | Un canal connecté (numéro WhatsApp) | Type, Status, ExternalId, AgentEnabled |
| **Contact** | Client final sur un canal | ChannelId, ExternalId, DisplayName |
| **Conversation** | Fil d'échanges avec un contact | Mode (Agent/Human/Paused), NeedsAttention, AttentionReason, LastMessageAt |
| **Message** | Un message du fil | Direction, Sender (Customer/Agent/Human/System), Text, ExternalMessageId, Status |
| **KnowledgeItem** | Entrée de base de connaissance | Title, Content, IsActive |
| **InboundEvent** | Événement reçu d'un canal, enregistré avant traitement (outbox) | ChannelId, EventType, ExternalMessageId, Payload (message normalisé), ReceivedAt, ProcessedAt |

## Ajouts prévus (étapes suivantes)

- **User / rôles** (ASP.NET Core Identity) rattachés à un tenant.
- **KnowledgeChunk** : morceau d'un KnowledgeItem, `Embedding` (pgvector), `EmbeddingModel`, `EmbeddingDimensions`.
- **LlmUsage** : tokens entrée/sortie/cache par message et par tenant.
- **ActivityLog** : journal d'audit (qui a pris la main, qui a modifié la base de connaissance).

## Règles métier clés

- L'agent ne répond que si `Conversation.CanAgentReply` (Mode = Agent) et `Channel.AgentEnabled`.
- Un message du responsable ⇒ `TakeOver()` ; reprise de l'agent par action explicite.
- `Message.ExternalMessageId` est unique par canal : sert à ignorer les doublons de webhook.
- `Contact` est unique par (`ChannelId`, `ExternalId`).
- `InboundEvent` est unique par (`ChannelId`, `ExternalMessageId`) ; `ProcessedAt` nul = à traiter par le worker (étape 3 : création de Contact / Conversation / Message).

## Mise à jour (étape 3)

- **InboundEvent** (outbox) : événement du canal enregistré par le webhook, unique par (canal, `ExternalMessageId`). `ProcessedAt`, `Attempts` et `LastError` (type d'erreur uniquement, jamais de contenu) pilotent le traitement.
- **Conversation** : `LastMessagePreview` (140 caractères, une ligne) et `UnreadCount` évitent de relire les messages pour la liste. Un message envoyé par le responsable passe la conversation en `Human`.
- **Message** : unique par (conversation, `ExternalMessageId`) ; `CreatedAt` reprend l'horodatage du canal pour les messages entrants.
