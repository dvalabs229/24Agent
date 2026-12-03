# 01 — Architecture

> **Refonte (décembre 2026) :** l'architecture cible est décrite dans `07-architecture-cible.md` ; ce document décrit l'état avant refonte.

> Statut : MVP. Document vivant, à mettre à jour à chaque décision structurante (voir `04-decisions.md`).

## Principes

1. **Monolithe modulaire** ASP.NET Core, un seul déploiement. Découpable plus tard, pas avant d'en avoir besoin.
2. **Le LLM propose, le code exécute.** Prix, stocks et actions viennent toujours de données structurées validées côté serveur.
3. **Multi-tenant dès le premier jour.** Chaque ligne appartenant à un client porte un `TenantId`.
4. **Les fournisseurs externes sont derrière des interfaces** : canal, LLM, embeddings (et paiement plus tard).
5. **Pages Blazor fines.** La logique vit dans `Application`.

## Structure de la solution

```
src/
  DvaLabs.Agent24.Domain          Entités, règles métier, aucune dépendance
  DvaLabs.Agent24.Application     Cas d'usage + interfaces (IChannelConnector, ILlmClient, IEmbeddingGenerator)
  DvaLabs.Agent24.Infrastructure  EF Core/Postgres, Wuzapi, clients LLM/embeddings
  DvaLabs.Agent24.Web             Blazor Server + endpoints webhook + hôte du worker
tests/
  DvaLabs.Agent24.Domain.Tests    (puis Application.Tests, Infrastructure.Tests)
```

Dépendances : `Web → Infrastructure → Application → Domain`.

## Flux d'un message entrant

```
Wuzapi ──webhook──▶ API (/webhooks/wuzapi/{channelId})
                      │ 1. vérifie la signature HMAC de l'instance (x-hmac-signature)
                      │ 2. enregistre l'événement normalisé (InboundEvent, idempotent sur ExternalMessageId)
                      │ 3. répond 200 immédiatement
                      ▼
               Outbox (table Postgres)
                      ▼
            Worker (BackgroundService)
              - verrou : 1 traitement à la fois par conversation
              - si Mode != Agent → ne répond pas
              - construit le contexte : prompt fixe + historique ; lit l'entreprise par outils (IKnowledgeReader)
              - ILlmClient.CompleteAsync (tool calling)
              - exécute les outils (validés côté serveur)
              - IChannelConnector.SendTextAsync
              - enregistre le message + l'usage en tokens
                      ▼
              SignalR ──▶ inbox du responsable (temps réel)
```

## Multi-tenant

- Base partagée, `TenantId` sur toute entité métier (`TenantEntity`).
- EF Core : query filter global sur `TenantId` à partir d'un `ITenantContext` résolu depuis l'utilisateur connecté (ou le canal pour les webhooks).
- Filet de sécurité : Row Level Security PostgreSQL (étape ultérieure).
- Les accès « système » (worker) doivent définir explicitement le tenant ; jamais de requête sans filtre par défaut.

## Canal WhatsApp (Wuzapi)

- Wuzapi tourne en conteneur annexe ; une instance (session) par canal, token et clé HMAC dérivés d'un secret maître (voir ADR-010).
- `WuzapiChannelConnector : IChannelConnector` est le seul code qui connaît Wuzapi.
- Garde-fous : réponses aux messages entrants uniquement, plafond d'envois/minute, petit délai de « frappe », numéro dédié conseillé.
- Passage prévu à l'API Cloud officielle : second connecteur, aucun impact ailleurs.

## Base de connaissance

- **Deux sources de vérité en tables** (ADR-012) : le **catalogue** (produits et services : prix, disponibilité, stock facultatif) et les **paramètres** de l'entreprise (identité, ton, devise, fuseau, livraison, paiement, politiques, règles, horaires, questions fréquentes). Saisis dans l'application ; une modification = un `UPDATE`.
- **Pas de fiche stockée à part, pas de versionnement** : chaque information existe à un seul endroit.
- **L'agent lit par outils** (`IKnowledgeReader`) : `search_products`, `get_product`, `get_section`, `is_open_now`. Prix et stock lus en direct ; les horaires et les dates sont calculés par le code.
- **Embeddings et pgvector reportés** (ADR-005 amendée) : le contrat `IEmbeddingGenerator` reste disponible, non utilisé au MVP.

## Agent

- Prompt système stable en premier, contexte variable à la fin (compatible prompt caching). Contenu fixe minimal : identité de l'entreprise en une phrase, ton, règles, liste des sections disponibles. Le reste est lu par outils.
- Question sans réponse : l'agent escalade **et enregistre la question**, pour que l'entreprise complète ses informations.
- Modes de conversation : `Agent`, `Human`, `Paused`. Un message envoyé par le responsable bascule en `Human`.
- Escalade (`NeedsAttention`) : question hors base, demande d'un humain, ton tendu.
- Limites : plafond de tokens par tenant, suivi du coût par message.

## Sécurité (socle)

- ASP.NET Core Identity ; autorisation par policies (rôles Owner / Agent humain).
- Secrets : Codespaces secrets / user-secrets en dev, coffre de secrets en prod. Jamais dans le dépôt.
- Webhooks authentifiés ; entrées validées ; journaux sans contenu de conversation sensible.
- Données personnelles : rétention configurable, suppression d'un contact sur demande.

## Environnements

- Dev : GitHub Codespaces, `docker-compose.dev.yml` (PostgreSQL+pgvector, Wuzapi). LLM : OpenRouter (modèle gratuit). Données fictives uniquement.
- Prod : à définir (hébergement proche des utilisateurs). LLM : Claude. Embeddings : Voyage AI.
