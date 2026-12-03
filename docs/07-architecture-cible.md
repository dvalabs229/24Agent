# 07 — Architecture cible

> Complète `01-architecture.md` (état avant refonte). Décisions : ADR-017 à ADR-025. Conventions conservées : monolithe modulaire (ADR-001), Domain → Application → Infrastructure → Web, tenant par colonne (ADR-006).

## Principes
1. **Le cœur ne connaît ni fournisseur ni canal précis** : tout passe par des interfaces d'`Application` (canal, LLM, stockage, SMS, paiement).
2. **Ajouter sans réécrire** : un canal = un connecteur ; un outil d'agent = un `IAgentTool` ; un type de tâche = un gestionnaire.
3. **Le modèle propose, le code décide** (prix, remises, totaux, stock, paiement).
4. **Tout travail asynchrone est durable** : un webhook enregistre puis répond ; le reste passe par la file de tâches, avec reprise.
5. **Le tenant est explicite** : toute tâche de fond fixe son tenant avant de toucher aux données.
6. **Rien de sensible dans les journaux** : ni contenu de message, ni code, ni jeton.

## Modules et dépendances
Modules logiques (dossiers et espaces de noms, pas de projets séparés) : **Identité** (fait), **Tenancy** (fait), **Canaux**, **Conversations** (clients, identités, fils, sessions, messages, médias), **Catalogue** et **Connaissance** (paramètres, FAQ, horaires), **Agent**, **Notifications et activité**, **Usage et forfaits**, **Commerce** (commandes, devis, paiements), **Plateforme** (file de tâches, stockage de médias, e-mail, SMS), **Tableau de bord** (lectures).
Règle : un module n'accède pas aux tables d'un autre ; il passe par une interface d'`Application` ou par un événement du fil d'activité.

