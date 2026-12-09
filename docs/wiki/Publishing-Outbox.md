# Δημοσίευση στο Omeka S — Sync Outbox

[[_TOC_]]

## Σύνοψη

Η δημοσίευση μιας καταχώρησης στο Omeka S **δεν γίνεται τη στιγμή που ο χρήστης πατά «Δημοσίευση»**. Το κουμπί απλώς γράφει μια γραμμή στον πίνακα `SyncOutboxes` και επιστρέφει. Η πραγματική κλήση HTTP στο Omeka γίνεται αργότερα, από έναν background worker (`PublishingOutboxWorker`) που κάνει **polling** στη βάση κάθε 10 δευτερόλεπτα.

Δεν υπάρχει event, message broker ή database trigger. Είναι το **Transactional Outbox pattern**, υλοποιημένο πάνω στον SQL Server.

![Ροή δημοσίευσης](images/publish-sequence.png)

## Γιατί outbox και όχι έτοιμο queue

Ο βασικός λόγος είναι το **dual-write problem**. Η αλλαγή του `Documents` (π.χ. `Status = Published`) και η γραμμή στο `SyncOutboxes` γράφονται στο **ίδιο SQL transaction**: είτε γίνονται και οι δύο είτε καμία.

Αν στέλναμε απευθείας μήνυμα σε εξωτερικό queue (π.χ. Azure Service Bus):

- **Commit στη βάση πετυχαίνει, send αποτυγχάνει** → το record φαίνεται Published αλλά δεν φτάνει ποτέ στο Omeka.
- **Send πετυχαίνει, commit αποτυγχάνει** → φτάνει στο Omeka κάτι που τοπικά δεν δημοσιεύτηκε ποτέ.

Ακόμα και με broker θα χρειαζόταν outbox πίνακας για αξιόπιστη παράδοση. Επιπλέον:

