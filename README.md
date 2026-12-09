# DocPro Linux (Open-Source Edition)

Open-source Linux edition του DocPro για γρήγορη καταχώρηση βιβλιογραφίας/τεκμηρίων, με άμεση δημοσίευση σε Omeka S, σχεδιασμένη ώστε να τρέχει side-by-side με το Omeka S στον ίδιο Linux server.

---

## Stack (100% Open-Source)

| Επίπεδο | Τεχνολογία |
|---|---|
| Runtime | **.NET 10 LTS** (`net10.0`, C# 14) |
| UI | **Blazor Server + MudBlazor 9** (MIT) με gov.gr theme |
| Βάση Δεδομένων | **PostgreSQL 17** (`Npgsql.EntityFrameworkCore.PostgreSQL` 10.0) |
| Local Orchestration | **.NET Aspire AppHost** (`Aspire.Hosting.PostgreSQL` + pgAdmin / pgWeb containers) |
| Publishing | Άμεσο publish/update/unpublish & media ingest στο **Omeka S** (χωρίς outbox polling) |
| Containers | Linux `Dockerfile` & `docker-compose.yml` |
| Tests | xUnit v3 (MTP), NSubstitute, WireMock.Net, `Testcontainers.PostgreSql` + Respawn |

---

## Προαπαιτούμενα

- **.NET 10 SDK** (`10.0.301+`, από `global.json`)
- **Docker** (για το Aspire AppHost PostgreSQL container και τα `DocPro.Data.IntegrationTests`)

---

## Τρέξιμο

```bash
# Με Aspire AppHost (σηκώνει PostgreSQL, pgAdmin & pgWeb σε containers)
dotnet run --project src/DocPro.AppHost

# Σκέτο με τοπικό PostgreSQL (βλ. src/DocPro.Web/appsettings.Development.json)
dotnet run --project src/DocPro.Web

# Με Docker Compose (PostgreSQL + DocPro Linux container)
docker compose up --build
```

---

## Δομή

```
src/
├─ DocPro.Core/               Κοινά abstractions & helpers
├─ DocPro.DynamicForms/       Μηχανή δυναμικών πεδίων (MudBlazor)
├─ DocPro.Storage/            IDocumentStorage: LocalDisk / CIFS / FTPS / SFTP
├─ DocPro.Publishing/         IPublishingTarget & συμβόλαια δημοσίευσης
├─ DocPro.Publishing.OmekaS/  Υλοποίηση δημοσίευσης για Omeka S
├─ DocPro.Data/               EF Core DbContext (PostgreSQL), entities, direct publisher, migrations
├─ DocPro.Web/                Blazor Server + MudBlazor + gov.gr theme
├─ DocPro.AppHost/            Aspire AppHost (PostgreSQL container)
└─ DocPro.ServiceDefaults/    OpenTelemetry, health checks, resilience
```

---

## Πρώτος administrator

Ορίζετε το password του αρχικού administrator μέσω user-secrets (development) ή environment variables (Linux/Docker):

```bash
dotnet user-secrets set "Seed:AdminPassword" "<ισχυρό-password>" --project src/DocPro.Web
```

Σε Linux/container περιβάλλον:
- `ConnectionStrings__docpro`
- `Seed__AdminEmail` / `Seed__AdminPassword`
- `AllowedHosts`