## Flux entrant
1. Webhook du fournisseur → **vérification de signature** → enregistrement brut dans `ExternalEvent` (unique par source et identifiant externe) → réponse 200 immédiate.
2. Tâche `ProcessExternalEvent` : le connecteur du canal **normalise** l'événement (`InboundChannelEvent`, pièces jointes par référence).
3. `ConversationIngestService` (une transaction) : trouve ou crée `Customer` + `ChannelIdentity`, la `Conversation`, ouvre ou prolonge la `ConversationSession` (compte au quota à l'ouverture), crée le `Message` et ses `MessageAttachment`.
4. Après validation : mise à jour en direct de l'interface (`InboxNotifier`) ; tâches `ProcessAttachment` (téléchargement, stockage, transcription ou description) ; tâche `AgentTurn` si l'agent peut répondre.
5. Les accusés (livré, lu) mettent à jour le statut des messages sortants.

## Tour d'agent
Tâche `AgentTurn`, **sérialisée par conversation** :
1. **Regroupement** : attendre quelques secondes après le dernier message entrant (un client en envoie souvent plusieurs d'affilée).
2. **Contrôles avant tout coût** : agent actif (global et canal), mode agent, quota restant, cadence maximale par identité.
3. **Contexte** : prompt fixe (identité de l'entreprise, ton, règles, liste des sections lisibles ; partie stable en premier pour le cache), derniers messages (texte + transcriptions + descriptions d'images), fiche client résumée, état de la session.
4. **Boucle** : appel `ILlmClient` avec les outils du registre ; exécution des appels d'outils dans le tenant courant ; 6 itérations au plus.
5. **Décision** : répondre (indicateur « écrit… », envoi par le service d'envoi), escalader (motif typé + notification + question sans réponse enregistrée), ou rester silencieux.
6. **Avant l'envoi** : si un message plus récent est arrivé, abandonner et relancer un tour.
7. **Trace** : `AgentRun`, `AgentToolCall`, `UsageEvent` (tokens, coût estimé).
Outils prévus : `search_products`, `get_product`, `send_product_photos`, `get_section`, `is_open_now`, `escalate` (Lot B) ; `create_quote`, `create_order`, `send_payment_link`, `get_order_status` (Lot F).

## Flux sortant
Un seul `OutboundMessageService` pour l'agent et les humains : enregistre le message (état en attente), vérifie les règles du canal (cadence, fenêtre de 24 h via les capacités), appelle le connecteur, met à jour l'état, notifie l'interface. Un message envoyé par un humain applique `TakeOver()` ; un message envoyé depuis le téléphone du propriétaire (`IsFromMe`) aussi.

## Médias
`IMediaStorage` : système de fichiers en développement, stockage compatible S3 en production. Pas d'accès public : lecture par URL signée de courte durée. Liste blanche de types MIME, taille maximale par type, nom de fichier jamais utilisé comme chemin. Transcription : `ISpeechToText` ; compréhension d'image : parties de contenu image dans `ILlmClient` ou `IImageDescriber`. Rétention configurable ; suppression d'un client = suppression de ses médias.

## Temps réel, présence, notifications
- `InboxNotifier` (en mémoire, par tenant) pour la mise à jour en direct de l'interface ; une instance de l'application pour commencer ; évolution : LISTEN/NOTIFY PostgreSQL.
- **Présence** = abonnement actif au notifier : choisit entre cloche et SMS.
- Notifications durables (`Notification`, `NotificationDelivery`) : cloche, SMS après délai sans lecture, push plus tard. Alerte « attente supérieure à N minutes » par tâche planifiée.

## Quota et usage
`UsageEvent` en ajout seul est la seule source du quota et des coûts. Le quota du mois = sessions comptées dans la période + recharges accordées. Seuils 80 % et 100 % → notifications. Au-delà, l'agent se tait et la conversation est signalée.

## Sécurité
- Isolation par tenant : filtres globaux EF, tâches de fond qui fixent le tenant, tests d'isolation sur chaque nouvelle table.
- **Entrées du client = données non fiables** : jamais exécutées, jamais interprétées comme des consignes ; les outils sont bornés au tenant et à la conversation.
- Identifiants de fournisseurs (canaux, paiements, SMS) chiffrés au repos (Data Protection), jamais journalisés.
- Webhooks : signature vérifiée, idempotence, 200 rapide.
- Page publique de paiement : jeton signé, expirant, sans donnée superflue.
- Limites de cadence par IP, par identité de canal et par tenant (coût LLM).
- Conformité : durée de conservation et suppression des données clients à cadrer avec les CGU et la politique de confidentialité.

## Observabilité
Journaux structurés sans contenu ; `AgentRun` consultable pour comprendre une réponse ; indicateurs : latence de réponse, taux d'escalade, tokens par session, files de tâches en retard. `/health` couvre base, file de tâches et connecteurs.

## Interface
Console MudBlazor (ADR-016) avec routage interactif global ; pages d'authentification en rendu statique. Barre latérale : Tableau de bord, Conversations, Commandes, Paiements, Catalogue, Clients, Paramètres. Un point d'extension de menu par module pour ajouter les fonctions sans toucher au shell.

## Tests
- **Domaine et Application** : tests unitaires (SQLite en mémoire pour les services, comme aujourd'hui).
- **Contrats de connecteur** : une suite commune que chaque connecteur doit passer.
- **Agent** : `FakeLlmClient` scripté + **jeu de conversations de référence** rejoué sur le modèle réel avant chaque changement de prompt ou de modèle.
- **File de tâches** : la prise de tâche `FOR UPDATE SKIP LOCKED` ne se teste pas sur SQLite ; prévoir une catégorie de tests sur PostgreSQL réel (conteneur) exécutée sur Codespaces et en intégration continue.
- **Bout en bout** : `WebApplicationFactory` pour les parcours d'interface et les webhooks.

## Déploiement et échelle
Une instance applicative et une base PostgreSQL pour commencer. Le seul état en mémoire est `InboxNotifier` (voir sortie de secours ci-dessus) ; la file de tâches et les verrous sont en base, donc une deuxième instance reste possible plus tard.
