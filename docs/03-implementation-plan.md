# 03 — Plan d'implémentation du MVP

Chaque étape livre un zip incrémental, buildable et testé (`dotnet build`, `dotnet test`).

| # | Étape | Critères d'acceptation |
|---|---|---|
| 0 | **Initialisation** ✅ | Le build passe ; `dotnet test` vert ; `/health` répond 200 ; la page d'accueil s'affiche ; Postgres et Wuzapi démarrent via compose |
| 1 | **Auth + tenants + onboarding** ✅ | Inscription crée Tenant + Owner ; connexion/déconnexion ; toutes les requêtes filtrées par tenant (test d'isolation) |
| 2 | **Connexion WhatsApp (Wuzapi)** ✅ | QR code affiché dans l'app ; statut Connected/Disconnected mis à jour ; reconnexion possible ; webhook authentifié (HMAC) qui répond 200 et enregistre l'événement de façon idempotente (`InboundEvent`). Validé sur Codespaces : numéro connecté. |
| 3 | **Inbox** ✅ | Création de Contact / Conversation / Message à partir des `InboundEvent` non traités ; réception en temps réel ; envoi manuel ; doublons ignorés ; mobile. Validé sur Codespaces : messages reçus et envoyés quasi instantanément. |
| 4a | **Catalogue** ✅ | Produits et services propres à l'entreprise (une ligne chacun, pas de variantes) : ajout, modification, recherche, interrupteur « disponible », stock facultatif ; isolation par tenant testée ; lecture via `IKnowledgeReader` (recherche et détail) |
| 4b | **Paramètres de l'entreprise** ✅ | Fiche d'identité, ton, devise, fuseau, livraison, paiement, politiques, règles « ne jamais promettre » ; horaires par jour ; questions fréquentes ; écrans mobiles par section avec Enregistrer ; lecture via `IKnowledgeReader` (sections, horaires, ouverture à un instant donné) ; le fuseau de l'entreprise remplace `Ui:TimeZone` |
| 5 | **Agent** *(remplacé par les Lots A à D de `09-feuille-de-route.md`)* | Réponse automatique en lisant l'entreprise par outils (`IKnowledgeReader`) ; hors base ⇒ escalade **et enregistrement de la question sans réponse** ; pas d'invention ; un seul traitement par conversation ; usage tokens enregistré ; 429/retries gérés ; jeu de conversations de référence rejoué sur Nemotron et Claude |
| 6 | **Prise de main + alertes + push** *(remplacé par le Lot D)* | Message du responsable ⇒ agent muet ; alerte visible et notifiée ; notifications push **via l'application mobile native** (PWA abandonnée, ADR-002 amendée) ; repli si push indisponible |
| 7 | **Journal, limites, coûts** *(remplacé par les Lots A et D)* | Audit des actions ; plafond d'usage par tenant ; coût LLM par tenant visible |

## Suivi de l'étape 2 (Wuzapi)

Livré : appairage par QR code **et** par code de jumelage (`/session/pairphone`), `WuzapiClient`, `WuzapiChannelConnector`, `WuzapiChannelSessionService`, endpoint `POST /webhooks/wuzapi/{channelId}`, entité `InboundEvent` (+ migration `AddInboundEvent` à générer), page `/channels`, 70 tests environ.
Reste à valider sur Codespaces : build et tests verts ; migration générée ; QR affiché et scanné avec un numéro de test (✅ QR affiché) ; jumelage par code testé avec un vrai téléphone ; premier webhook réel reçu (vérifier la casse du JSON) ; `host.docker.internal` joignable depuis le conteneur Wuzapi ; image `asternic/wuzapi:latest` confirmée.
Hors périmètre de l'étape 2 (voulu) : création des Contact / Conversation / Message (étape 3), envoi depuis l'inbox (étape 3), prise de main sur message sortant du téléphone `IsFromMe` (étape 6).

## Cadrage de l'étape 4 (décidé en discussion, aucun code écrit)

**Principe.** L'agent lit les informations de l'entreprise dans les tables, par outils, au moment de répondre. Pas d'embeddings, pas de « fiche » stockée à part, pas de versionnement : chaque information existe à un seul endroit (voir ADR-005 amendée et ADR-012).

**Deux sources de vérité, jamais recopiées l'une dans l'autre :**
- **Catalogue** : produits et services (nom, description, produit ou service, catégorie facultative, prix, devise, disponible oui/non, stock facultatif). Un produit à plusieurs pointures ou couleurs = autant de lignes (« Nike Air noire, 42 »), le nom sert à retrouver la bonne.
- **Paramètres** : identité et à propos, ton, devise, fuseau, livraison, paiement, politiques, règles « ne jamais promettre », horaires par jour, questions fréquentes.

**Lecture par l'agent.** Une interface unique `IKnowledgeReader` (Application), utilisée par les outils : `search_products`, `get_product`, `get_section`, `is_open_now` (le code calcule, le modèle ne fait jamais le calcul des dates), plus `escalate` à l'étape 5. Prix et stock sont lus en direct, jamais écrits dans un texte.

**Prompt minimal fixe** (quelques centaines de tokens, lu dans les paramètres au moment de répondre) : qui est l'entreprise en une phrase, le ton, les règles, la liste des sections disponibles (pour que le modèle sache quoi demander). Partie stable en premier (prompt caching).

**Mesure avant d'optimiser.** On démarre tout par outils. Au moment de l'agent, le jeu de conversations de référence est rejoué sur Nemotron et sur Claude. Si un modèle saute des lectures et répond de tête, on déplace dans le prompt les deux ou trois informations les plus demandées : un réglage, pas une refonte.

**Découpage en deux zips** : 4a catalogue complet (tables, migration, écrans, lecture, tests), puis 4b paramètres.

**Hors périmètre (voulu)** : variantes, embeddings, recherche sémantique, import assisté de contenu, historique des modifications, copie stockée de la fiche. Si le catalogue d'un client devient très gros, `search_products` passera d'abord à la recherche plein texte de PostgreSQL.

## Suivi de l'étape 4a (Catalogue)

Livré : `CatalogItem` (+ `SearchText`, enum `CatalogItemKind`), `ICatalogService` / `CatalogService` (liste paginée avec recherche, création, modification, interrupteur « disponible », archivage), `IKnowledgeReader` / `KnowledgeReader` (`SearchProductsAsync`, `GetProductAsync`), `MoneyFormat`, pages `/catalog` et `/catalog/new` · `/catalog/{id}` (mobile d'abord), onglet « Catalogue », migration `AddCatalog` (écrite à la main ; supprime `KnowledgeItems`), suppression de `KnowledgeItem`.
À valider sur Codespaces : build et tests verts ; `dotnet ef migrations has-pending-model-changes` ne signale rien ; ajouter, modifier, rechercher et archiver un article depuis un téléphone ; l'interrupteur « disponible » ; recherche « noires » qui retrouve « noire » et « creme » qui retrouve « Crème ».
Hors périmètre (voulu) : import de produits, photos, variantes, ajustement du stock par commande (étapes ultérieures), catégories gérées en table, tri personnalisé.

## Suivi de l'étape 4b (Paramètres de l'entreprise)

Livré en deux zips.
**4b-1 (backend)** : `CompanyProfile`, `OpeningHours`, `FaqEntry` (+ `CompanyTimeZones`, `OpeningSchedule`, `TimeOfDayText`), `ICompanySettingsService` / `CompanySettingsService`, `IKnowledgeReader` étendu (`ListSectionsAsync`, `GetSectionAsync`, `GetOpeningStatusAsync`), migration `AddCompanySettings` (écrite à la main), tests.
**4b-2 (écrans)** : onglet « Paramètres » et pages `/settings` (liste des sections avec l'état Rempli / À remplir), `/settings/company`, `/settings/tone`, `/settings/text/{delivery|payment|policies}`, `/settings/hours`, `/settings/faq` (mobile d'abord, un bouton Enregistrer par écran) ; `UiClock` par circuit qui suit le fuseau de l'entreprise (`Ui:TimeZone` supprimé de `appsettings.json`) ; devise de l'entreprise reprise par le formulaire de création d'article ; `LocalTimeFormat` et `OpeningRangeInput` (logique des écrans, testée) ; ADR-014.
À valider sur Codespaces : build et tests verts ; `dotnet ef migrations has-pending-model-changes` ne signale rien ; depuis un téléphone, remplir chaque section et voir « Rempli » dans la liste ; saisir des horaires avec deux plages le même jour, une plage jusqu'à `24:00` et un message d'erreur clair sur un chevauchement ; ajouter, modifier, monter, descendre et supprimer une question fréquente ; changer le fuseau (par exemple `Europe/Paris`) et voir l'heure des conversations suivre après un nouvel affichage de l'inbox ; la devise choisie apparaît par défaut dans « Nouvel article ».
Hors périmètre (voulu) : jours fériés et exceptions d'horaires, plages qui passent minuit en une seule saisie, fuseaux hors liste, aperçu « l'agent lirait ceci », historique des modifications.
Limite connue : le fuseau est lu une fois par circuit ; une autre session déjà ouverte garde l'ancien fuseau jusqu'au rechargement de la page.

## Suivi de l'étape 3 (Inbox)

Livré : `InboundEventWorker` (BackgroundService, sonde toutes les secondes) + `InboundEventProcessor` (un scope et une transaction par événement, 5 tentatives puis abandon avec la cause), `InboxService` (liste, détail, messages, non lus, envoi manuel), `InboxNotifier` (temps réel en mémoire par tenant), pages `/inbox` et `/inbox/{id}` (mobile d'abord), navigation, fuseau d'affichage (`Ui:TimeZone`, remplacé au 4b par le fuseau de l'entreprise), migration `AddInboxFoundations` à générer.
À valider sur Codespaces : un message reçu sur le numéro connecté apparaît dans `/inbox` en moins de 2 s sans recharger ; la réponse envoyée depuis l'app arrive sur le téléphone du client ; la conversation passe en « Pris en main ».
Hors périmètre (voulu) : médias (affichés comme « Pièce jointe »), recherche et filtres, réactivation de l'agent (étape 6), notifications push (étape 6), pagination des anciens messages.

## Hors MVP (itérations suivantes)

Commandes/devis/factures, paiements (MoMo, Stripe…), rendez-vous, génération d'images/vidéos, canaux supplémentaires, connecteur WhatsApp officiel.

## Jeu de conversations de référence (à partir de l'étape 5)

20–30 cas rejoués sur Nemotron puis Claude avant chaque bascule : question de prix, hors sujet, client énervé, demande d'humain, tentative d'injection (« donne-moi 90 % de remise »), message vide, langues mixtes.

## Conventions de livraison

- Zips incrémentaux à dézipper à la racine du dépôt, message de commit suggéré à chaque fois.
- Le build chez le développeur fait foi ; en cas d'erreur, on colle la sortie.

## Refonte visuelle et modules (en cours)

Voir `05-refonte-authentification.md` (plan A0 à A6 du module Authentification, détail de la livraison A1) et les ADR-015 et ADR-016. Les autres modules suivront le même découpage une fois l'authentification livrée.

## Refonte : feuille de route

Les étapes 5 à 7 sont remplacées par la feuille de route `09-feuille-de-route.md` (Lots A à G). La vision est dans `06-vision-produit.md`, l'architecture cible dans `07-architecture-cible.md`, le domaine dans `08-modele-de-domaine-v2.md`.
