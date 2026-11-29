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

## ADR-005 — Embeddings (amendée : reportés)
**Décision d'origine :** `IEmbeddingGenerator`, Voyage AI en dev et en prod (même modèle), vecteurs dans pgvector.
**Amendement (étape 4) :** les embeddings sont **reportés**, pas abandonnés. Pour le MVP, la connaissance de l'entreprise tient dans des tables lues par outils (ADR-012) : pas de découpage de textes, pas de fournisseur d'embeddings, pas de ré-indexation. Le contrat `IEmbeddingGenerator` et les options Voyage restent dans le code, inutilisés. À reconsidérer si un client a un volume de texte trop grand pour des tables et la recherche plein texte de PostgreSQL. Si on y revient : modèle et dimension stockés par morceau, changement de modèle = ré-indexation complète.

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

## ADR-011 — Boîte de réception : traitement des événements, temps réel, envoi (étape 3)
**Contexte :** le webhook ne fait qu'enregistrer l'événement (ADR-010). Il faut en tirer des conversations, les afficher en direct et permettre l'envoi manuel.
**Décisions :**
- **Worker par sondage de l'outbox** : `InboundEventWorker` lit toutes les secondes les événements non traités (sans filtre de tenant : il n'y a pas d'utilisateur), du plus ancien au plus récent, et traite chacun dans **son propre scope** avec le tenant de l'événement. Un événement = une transaction (contact + conversation + message + `ProcessedAt`) : tout ou rien, et rejouable sans doublon. Un échec est compté (`Attempts`) ; après 5 tentatives l'événement est abandonné avec la cause (type d'erreur seulement). Pause de 5 s après un échec pour ne pas épuiser les tentatives pendant une panne passagère. Contenu illisible ou canal disparu : abandon immédiat.
- **Un seul worker** : pas de verrouillage entre instances. Plusieurs serveurs imposeront `SELECT ... FOR UPDATE SKIP LOCKED` ou une file dédiée.
- **Temps réel en mémoire** : `IInboxNotifier` (abonnement par tenant). Les pages s'abonnent et relisent à la notification ; les gestionnaires reviennent immédiatement. Valable pour un seul serveur ; ensuite LISTEN/NOTIFY PostgreSQL ou Redis.
- **Un scope par appel dans les circuits Blazor** (`TenantAwareComponentBase.InboxAsync`) : un DbContext par opération et le tenant fixé, donc aucun accès concurrent entre une notification et une action de l'utilisateur (le DbContext long du circuit relevé dans ADR-010 reste valable pour la page Canaux, pas pour l'inbox).
- **Envoi manuel** : message enregistré en attente, puis envoyé via `IChannelConnector`, puis marqué envoyé ou échoué ; l'envoi n'est pas annulé si l'utilisateur quitte la page. La réponse du responsable passe la conversation en `Human` (l'agent se tait), conformément à la règle métier.
- **Ordre des messages** : par `CreatedAt` puis `Id`. `CreatedAt` reprend l'horodatage du canal pour les messages entrants (un retard de traitement ne fausse pas l'ordre).
- **Affichage des heures** : fuseau de configuration `Ui:TimeZone` (Africa/Lagos par défaut), à remplacer par un fuseau par tenant. **Remplacé au 4b** par le fuseau de l'entreprise (ADR-014).
- **Tests sous SQLite** : les `DateTimeOffset` y sont stockés en entier (convertisseur appliqué uniquement avec ce fournisseur) pour pouvoir les trier ; PostgreSQL garde `timestamptz`.
**Conséquences :** latence d'affichage ≤ 1 s environ ; médias non gérés (message vide, « Pièce jointe ») ; l'agent (étape 5) se branchera sur le même traitement après la création du message.

