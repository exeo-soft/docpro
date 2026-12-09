# 5. Πρώτη εκκίνηση και αντιμετώπιση προβλημάτων

## 5.1 Πρώτη εκκίνηση

Μετά το πρώτο πράσινο pipeline:

1. Άνοιξε `https://docpro.<πελάτης>.gr`. Η πρώτη απάντηση αργεί λίγα δευτερόλεπτα: τρέχουν όλα
   τα migrations και το seeding.
2. Σύνδεση με `Seed:AdminEmail` / `Seed:AdminPassword` (03 §3.4).
3. Άλλαξε τον κωδικό του admin από το προφίλ.
4. **Διέγραψε** το secret `Seed--AdminPassword`:

   ```bash
   az keyvault secret delete --vault-name kv-docpro-<πελάτης> -n "Seed--AdminPassword"
   ```

   Δεν ξαναχρησιμοποιείται όσο υπάρχει administrator.
5. Από το UI: δημιουργία έργου, storage (FileSystem → `D:\DocProFiles\...`, SFTP ή FTPS),
   σύνδεση Omeka S, χρήστες.
6. Έλεγξε ότι τα Data Protection keys τυλίγονται από το vault:

   ```sql
   SELECT TOP 1 FriendlyName, LEFT(Xml, 300) FROM DataProtectionKeys ORDER BY Id DESC;
   ```

   Το `Xml` πρέπει να περιέχει `<encryptedKey>` με `AzureKeyVaultXmlDecryptor`, **όχι** καθαρό `<masterKey>`.

## 5.2 Πού βλέπω σφάλματα

- **Event Viewer → Windows Logs → Application**, sources `IIS AspNetCore Module V2` και `DocPro.Web`/`.NET Runtime`.
- **stdout log** (προσωρινά): στο `C:\inetpub\docpro\web.config` άλλαξε
  `stdoutLogEnabled="false"` σε `"true"`, φτιάξε τον φάκελο `logs` με Modify για `IIS AppPool\DocPro`,
  ανανέωσε τη σελίδα, διάβασε το `logs\stdout_*.log`. Κλείσ' το μετά — το επόμενο deploy ούτως ή άλλως το επαναφέρει.

## 5.3 Συνήθη σφάλματα

| Σύμπτωμα | Αιτία | Λύση |
|---|---|---|
| **HTTP 500.19** | Δεν είναι εγκατεστημένο το Hosting Bundle, ή μπήκε πριν το IIS | Επανεγκατάσταση Hosting Bundle, `net stop was /y; net start w3svc` (01 §1.3) |
| **HTTP 500.30 / 500.31** | Η εφαρμογή έσκασε στην εκκίνηση / λείπει το .NET 10 runtime | stdout log (5.2) |
| `KeyVault:Uri is not set` | Λείπει το env var στο site | 03 §3.6 |
| `ManagedIdentityCredential authentication failed` | Η identity του VM είναι Off | 01 §1.1 |
| `403 Forbidden` από `vault.azure.net` (secrets) | Λείπει **Key Vault Secrets User** ή δεν έχει ισχύσει ακόμα (περίμενε 5') | 03 §3.5 |
| `403` στο `wrapKey`/`unwrapKey` | Λείπει **Key Vault Crypto User** | 03 §3.5 |
| `Key not found: dataprotection` | Το key λέγεται αλλιώς | Μετονομασία ή `KeyVault__DataProtectionKeyName` |
| `Connection string 'docpro' not found` | Λείπει ή έχει λάθος όνομα το secret (πρέπει `ConnectionStrings--docpro`) | 03 §3.4 |
| `Login failed for user 'IIS APPPOOL\DocPro'` | Δεν υπάρχει login/user ή όνομα app pool διαφορετικό | 02 §2.4 |
| `CREATE TABLE permission denied` / migration αποτυγχάνει | Ο χρήστης δεν είναι `db_owner` | 02 §2.4 |
| `The certificate chain was issued by an authority that is not trusted` | `Encrypt=True` χωρίς έμπιστο cert στον SQL | `TrustServerCertificate=True` ή σωστό cert (02 §2.4 B) |
| HTTP 400 *Bad Request – Invalid Hostname* | `AllowedHosts` δεν ταιριάζει με το hostname | 03 §3.6 |
| Η σελίδα φορτώνει αλλά «αποσυνδέεται» / αργή | Λείπει το WebSockets feature | 01 §1.2 |
| Οι δημοσιεύσεις στο Omeka κάνουν ώρες να φύγουν | Το app pool σταματά όταν δεν έχει κίνηση | AlwaysRunning, idle 0, preload (01 §1.5, §1.7) |
| Δεν δημιουργήθηκε admin | Λείπει `Seed--AdminPassword` ή δεν περνά την πολιτική κωδικών | Δες το log, διόρθωσε το secret, recycle το app pool |
| Μετά από restore της βάσης σε άλλο vault, τα credentials των έργων δεν διαβάζονται | Τα Data Protection keys τυλίχτηκαν από το key του **αρχικού** vault | Το VM πρέπει να έχει πρόσβαση στο αρχικό key, ή ξαναπερνάς τα credentials από το UI |

## 5.4 Recycle μετά από αλλαγή στο vault

Τα secrets διαβάζονται μία φορά στην εκκίνηση. Μετά από αλλαγή secret:

```powershell
Restart-WebAppPool DocPro
```
