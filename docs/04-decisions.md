# 04 — Journal des décisions (ADR)

Format court : contexte → décision → conséquences.

## ADR-001 — Monolithe modulaire
**Décision :** une seule application ASP.NET Core en couches. **Conséquences :** déploiement simple ; découpage en services possible plus tard grâce aux interfaces.

## ADR-002 — Blazor Server pour l'interface
**Contexte :** équipe 100 % .NET, besoin de temps réel (inbox), usage mobile majoritaire. **Décision :** Blazor Server, PWA (manifest + service worker en JS isolé). **Conséquences :** circuit SignalR sensible aux coupures mobiles (soigner la reconnexion, pas d'état critique dans le circuit) ; latence liée à la distance serveur ; pages fines, logique dans `Application`. Plan B : Capacitor ou front séparé réutilisant `Application`.

## ADR-003 — WhatsApp via Wuzapi pour le MVP
**Contexte :** ne pas attendre la validation Meta. **Décision :** Wuzapi (protocole non officiel) derrière `IChannelConnector`. **Conséquences :** risque de bannissement et de cassure ; réponses aux entrants uniquement, plafonds d'envoi, numéro dédié, acceptation du risque dans les CGU ; validation Meta lancée en parallèle ; connecteur officiel à écrire ensuite.

## ADR-004 — Stratégie LLM
**Décision :** contrat `ILlmClient`. Dev : OpenRouter (`nvidia/nemotron-3.5-super-vl:free`) via client compatible OpenAI. Prod : Claude (Anthropic). Choix par configuration. **Conséquences :** prompts validés sur les deux modèles via un jeu de conversations de référence ; pas de données réelles en dev ; gestion des 429 ; `FakeLlmClient` pour les tests ; prompt structuré pour le caching (partie stable d'abord).

## ADR-005 — Embeddings
**Décision :** `IEmbeddingGenerator`, Voyage AI en dev et en prod (même modèle). Vecteurs dans pgvector ; modèle et dimension stockés par morceau. **Conséquences :** changer de modèle impose une ré-indexation complète.

## ADR-006 — Multi-tenant par colonne `TenantId`
**Décision :** base partagée, query filters EF Core, RLS PostgreSQL en filet de sécurité. **Conséquences :** simple à opérer ; tests d'isolation obligatoires.

## ADR-007 — Nommage
**Décision :** namespaces `DvaLabs.Agent24.*` (un identifiant C# ne peut pas commencer par un chiffre) ; « 24Agent » reste le nom de marque affiché.

## ADR-008 — Environnement de développement
**Décision :** GitHub Codespaces + devcontainer + `docker-compose.dev.yml`. Livraison par zips incrémentaux ; le build/test sur Codespaces fait foi.

## ADR-009 — Authentification et isolation des tenants
**Décision :** ASP.NET Core Identity (cookie) avec `ApplicationUser.TenantId` ; le tenant est copié dans un claim (`tenant_id`). `TenantContext` (scopé) est renseigné par un middleware pour le web, et explicitement par le worker. `AppDbContext` applique **automatiquement** un filtre de tenant et une clé étrangère à toute entité héritant de `TenantEntity` (impossible de l'oublier). Sans tenant courant, les requêtes ne renvoient rien ; une écriture sans tenant, ou pour un autre tenant, lève une exception. L'inscription crée Tenant + utilisateur dans une transaction.
**Pages d'authentification :** rendu statique côté serveur (SSR, formulaires POST) pour que le cookie soit posé par une vraie requête HTTP ; les pages interactives (inbox) viendront avec un rendu `InteractiveServer` par page.
**À prévoir :** pour les circuits interactifs, résoudre le tenant depuis `AuthenticationStateProvider` ; confirmation d'e-mail et réinitialisation du mot de passe ; persistance des clés Data Protection en production ; rôles (Owner / agent humain).
## ADR-010 — Intégration Wuzapi (étape 2)
**Contexte :** un canal WhatsApp = une « instance » (utilisateur) Wuzapi ; l'API est vérifiée dans le dépôt Wuzapi (README, API.md, handlers).
**Décisions :**
- **Secrets dérivés, rien en base :** nom d'instance `a24-{channelId}` ; token et clé HMAC dérivés par HMAC-SHA256 du secret maître `Wuzapi:InstanceSecret` (32 caractères minimum). `Channel.ExternalId` ne contient que le nom d'instance. Changer le secret maître oblige à recréer les instances.
- **Webhook authentifié par HMAC par instance** (`x-hmac-signature`, SHA-256 hexadécimal du corps JSON brut) ; Wuzapi n'a pas de header personnalisé. `WEBHOOK_FORMAT=json` est obligatoire (le défaut de Wuzapi est « form »). La signature est vérifiée avant tout accès base ; le canal est ensuite retrouvé sans filtre de tenant (lecture seule) puis le tenant est fixé.
- **Enregistrement avant réponse :** l'événement est écrit en base (`InboundEvent`, unique par canal + `ExternalMessageId`) puis le webhook répond 200 ; pas de file en mémoire (perte possible au crash). Wuzapi rejoue 5 fois avec backoff si la réponse n'est pas 2xx : l'idempotence est indispensable. On stocke le message normalisé, pas le corps brut (médias volumineux ; Wuzapi lancé avec `-skipmedia`).
- **Filtrage :** groupes, diffusions, messages sortants (`IsFromMe`) et messages techniques sont écartés (200 renvoyé). Les médias sans texte sont conservés avec un texte vide.
- **Statut :** la vérité est `GET /session/status` (lu à la demande par la page) ; les événements `Connected`, `Disconnected`, `LoggedOut`, `PairSuccess` l'accélèrent. Abonnement limité aux événements utiles.
- **Jumelage par code (alternative au QR) :** `POST /session/pairphone` avec le numéro (chiffres seuls, indicatif inclus, validé et normalisé côté serveur : 8 à 15 chiffres). La session est démarrée au besoin, la demande est retentée 3 fois (connexion pas toujours prête). Le numéro saisi n'est jamais journalisé ni stocké.
- **Garde-fous d'envoi :** 20 envois par minute et par canal (en mémoire, singleton), indicateur « en train d'écrire » avec délai proportionnel au texte, aucun contenu de message dans les journaux.
- **Interface :** dans un circuit Blazor, un seul appel à la fois sur le DbContext et relecture forcée du canal (cache périmé). Tenant relu via `TenantAwareComponentBase`.
**Conséquences :** le DbContext d'un circuit est de longue durée, à surveiller en étape 3 (inbox temps réel). Le secret maître est critique : coffre de secrets en production. Casse exacte du JSON des webhooks à confirmer avec un vrai payload.
