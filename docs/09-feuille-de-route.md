# 09 — Feuille de route

> Remplace les étapes 5 à 7 de `03-implementation-plan.md`. Ordre fondé sur le risque : poser les fondations, valider l'agent tôt, puis construire la console. Chaque tâche livre un zip incrémental, buildable et testé (`dotnet build`, `dotnet test`). Identifiants de tâche : `LA-1`, `LB-2`… (pour ne pas les confondre avec A1 à A5 de l'authentification).

## Décisions de cadrage (validées)
- **Première version** : conversation + agent + escalade + tableau de bord ; commandes et paiements ensuite, sans changer les écrans prévus.
- **Canaux** : WhatsApp d'abord (Wuzapi en développement), abstraction multicanal propre dès le départ.
- **Session de conversation** : fenêtre de 24 h, unité du quota (ADR-022).
- **Paiement** : compte d'agrégateur propre à chaque entreprise (ADR-025).
- **Application mobile** : prévue, après la console.
- **Base de développement** : réinitialisée ; pas de condensation des migrations.

## Lot A — Fondations du domaine
Objectif : poser les bases ; aucun changement visible pour l'utilisateur, l'ancienne console continue de fonctionner.

| Tâche | Contenu | Dépend de |
|---|---|---|
| **LA-1** | Canal v2 : `ChannelKind` + `ChannelProvider`, contrat `IChannelConnector` v2 avec capacités, fabrique de canaux, adaptation de Wuzapi, migration | — |
| **LA-2** | `Customer` et `ChannelIdentity` (remplacent `Contact`), migration, adaptation minimale de l'inbox | LA-1 |
| **LA-3** | Message riche (`Kind`, auteur humain, message cité, métadonnées), `MessageAttachment`, `IMediaStorage` (système de fichiers), migration | LA-2 |
| **LA-4** | `BackgroundJob` + worker + gestionnaires par type ; `InboundEvent` devient `ExternalEvent` ; clé de sérialisation, déduplication | — |
| **LA-5** | `ConversationIngestService` (remplace le traitement actuel) : client, identité, conversation, **session de 24 h**, message, pièces jointes ; `UsageEvent` ; `TenantSubscription` minimal ; enchaînement des tâches | LA-2, LA-3, LA-4 |
| **LA-6** | Pipeline des pièces jointes : téléchargement via le connecteur, stockage, interfaces `ISpeechToText` et `IImageDescriber` (implémentations factices) | LA-3, LA-4, LA-5 |
| **LA-7** | Notifications durables, fil d'activité, `AgentSettings` (nom, actif, pause) | LA-5 |
| **LA-8** | `OutboundEmail` converge vers la file ; suite de tests de contrat des connecteurs ; mise à jour des documents | LA-4 à LA-7 |

**Critères d'acceptation du lot** : un message WhatsApp texte, une photo et un vocal de test arrivent, créent client, identité, conversation, session, message et pièces jointes stockées ; une 2e réception dans les 24 h ne recompte pas le quota ; un doublon de webhook est ignoré ; deux tâches de la même conversation ne s'exécutent jamais en parallèle ; l'ancienne console affiche toujours les conversations ; isolation par tenant testée sur chaque nouvelle table.

## Lot B — Agent texte (le cœur)
| Tâche | Contenu |
|---|---|
| **LB-1** | Clients LLM : OpenAI-compatible (OpenRouter en développement) et Anthropic ; contenus multimodaux ; 429, reprises, délais ; usage enregistré ; `FakeLlmClient` |
| **LB-2** | Registre d'outils (`IAgentTool`) ; outils `search_products`, `get_product`, `get_section`, `is_open_now`, `send_product_photos` |
| **LB-3** | Tour d'agent : regroupement, contrôles (agent actif, quota, cadence), prompt fixe, boucle, décision, envoi avec indicateur « écrit… », abandon si message plus récent ; `AgentRun`, `AgentToolCall` |
| **LB-4** | Escalade : outil `escalate`, motifs typés, message d'attente, `UnansweredQuestion`, notifications et fil d'activité |
| **LB-5** | Jeu de conversations de référence et banc de rejeu (modèle de développement et Claude) ; réglage du prompt |

**Critères** : l'agent répond en lisant la base ; hors base, il escalade et enregistre la question ; jamais de prix inventé ; un seul tour à la fois par conversation ; tokens et coût enregistrés ; le jeu de référence passe.

## Lot C — Console
Shell MudBlazor (barre latérale, thème issu des tokens), page Conversations (liste, filtres par canal, recherche, fil avec médias, saisie, pièces jointes, « Prendre en charge » / « Réactiver l'agent »), Fiche client (panneau latéral, note, commandes récentes). Découpage en tâches à l'ouverture du lot, avec les maquettes complètes.

## Lot D — Tableau de bord, notifications, quota, équipe
File « conversations en attente » avec délais et prise en charge ; cartes du jour avec comparaison à la veille ; activité sur 24 h agent/humain ; activité récente ; cloche ; SMS hors ligne (fournisseur à choisir) ; quota du mois, alertes 80 % et 100 %, « Demander une recharge » ; pause globale de l'agent ; inviter un membre, rôles minimaux.

## Lot E — Vocaux et images
Transcription (`ISpeechToText` réel), compréhension d'image (envoi de la photo au modèle ou `IImageDescriber`), recherche de produits « comme celle-ci », gestion des échecs (l'agent le dit et escalade), coûts dans le registre d'usage.

## Lot F — Commerce et paiements (version 2)
Commandes et devis (numérotation, lignes avec instantané), outils `create_quote`, `create_order`, `get_order_status`, écrans Commandes et Paiements, comptes d'agrégateur de l'entreprise, page publique de paiement, webhook de paiement idempotent, confirmation automatique, expiration des paiements.

## Lot G — Canaux supplémentaires
Telegram, puis Messenger et Instagram (validation d'application Meta à lancer en avance), e-mail ; connecteur WhatsApp officiel. Chaque canal = un connecteur et sa suite de contrat.

## Après
API d'authentification par jeton et notifications push pour l'application mobile ; facturation en ligne des forfaits ; fusion de clients.

## Questions ouvertes
Fournisseur SMS (avant le Lot D) ; maquettes des écrans restants (avant les Lots C et F) ; langues orales des clients (avant le Lot E) ; choix de la technologie mobile (avant l'API mobile).
