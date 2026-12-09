# Deployment σε Linux (side-by-side με Omeka S)

Το DocPro Linux είναι πλήρως open-source (.NET 10, MudBlazor, PostgreSQL) χωρίς εξαρτήσεις από Windows, IIS, SQL Server, DevExpress ή Azure Key Vault.

## Τρόποι εκτέλεσης

1. **Aspire AppHost (Development):**
   ```bash
   dotnet run --project src/DocPro.AppHost
   ```
   Σηκώνει PostgreSQL, pgAdmin και pgWeb σε containers και συνδέει το `DocPro.Web` αυτόματα.

2. **Docker Compose (Linux server side-by-side με Omeka S):**
   ```bash
   docker compose up -d --build
   ```
   Δεσμεύει το `127.0.0.1:8080` στον host ώστε ο υπάρχων web server (Nginx ή Apache) να κάνει reverse proxy με WebSockets (απαιτούνται για Blazor Server) δίπλα στο Omeka S.

## Environment Variables

- `ConnectionStrings__docpro` — PostgreSQL connection string
- `Seed__AdminEmail` / `Seed__AdminPassword` — αρχικός administrator (πρώτη εκκίνηση)
- `AllowedHosts` — hostname της εφαρμογής

Η εφαρμογή εφαρμόζει αυτόματα τα EF Core migrations (`Database.MigrateAsync()`) και δημιουργεί τους ρόλους κατά την εκκίνηση.
