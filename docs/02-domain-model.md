# 02 — Modèle de domaine (MVP)

> **Refonte (décembre 2026) :** le modèle de domaine cible est décrit dans `08-modele-de-domaine-v2.md` ; ce document décrit l'état avant refonte.

Toutes les entités sauf `Tenant` héritent de `TenantEntity` (`TenantId` obligatoire).

| Entité | Rôle | Champs clés |
|---|---|---|
| **Tenant** | L'entreprise cliente | Name, IsActive |
| **Channel** | Un canal connecté (numéro WhatsApp) | Type, Status, ExternalId, AgentEnabled |
| **Contact** | Client final sur un canal | ChannelId, ExternalId, DisplayName |
| **Conversation** | Fil d'échanges avec un contact | Mode (Agent/Human/Paused), NeedsAttention, AttentionReason, LastMessageAt |
| **Message** | Un message du fil | Direction, Sender (Customer/Agent/Human/System), Text, ExternalMessageId, Status |
| **CatalogItem** | Produit ou service de l'entreprise (étape 4a) | Name, Kind, Category, Description, Price, Currency, IsAvailable, StockQuantity, IsArchived, SearchKey |
| **CompanyProfile** | Paramètres de l'entreprise, une ligne par tenant (étape 4b) | DisplayName, About, Tone, NeverPromise, Delivery, Payment, Policies, Currency, TimeZoneId |
| **OpeningHours** | Une plage d'ouverture (étape 4b) | Day, OpensAtMinute, ClosesAtMinute |
| **FaqEntry** | Une question fréquente et sa réponse (étape 4b) | Question, Answer, SortOrder |
| **InboundEvent** | Événement reçu d'un canal, enregistré avant traitement (outbox) | ChannelId, EventType, ExternalMessageId, Payload (message normalisé), ReceivedAt, ProcessedAt |

## Ajouts prévus (étapes suivantes)

- **User / rôles** (ASP.NET Core Identity) rattachés à un tenant.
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

## Mise à jour (étape 4b)

- **CompanyProfile** : une ligne par entreprise (index unique sur `TenantId`), créée à la première sauvegarde. Sans ligne, la lecture renvoie les valeurs par défaut (devise `XOF`, fuseau `Africa/Lagos`) ; le nom affiché y est pré-rempli avec le nom du compte, sans rien enregistrer. Textes à longueur bornée par champ (le coût en tokens à la lecture est borné).
- **OpeningHours** : une ligne = une plage, en minutes depuis minuit (0 à 1440, `24:00` = fin de journée), dans le fuseau de l'entreprise. Quatre plages au maximum par jour, ni chevauchement ni plage qui passe minuit (deux plages : 18:00–24:00 puis 00:00–02:00). Un jour sans plage = fermé ; aucune plage du tout = **inconnu**, pas fermé.
- **FaqEntry** : 50 questions au maximum par entreprise, ordre numéroté de 0 à n-1 (renuméroté à chaque déplacement). Jamais de prix ni de stock dans une réponse (ADR-012).
- **Fuseau** : choisi dans une liste courte (`CompanyTimeZones`, identifiants IANA), validée côté serveur.
- Les trois tables héritent de `TenantEntity` : filtre de tenant automatique, isolation testée.