## ADR-012 — Connaissance de l'entreprise : tables lues par outils, une seule source de vérité (étape 4)
**Contexte :** pour répondre, l'agent doit connaître l'entreprise : informations générales peu changeantes (à propos, politiques, FAQ) et informations dynamiques (produits, prix, stock, horaires). Les embeddings ont été écartés pour le MVP (ADR-005 amendée) : recherche par similarité non déterministe, complexité, et un passage pertinent non remonté ne se voit pas. Une fiche texte unique lue en entier fait exploser le coût dès qu'elle grossit. L'entreprise est accompagnée par DVA Labs pour remplir sa base : la saisie guidée n'est pas un risque du MVP.
**Décisions :**
- **Deux sources de vérité en tables, saisies dans l'application :** le **catalogue** (produits et services) et les **paramètres** (identité, ton, devise, fuseau, livraison, paiement, politiques, règles, horaires, questions fréquentes). Une modification = un `UPDATE`.
- **Pas de table « fiche entreprise » ni de versionnement.** Une fiche stockée copierait des informations déjà présentes : le jour où un chemin de code oublie de la mettre à jour (import, correction directe, bug), l'agent annonce un faux prix. La « fiche » est ce que l'agent lit dans les tables au moment de répondre. Un cache mémoire vidé à l'enregistrement pourra être ajouté si la lecture devient lente, sans changer la structure. Un historique des informations lues par l'agent pourra être enregistré avec chaque réponse si on a besoin de comprendre une mauvaise réponse.
- **Prix et stock ne sont jamais recopiés dans un texte** (FAQ, description) : lus en direct dans le catalogue.
- **Pas de variantes.** Un produit décliné (pointures, couleurs) = autant de lignes de catalogue ; le nom du produit sert à retrouver la bonne. Quantité de stock facultative (un service n'a pas de stock suivi).
- **Lecture par outils via `IKnowledgeReader`**, interface unique réutilisée par tous les outils (`search_products`, `get_product`, `get_section`, `is_open_now`). Les horaires et les dates sont calculés par le code, jamais par le modèle. Chaque appel d'outil est une requête de plus au modèle (délai, tokens) : le coût à surveiller vient du nombre d'allers-retours autant que de la taille du contexte.
- **Prompt minimal fixe** : identité en une phrase, ton, règles, liste des sections disponibles. C'est la seule partie imposée au modèle, parce qu'il doit la respecter à chaque réponse sans avoir à la demander. Le reste est lu à la demande.
**Risque principal :** un modèle faible (Nemotron en dev) peut ne pas appeler l'outil et répondre de tête, donc inventer ; Claude le fait moins, sans garantie. Réponse : le jeu de conversations de référence (étape 5) mesure ce comportement sur les deux modèles ; si besoin, les deux ou trois informations les plus demandées passent dans le prompt fixe.
**Conséquences :** étape 4 allégée (pas de fournisseur d'embeddings) ; l'entité `KnowledgeItem` du MVP initial est remplacée par le catalogue et les paramètres (retiré au zip 4a) ; le fuseau horaire devient un paramètre de l'entreprise et remplace `Ui:TimeZone` ; la question restée sans réponse est enregistrée à l'escalade pour que l'entreprise complète ses informations (étape 5).

## ADR-013 — Catalogue : recherche, archivage, prix (étape 4a)
**Contexte :** premier morceau de la connaissance de l'entreprise (ADR-012). L'agent doit retrouver un article à partir d'un mot du client (« chaussures noires »), et ne jamais afficher un prix ou un stock périmé.
**Décisions :**
- **Recherche par clé normalisée** : `CatalogItem.SearchKey` (nom + catégorie + description, minuscules, accents retirés) est dérivée et tenue à jour par l'entité elle-même (aucun autre chemin d'écriture). Chaque mot de la requête doit y apparaître (`LIKE`/`strpos`). Pas d'extension PostgreSQL `unaccent` ni de dépendance à ICU : la table d'accents est dans le code. Même requête sous SQLite (tests) et PostgreSQL.
- **Racine simple des mots** : un « s » ou « x » final puis un « e » final sont retirés des mots de la requête (« noires » retrouve « noire »). Heuristique pour le français, pas un lemmatiseur ; les lettres isolées (élisions) sont ignorées. Pas de liste de mots vides : les outils de l'agent demanderont des mots-clés courts.
- **Les articles indisponibles restent trouvables** (`InStock = false`) pour que l'agent réponde « plus disponible » plutôt que « inconnu ». Les articles archivés ne sont jamais renvoyés.
- **Archivage, pas de suppression** : les futurs devis et commandes référenceront l'article.
- **Prix en `decimal(18,2)`** avec une devise par article (défaut `XOF`, qui deviendra le défaut de l'entreprise au 4b). Pas de calcul monétaire dans le modèle de langage.
- **`InStock` calculé**, jamais stocké ; le stock à 0 ne désactive pas l'article tout seul.
- **Un seul chemin de lecture** : l'écran et l'agent passent par les mêmes requêtes (`CatalogQueries`) : mêmes règles de recherche et de tri.
**Limites connues :** recherche « contient » sans index (suffisant pour quelques milliers d'articles par entreprise) ; au-delà, plein texte PostgreSQL (`tsvector`) en remplaçant `SearchKey` sans changer les interfaces. Pas de tolérance aux fautes de frappe.

## ADR-014 — Paramètres de l'entreprise : profil, horaires, FAQ, fuseau (étape 4b)
**Contexte :** deuxième source de vérité de l'agent après le catalogue (ADR-012). Il faut des informations saisies par l'entreprise, lues par l'agent sans invention, et un fuseau horaire qui sert à la fois à « est-ce ouvert ? » et à l'affichage des heures.
**Décisions :**
- **Un profil par entreprise, créé à la première sauvegarde.** Sans ligne, la lecture renvoie des valeurs par défaut (devise `XOF`, fuseau `Africa/Lagos`) : l'inscription n'est pas touchée et les entreprises existantes n'ont pas à être rattrapées. Une section jamais enregistrée reste « à remplir » pour l'agent, même si le formulaire propose le nom du compte. Deux premières sauvegardes simultanées : l'index unique sur `TenantId` en refuse une, la seconde relit le profil et réessaie une fois.
- **Chaque écran n'enregistre que sa section** (entreprise, ton et règles, livraison, paiement, politiques). La saisie est validée avant toute modification : un échec ne laisse jamais le profil à moitié changé. Les messages d'erreur du domaine sont écrits pour l'écran.
- **Limites de longueur par champ**, plus courtes pour ce qui est lu à chaque réponse (présentation, ton, règles) : elles bornent le coût en tokens.
- **Horaires : une ligne par plage**, en minutes depuis minuit (0 à 1440). `24:00` existe parce qu'un `TimeOnly` ne sait pas représenter la fin de journée et que « ouvert jusqu'à minuit » est courant. Pas de plage qui passe minuit : deux plages. Chevauchement et début ≥ fin refusés ; quatre plages au maximum par jour. La semaine est enregistrée d'un bloc (tout remplacer dans une transaction) : une plage invalide ne change rien.
- **Horaires jamais saisis = « inconnu », pas « fermé ».** L'agent ne dit alors ni ouvert ni fermé, plutôt que d'inventer. Conséquence assumée : une entreprise qui veut dire « fermée toute la semaine » ne le peut pas par les horaires.
- **Calcul par le code, jamais par le modèle** : `OpeningSchedule` est un calcul pur (instant et fuseau fournis, heure d'été comprise) ; la fermeture fusionne les plages qui se touchent à minuit (18:00–24:00 puis 00:00–02:00 = fermeture à 02:00). L'instant est injectable pour les tests.
- **Fuseau choisi dans une liste courte** (`CompanyTimeZones`, identifiants IANA, validée côté serveur) plutôt que les 400 fuseaux du système : le résultat ne dépend pas de la machine. Sous Windows, les identifiants IANA ne sont pas garantis : hors périmètre (déploiement Linux).
- **Questions fréquentes** : 50 au maximum par entreprise (l'agent peut lire la liste entière), ordre choisi par l'entreprise et renuméroté à chaque déplacement. Pas de prix ni de stock dans les réponses (ADR-012).
- **Lecture** : `IKnowledgeReader` expose les sections par des clés stables (`about`, `tone`, `rules`, `delivery`, `payment`, `policies`, `hours`, `faq`). Le texte est mis en forme par le code ; une section vide renvoie « sans contenu », pas une erreur, pour que l'agent escalade au lieu d'inventer (étape 5).
- **Affichage des heures dans le fuseau de l'entreprise** : `Ui:TimeZone` est supprimé. `UiClock` est un service par circuit Blazor, chargé une fois par la première page (`TenantAwareComponentBase`) et mis à jour à l'enregistrement du fuseau. Si le chargement échoue, le fuseau par défaut s'applique et le chargement est retenté à la page suivante.
- **Devise** : celle du profil est proposée dans le formulaire de création d'article. Changer la devise de l'entreprise ne convertit rien et ne modifie pas les articles existants (pas de calcul monétaire hors du code, ADR-013).
**Limites connues :** pas de jours fériés ni d'exceptions d'horaires ; une autre session déjà ouverte garde l'ancien fuseau jusqu'au rechargement ; la liste de fuseaux est courte (à étendre à la demande d'un client) ; le Maroc change d'heure pendant le ramadan, ce qui dépend de la base de fuseaux de la machine.