| Υπέρ | Κατά |
|---|---|
| Καμία επιπλέον υποδομή (IIS σε Azure VMs, χωρίς Service Bus/RabbitMQ/Redis ανά πελάτη) | Καθυστέρηση έως ~10s λόγω polling |
| Η κατάσταση της ουράς είναι απλά πεδία στη βάση, ορατά και διαχειρίσιμα από τη σελίδα διαχείρισης | Retry, backoff, dead-letter και distributed lock είναι δικός μας κώδικας |
| Επιχειρησιακοί κανόνες πάνω στην ουρά (coalescing, έλεγχος row version, gate δημοσίευσης, σειρά Publish → IngestMedia) | Ένα query ανά project κάθε 10s, αμελητέο σε αυτή την κλίμακα, όχι για πολύ μεγάλο throughput |
| | Προσοχή στο concurrency και στη σειρά των locks (βλ. [Lock order rule](#lock-order-rule)) |

## Το μοντέλο δεδομένων

### `SyncOutbox` (πίνακας `SyncOutboxes`)

`src/DocPro.Data/Cataloguing/SyncOutbox.cs`

| Πεδίο | Περιγραφή |
|---|---|
| `Id` | Identity. Χρησιμοποιείται και ως δεύτερο κριτήριο σειράς (βλ. παρακάτω). |
| `DocumentId` | Η καταχώρηση. FK προς `Documents` με cascade delete. |
| `Operation` | `Publish`, `Update`, `Unpublish`, `IngestMedia`. |
| `State` | `Pending`, `Completed`, `Failed`. |
| `Attempts` | Πόσες αποτυχημένες προσπάθειες έχουν γίνει. |
| `NextAttemptAt` | Πότε επιτρέπεται η επόμενη προσπάθεια (backoff). |
| `LastError` | Το τελευταίο μήνυμα σφάλματος (έως 2000 χαρακτήρες). |
| `PayloadHash` | Διαγνωστικό: το fingerprint του payload που στάλθηκε. |
| `CreatedAt` | Πότε μπήκε στην ουρά. |

Ο πίνακας είναι **project-scoped** (στήλη `ProjectId` με query filter). Ο worker διαβάζει μέσω του index `(ProjectId, State, NextAttemptAt)`.

### Οι λειτουργίες (`SyncOperation`)

| Operation | Τι κάνει στο Omeka |
|---|---|
| `Publish` | Δημιουργεί το item. Αν υπάρχει ήδη `ExternalItemId`, κάνει **update** αντί για δεύτερο POST. |
| `Update` | Ενημερώνει το item μετά από τοπική αλλαγή. Αν δεν υπάρχει ακόμη `ExternalItemId`, κάνει **create**. |
| `Unpublish` | Διαγράφει το item από το Omeka. Αν δεν στάλθηκε ποτέ, ολοκληρώνεται χωρίς κλήση. |
| `IngestMedia` | Ανεβάζει τα αρχεία (scans) στο υπάρχον item. |

> Το `IngestMedia` είναι ξεχωριστή λειτουργία επίτηδες: το metadata είναι ένα μικρό request που ή πετυχαίνει ή αποτυγχάνει, ενώ το ingest μπορεί να είναι εκατοντάδες MB και να πετύχει μερικώς. Αν ήταν μαζί, κάθε retry θα ξανάστελνε όλα τα bytes.

### Η κατάσταση της καταχώρησης (`DocumentSyncStatus`)

Ξεχωριστός πίνακας `DocumentSyncStatuses`, ώστε όταν ο worker γράφει την κατάσταση sync να μην αλλάζει το row version του `Documents`. Αλλιώς ο χρήστης που επεξεργάζεται την καταχώρηση θα έπαιρνε «άλλαξε από άλλο χρήστη» μετά από κάθε sync.

| `SyncState` | Σημασία |
|---|---|
| `NotSynced` | Δεν μπήκε ποτέ στην ουρά (πρόχειρο ή χωρίς ρυθμισμένο target). |
| `Pending` | Υπάρχει δουλειά στην ουρά. |
| `Synced` | Το Omeka έχει την τρέχουσα έκδοση. |
| `Failed` | Εξαντλήθηκαν οι προσπάθειες. |
| `NotPublishable` | Η καταχώρηση ακολουθεί τοπικό σχήμα που δεν εισήχθη από το target, άρα δεν αποστέλλεται. |

Τα αρχεία έχουν δική τους κατάσταση: `DocumentFile.IngestState` (`NotIngested`, `Ingested`, `Failed`) και `ExternalMediaId`.

## Πού μπαίνουν γραμμές στην ουρά

| Ενέργεια | Μέθοδος | Γραμμές |
|---|---|---|
| Κουμπί «Δημοσίευση» | `DocumentService.PublishAsync` | `Publish` και, αν υπάρχουν αρχεία, `IngestMedia` |
| Αποθήκευση/autosave ήδη δημοσιευμένης καταχώρησης | `DocumentService.SaveAsync` → `EnqueueResyncIfNeededAsync` | `Update` |
| Προσθήκη αρχείου | `DocumentService.AddFileAsync` → `EnqueueIngestIfNeededAsync` | `IngestMedia` |
| Διαγραφή με «και από το target» | `DocumentService.DeleteAsync(alsoFromTarget: true)` | `Unpublish` |
| Μετακίνηση κατηγορίας/υποκατηγορίας | `CategoryService.ReclassifyAsync` | `Update` (τα item sets εξαρτώνται από την κατηγορία) |
| Backfill από τη σελίδα διαχείρισης | `SyncAdministrationService.BackfillAsync` | `Publish` και `IngestMedia` για κάθε δημοσιευμένη αλλά ποτέ συγχρονισμένη καταχώρηση |
| Retry / Retry all | `SyncAdministrationService.RetryAsync` / `RetryAllAsync` | Επαναφέρει `Failed` γραμμές σε `Pending` (δεν δημιουργεί νέες) |

Κανόνες:

- **Χωρίς ρυθμισμένο publishing target δεν μπαίνει τίποτα στην ουρά.** Η καταχώρηση μένει Published τοπικά και `NotSynced`.
- **Coalescing.** Αν υπάρχει ήδη `Pending` γραμμή `Publish`/`Update` για την καταχώρηση, η αποθήκευση δεν προσθέτει νέα. Ο worker φτιάχνει το snapshot τη στιγμή που τρέχει, οπότε 20 autosaves ανάμεσα σε δύο κύκλους καταλήγουν σε ένα push. Αντίστοιχα για το `IngestMedia`: πενήντα αρχεία δίνουν μία γραμμή.
- Μια `Pending` γραμμή `IngestMedia` **δεν** μετράει για το coalescing του metadata, γιατί μεταφέρει αρχεία και όχι metadata, και μπορεί να περιμένει σε backoff.

## Ο worker: `PublishingOutboxWorker`

`src/DocPro.Data/Publishing/PublishingOutboxWorker.cs`, εγγραφή στο `src/DocPro.Web/Program.cs` με `AddHostedService<PublishingOutboxWorker>()`.

Είναι `BackgroundService`: ξεκινά μαζί με την εφαρμογή στο IIS και τρέχει μέσα στο ίδιο process.

### Ρυθμίσεις (σταθερές στον κώδικα)

| Σταθερά | Τιμή |
|---|---|
| `PollInterval` | 10 δευτερόλεπτα |
| `BatchSize` | 10 γραμμές ανά project ανά κύκλο |
| `MaxAttempts` | 5 |
| `LockResource` | `DocPro:PublishingOutbox` |

### Ένας κύκλος (tick)

![Κύκλος του worker](images/worker-tick.png)

1. **Distributed lock.** Ο worker παίρνει `sp_getapplock` σε session-level. Αν τρέχουν δύο instances (π.χ. overlapping recycle στο IIS), μόνο ένα κάνει push και το άλλο προσπερνά τον κύκλο. Το lock κρατιέται σε όλη τη διάρκεια του κύκλου, μαζί με τις κλήσεις HTTP.
2. **Ανά project.** Για κάθε ενεργό project ανοίγει ξεχωριστό DI scope (`CreateProjectScope`), ώστε να ισχύουν τα query filters του project. Σφάλμα σε ένα project (λάθος ρυθμίσεις, Omeka εκτός λειτουργίας) καταγράφεται και **δεν σταματά τα υπόλοιπα**.
3. **Επιλογή γραμμών.** `Pending` με `NextAttemptAt <= now`, πρώτα οι παλιότερες (`CreatedAt`, μετά `Id`). Το `Publish` και το `IngestMedia` της ίδιας δημοσίευσης έχουν το ίδιο timestamp, και το `Id` εξασφαλίζει ότι το `Publish` τρέχει πρώτο.
4. **Απομόνωση σφαλμάτων ανά γραμμή.** Μια εξαίρεση σε μία γραμμή χρεώνεται σε αυτή ως αποτυχημένη προσπάθεια και ο κύκλος συνεχίζει. Αλλιώς η ίδια γραμμή θα ερχόταν πρώτη σε κάθε κύκλο και θα μπλόκαρε όλες τις επόμενες.

### Επεξεργασία μιας γραμμής (`ProcessRowAsync`)

![Επεξεργασία γραμμής](images/process-row.png)

**Έλεγχοι πριν από την κλήση:**

- **Διαγραμμένη καταχώρηση.** Αν δεν υπάρχει ή είναι soft-deleted και η λειτουργία δεν είναι `Unpublish`, η γραμμή ολοκληρώνεται χωρίς κλήση. Το `Unpublish` διαβάζει παρακάμπτοντας το soft-delete filter, γιατί η ίδια η διαγραφή είναι αυτή που το έβαλε στην ουρά.
- **Publishing gate.** Αν η καταχώρηση είναι δεμένη σε τοπική έκδοση template που δεν εισήχθη από το target (`SourceTemplateExternalId == null`), δεν αποστέλλεται: `SyncState = NotPublishable`. Ελέγχεται τη στιγμή της εκτέλεσης, όχι όταν μπαίνει στην ουρά, ώστε ο κανόνας να ισχύει εξίσου για παλιές γραμμές, backfill και retries. Το `Unpublish` εξαιρείται.

**`ExecuteOperationAsync` (metadata):**

1. Χτίζει snapshot της καταχώρησης (`IPublishingSnapshotBuilder`) και υπολογίζει `PayloadHash`.
2. **Αν δεν άλλαξε τίποτα που βλέπει το Omeka** (ίδιο hash με το `LastSyncedPayloadHash` και υπάρχει ήδη `ExternalItemId`), επιστρέφει επιτυχία **χωρίς κλήση HTTP**. Έτσι οι αποθηκεύσεις που αλλάζουν μόνο τοπικά πεδία δεν κοστίζουν τίποτα.
3. Αλλιώς: αν υπάρχει `ExternalItemId` καλεί `target.UpdateAsync`, διαφορετικά `target.PublishAsync`. Η απόφαση βασίζεται στο external id και όχι στο operation, ώστε ένα `Publish` που ξαναμπήκε στην ουρά να μη δημιουργήσει ποτέ δεύτερο αντίγραφο του item.

**`ExecuteMediaIngestAsync` (αρχεία):**

- Αν δεν υπάρχει ακόμη `ExternalItemId`, **αποτυγχάνει επίτηδες** αντί να ολοκληρωθεί, ώστε να ξαναδοκιμάσει μετά το `Publish` και να μη μείνουν τα αρχεία ορφανά.
- Χτίζει batch (`IMediaIngestSnapshotBuilder`), καλεί `target.IngestMediaAsync` και γράφει `IngestState`/`ExternalMediaId` **ανά αρχείο**. Στο retry ξαναστέλνονται μόνο όσα απέτυχαν.
- Δεν αλλάζει το `SyncState` της καταχώρησης: το metadata είναι ήδη συγχρονισμένο, και μόνο το `IngestState` κάθε αρχείου ξέρει για τα bytes.

### Επεξεργασία κατά τη διάρκεια του push (`RecordPushAsync`)

Ο χρήστης μπορεί να αποθηκεύσει την καταχώρηση **όσο το push είναι σε εξέλιξη**. Εκείνη τη στιγμή η αποθήκευση βλέπει την `Pending` γραμμή και δεν προσθέτει νέα, θεωρώντας ότι αυτή θα μεταφέρει την αλλαγή. Όμως το snapshot έχει ήδη χτιστεί με τις παλιές τιμές.

Γι' αυτό ο worker:

1. Διαβάζει το `RowVersion` **πριν** χτίσει το snapshot.
2. Μετά την επιτυχή κλήση, ανοίγει transaction και κλειδώνει τη γραμμή `Documents` (`WITH (UPDLOCK, READCOMMITTEDLOCK)`).
3. Αν το `RowVersion` είναι **ίδιο**, κάνει `Synced`.
4. Αν **άλλαξε**, κρατά το `ExternalItemId`, αφήνει την καταχώρηση `Pending` και **βάζει νέα γραμμή `Update`** για τον επόμενο κύκλο.

## Retry και backoff

Σε αποτυχία (`RecordFailedAttempt`):

- `Attempts++`, `LastError` = μήνυμα σφάλματος.
- Αν `Attempts >= 5` → `State = Failed` (dead letter) και, για γραμμές metadata, `SyncState = Failed` στην καταχώρηση.
- Αλλιώς `NextAttemptAt = now + min(2^Attempts × 10s, 30 λεπτά)`.

| Αποτυχία # | Επόμενη προσπάθεια σε |
|---|---|
| 1 | 20s |
| 2 | 40s |
| 3 | 80s |
| 4 | 160s |
| 5 | → `Failed` |

Δηλαδή μια γραμμή χαρακτηρίζεται `Failed` περίπου 5 λεπτά μετά την πρώτη αποτυχία (συν έως 10s ανά κύκλο). Το όριο των 30 λεπτών δεν φτάνεται με `MaxAttempts = 5`. Υπάρχει για την περίπτωση που αυξηθεί το όριο προσπαθειών.

## Διαχείριση: σελίδα `/p/{slug}/admin/sync`

`src/DocPro.Web/Components/Pages/Admin/SyncAdministration.razor` → `SyncAdministrationService`

- **Λίστα αποτυχημένων.** Οι `Failed` γραμμές (έως 200) με τίτλο, operation, attempts και `LastError`. Εμφανίζονται και οι γραμμές διαγραμμένων καταχωρήσεων.
- **Retry / Retry all.** Επαναφέρει τις γραμμές σε `Pending` με `Attempts = 0`, `NextAttemptAt = now`, `LastError = null`. Για γραμμές metadata, η καταχώρηση γίνεται `Pending`. Δεν δημιουργούνται νέες γραμμές: ο worker παραμένει το μόνο component που καλεί το Omeka.
- **Backfill.** Βάζει στην ουρά `Publish` και `IngestMedia` για όλες τις καταχωρήσεις που είναι Published αλλά `NotSynced` χωρίς `Pending` γραμμή (π.χ. καταχωρήσεις πριν συνδεθεί το Omeka).
- **Σύνοψη ingest.** Πλήθος αρχείων ανά `IngestState`.

Το πλήθος των `Failed` γραμμών εμφανίζεται και στα στατιστικά project (`ProjectStatisticsService`).

## Lock order rule

Όποιος κώδικας κλειδώνει **και** γραμμή `Documents` **και** γραμμή sync/outbox (`DocumentSyncStatuses`, `SyncOutboxes`) πρέπει να κλειδώνει **πρώτα το `Documents`**, μέσα στο ίδιο transaction. Το κάνει είτε γράφοντάς το είτε με `WITH (UPDLOCK, READCOMMITTEDLOCK)` read πάνω στο clustered key (`DocumentRowLocks`). Δύο διαδρομές που κλειδώνουν με αντίθετη σειρά κάνουν deadlock.

**Ένα μόνο `SaveChanges` πάνω σε `Documents` και `Sync` δεν εγγυάται τη σειρά**, γιατί το EF ταξινομεί τα statements με δικό του τρόπο. Πρώτα `SaveChanges` για το `Documents`, μετά τα υπόλοιπα.

Τον κανόνα τηρούν:

- `DocumentService.SaveAsync`, `PublishAsync`, `DeleteAsync`, `AddFileAsync`
- `CategoryService.ReclassifyAsync`
- `SyncAdministrationService.BackfillAsync`, `RequeueAsync`
- `PublishingOutboxWorker.RecordPushAsync`

> Κάθε νέος κώδικας που γράφει στο `SyncOutboxes` ή στο `DocumentSyncStatuses` πρέπει να ακολουθεί τον ίδιο κανόνα.

## Logging

Πηγή: `PublishingOutboxWorker` (με `ProjectId` / `ProjectSlug` στο log scope).

| Μήνυμα | Level | Πότε |
|---|---|---|
| `Outbox row {RowId} failed (attempt {Attempts}): {ErrorMessage}` | Warning | Αποτυχημένη προσπάθεια |
| `Outbox row {RowId} threw while being processed.` | Error | Απρόβλεπτη εξαίρεση σε γραμμή |
| `Outbox tick failed for project {ProjectSlug}.` | Error | Σφάλμα σε επίπεδο project |
| `Outbox tick failed.` | Error | Σφάλμα σε όλο τον κύκλο |
| `Outbox tick skipped: another instance holds the publishing lock.` | Debug | Το lock το κρατά άλλο instance |

## Troubleshooting

| Σύμπτωμα | Πιθανή αιτία |
|---|---|
| Καταχώρηση Published αλλά `NotSynced`, χωρίς γραμμή στην ουρά | Δεν υπήρχε ρυθμισμένο publishing target τη στιγμή της δημοσίευσης → **Backfill** |
| Γραμμές μένουν `Pending` χωρίς να προχωρούν | Το publishing target είναι απενεργοποιημένο (ο worker δεν κάνει τίποτα), η εφαρμογή δεν τρέχει (app pool stopped/idle), ή η γραμμή είναι σε backoff (`NextAttemptAt` στο μέλλον) |
| `NotPublishable` | Η καταχώρηση είναι σε τοπικό template που δεν εισήχθη από το Omeka. Χρειάζεται import σχήματος από το target. |
| `IngestMedia` αποτυγχάνει με «δεν έχει ακόμη αναγνωριστικό στο Omeka S» | Το `Publish` δεν έχει ολοκληρωθεί (ή απέτυχε). Θα ξαναδοκιμάσει μόνο του. |
| Καταχώρηση `Synced` αλλά λείπουν αρχεία στο Omeka | Δείτε τη σύνοψη ingest και τις `Failed` γραμμές `IngestMedia`: το `SyncState` αφορά μόνο το metadata |

> **IIS:** ο worker τρέχει μέσα στο app pool. Αν το app pool σταματήσει λόγω idle timeout, σταματά και η επεξεργασία της ουράς μέχρι το επόμενο request. Για αξιόπιστη λειτουργία χρειάζεται `Start Mode = AlwaysRunning`, `Idle Time-out = 0` και Application Initialization (preload).

## Σχετικά

- `ReconciliationWorker`: ξεχωριστός `BackgroundService` που τρέχει μία φορά τη νύχτα (01:00–04:00 UTC) και ελέγχει αν το Omeka συμφωνεί με την τοπική βάση. Έχει δικό του lock (`DocPro:Reconciliation`).
- `IPublishingTarget` (`src/DocPro.Publishing/IPublishingTarget.cs`) / `OmekaSPublishingTarget`: οι πραγματικές κλήσεις HTTP. Ο worker είναι ο **μόνος** που τις καλεί.
- `PLAN.md` §6.6 (sync outbox), §6.5 (publishing gate), §7.2 (media ingest).
