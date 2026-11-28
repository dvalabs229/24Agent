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

## Secrets (jamais dans le dépôt)

Codespaces secrets (ou `dotnet user-secrets` dans `src/DvaLabs.Agent24.Web`) :
`Llm__ApiKey` (clé OpenRouter) et `Embeddings__ApiKey` (clé Voyage AI).
