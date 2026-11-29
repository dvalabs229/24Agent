# 02 — Modèle de domaine (MVP)

Toutes les entités sauf `Tenant` héritent de `TenantEntity` (`TenantId` obligatoire).

| Entité | Rôle | Champs clés |
|---|---|---|
| **Tenant** | L'entreprise cliente | Name, IsActive |
| **Channel** | Un canal connecté (numéro WhatsApp) | Type, Status, ExternalId, AgentEnabled |
| **Contact** | Client final sur un canal | ChannelId, ExternalId, DisplayName |
| **Conversation** | Fil d'échanges avec un contact | Mode (Agent/Human/Paused), NeedsAttention, AttentionReason, LastMessageAt |
| **Message** | Un message du fil | Direction, Sender (Customer/Agent/Human/System), Text, ExternalMessageId, Status |
| **CatalogItem** | Produit ou service de l'entreprise (étape 4a) | Name, Kind, Category, Description, Price, Currency, IsAvailable, StockQuantity, IsArchived, SearchKey |
| **InboundEvent** | Événement reçu d'un canal, enregistré avant traitement (outbox) | ChannelId, EventType, ExternalMessageId, Payload (message normalisé), ReceivedAt, ProcessedAt |

## Ajouts prévus (étapes suivantes)

- **User / rôles** (ASP.NET Core Identity) rattachés à un tenant.
- **CompanyProfile** (étape 4b) : une ligne par entreprise. Nom affiché, à propos, ton de l'agent, devise, fuseau horaire, livraison, paiement, politiques, règles « ne jamais promettre ».
- **OpeningHours** (étape 4b) : plages d'ouverture par jour de la semaine (plusieurs plages possibles par jour).
- **FaqEntry** (étape 4b) : question, réponse, ordre.
- **UnansweredQuestion** (étape 5) : question à laquelle l'agent n'a pas su répondre, rattachée à la conversation, pour que l'entreprise complète ses informations.
- *Abandonné pour le MVP* : `KnowledgeChunk` et les embeddings (ADR-005 amendée).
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

## Mise à jour (étape 4a)

- **CatalogItem** remplace `KnowledgeItem` (supprimé, table retirée par la migration `AddCatalog`). Une ligne par article, sans variantes ; devise par défaut `XOF`, prix `numeric(18,2)`, stock facultatif (null = non suivi).
- **Archivage, pas de suppression** : `IsArchived` retire l'article du catalogue et de l'agent, la ligne reste pour les futurs devis et commandes.
- **`InStock`** n'est pas stocké : il est calculé (disponible, non archivé, stock non épuisé s'il est suivi).
- **`SearchKey`** : texte de recherche normalisé (nom, catégorie, description ; minuscules, sans accents), dérivé et tenu à jour par l'entité seule.
