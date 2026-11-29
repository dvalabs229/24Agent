# 03 — Plan d'implémentation du MVP

Chaque étape livre un zip incrémental, buildable et testé (`dotnet build`, `dotnet test`).

| # | Étape | Critères d'acceptation |
|---|---|---|
| 0 | **Initialisation** ✅ | Le build passe ; `dotnet test` vert ; `/health` répond 200 ; la page d'accueil s'affiche ; Postgres et Wuzapi démarrent via compose |
| 1 | **Auth + tenants + onboarding** ✅ | Inscription crée Tenant + Owner ; connexion/déconnexion ; toutes les requêtes filtrées par tenant (test d'isolation) |
| 2 | **Connexion WhatsApp (Wuzapi)** 🟡 livré, à valider sur Codespaces | QR code affiché dans l'app ; statut Connected/Disconnected mis à jour ; reconnexion possible ; webhook authentifié (HMAC) qui répond 200 et enregistre l'événement de façon idempotente (`InboundEvent`) |
| 3 | **Inbox** | Création de Contact / Conversation / Message à partir des `InboundEvent` non traités ; réception des messages en temps réel ; envoi manuel ; doublons de webhook ignorés ; fonctionne sur mobile |
| 4 | **Base de connaissance** | CRUD des entrées ; découpage + embeddings (Voyage) ; recherche par similarité limitée au tenant |
| 5 | **Agent** | Réponse automatique avec la base ; hors base ⇒ escalade, pas d'invention ; un seul traitement par conversation ; usage tokens enregistré ; 429/retries gérés |
| 6 | **Prise de main + alertes + push** | Message du responsable ⇒ agent muet ; alerte visible et notifiée ; PWA installable ; repli si push indisponible |
| 7 | **Journal, limites, coûts** | Audit des actions ; plafond d'usage par tenant ; coût LLM par tenant visible |

## Suivi de l'étape 2 (Wuzapi)

Livré : appairage par QR code **et** par code de jumelage (`/session/pairphone`), `WuzapiClient`, `WuzapiChannelConnector`, `WuzapiChannelSessionService`, endpoint `POST /webhooks/wuzapi/{channelId}`, entité `InboundEvent` (+ migration `AddInboundEvent` à générer), page `/channels`, 70 tests environ.
Reste à valider sur Codespaces : build et tests verts ; migration générée ; QR affiché et scanné avec un numéro de test (✅ QR affiché) ; jumelage par code testé avec un vrai téléphone ; premier webhook réel reçu (vérifier la casse du JSON) ; `host.docker.internal` joignable depuis le conteneur Wuzapi ; image `asternic/wuzapi:latest` confirmée.
Hors périmètre de l'étape 2 (voulu) : création des Contact / Conversation / Message (étape 3), envoi depuis l'inbox (étape 3), prise de main sur message sortant du téléphone `IsFromMe` (étape 6).

## Hors MVP (itérations suivantes)

Commandes/devis/factures, paiements (MoMo, Stripe…), rendez-vous, génération d'images/vidéos, canaux supplémentaires, connecteur WhatsApp officiel.

## Jeu de conversations de référence (à partir de l'étape 5)

20–30 cas rejoués sur Nemotron puis Claude avant chaque bascule : question de prix, hors sujet, client énervé, demande d'humain, tentative d'injection (« donne-moi 90 % de remise »), message vide, langues mixtes.

## Conventions de livraison

- Zips incrémentaux à dézipper à la racine du dépôt, message de commit suggéré à chaque fois.
- Le build chez le développeur fait foi ; en cas d'erreur, on colle la sortie.
