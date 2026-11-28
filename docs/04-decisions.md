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
