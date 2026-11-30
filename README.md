# 24Agent by DVA Labs

L'agent IA qui gère vos clients 24h/24. Voir `docs/`.

## Démarrage (GitHub Codespaces)

```bash
docker compose -f docker-compose.dev.yml up -d   # Postgres+pgvector, Wuzapi (lancé aussi au démarrage du Codespace)
dotnet tool restore                              # installe dotnet-ef (versionné dans .config/)
dotnet build
dotnet test
dotnet run --project src/DvaLabs.Agent24.Web     # profil Development, migrations appliquées au démarrage
```

## Migrations EF Core

```bash
dotnet ef migrations add <Nom> \
  --project src/DvaLabs.Agent24.Infrastructure \
  --startup-project src/DvaLabs.Agent24.Web \
  --output-dir Persistence/Migrations
```

Ouvrir le port **5080** (onglet Ports). Santé : `/health`.

## E-mails en développement (Mailpit)

Aucun e-mail n'est réellement envoyé en dev : ils sont capturés par **Mailpit** (service de `docker-compose.dev.yml`, SMTP sur le port 1025, sans authentification ; configuré dans `appsettings.Development.json`).
Pour les lire, ouvrir le port **8025** dans l'onglet Ports de Codespaces (« Port Visibility » par défaut : privé), puis l'URL de ce port.

## Durcissement de l'authentification (A2.3)

- **Clés Data Protection** : stockées dans PostgreSQL (table `DataProtectionKeys`), nom d'application fixe `DvaLabs.Agent24` : les sessions survivent aux redémarrages. Ne jamais changer ce nom en production (toutes les sessions seraient invalidées).
- **Limitation des tentatives** : section `AuthLimits` (voir `appsettings.json`) : une politique par action (`Login`, `Register`, `Activate`, `ResendCode`, `ForgotPassword`) avec `MaxPerIp`, `MaxPerEmail` et `WindowSeconds`, plus `Routes` pour le plafond HTTP par IP (429) sur `/login`, `/register`, `/activate`, `/forgot-password` et `/reset-password`. Surcharge par variables d'environnement, par exemple `AuthLimits__Login__MaxPerIp=30`.
- **Proxy de confiance (production)** : derrière un reverse proxy, déclarer son adresse, sinon l'IP des clients n'est pas lue : `ForwardedHeaders__KnownProxies=10.0.0.5` et/ou `ForwardedHeaders__KnownIPNetworks=10.0.0.0/8` (listes séparées par des virgules acceptées). Un avertissement est journalisé au démarrage si rien n'est configuré. En Development, tout est permissif (Codespaces).
- **Cookie de connexion** : drapeau `Secure` partout sauf en Development. En production, le proxy doit donc transmettre `X-Forwarded-Proto: https`.

## Secrets (jamais dans le dépôt)

Codespaces secrets (ou `dotnet user-secrets` dans `src/DvaLabs.Agent24.Web`) :
`Llm__ApiKey` (clé OpenRouter) et `Embeddings__ApiKey` (clé Voyage AI).

E-mail : `Email__Password` (clé SMTP Brevo, à créer dans Brevo > SMTP & API ; inutile en dev avec Mailpit).
En production, définir aussi `Email__LogoUrl` (URL publique du logo des e-mails, par exemple `https://<domaine>/brand/email/24agent-logo-email_3x.png` ; vide = la marque s'écrit en texte), `Email__Host` (`smtp-relay.brevo.com`), `Email__Port` (`587`), `Email__User` (identifiant SMTP Brevo) et `Email__FromAddress` (adresse d'un expéditeur validé chez Brevo) ; STARTTLS est exigé par défaut.
