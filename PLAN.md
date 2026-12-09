# DocPro Template — Σχέδιο Υλοποίησης

> Configurable template solution για καταχώρηση βιβλιογραφίας/τεκμηρίων, με προαιρετική
> δημοσίευση σε εξωτερικό repository (Omeka S).
>
> **Κατάσταση:** Σχεδιασμός — δεν έχει γραφτεί κώδικας
> **Ημερομηνία:** 2026-09-18
> **Προηγούμενο project αναφοράς:** `C:\EXEO\DocPro` (DocumentPro — ΕΜΣ)

---

## 1. Τι είναι

Ένα **template repo** που κλωνοποιείται ανά πελάτη και προσαρμόζεται. Κάθε πελάτης παίρνει
εντελώς δικό του repo, δική του βάση, δικό του deployment.

Ο βασικός χρήστης είναι ο **καταχωρητής**: βλέπει το σαρωμένο τεκμήριο στη μία πλευρά της
οθόνης και τη φόρμα μεταδεδομένων στην άλλη, και καταχωρεί εκατοντάδες εγγραφές τη μέρα.
**Η ταχύτητα καταχώρησης είναι το βασικό κριτήριο επιτυχίας του προϊόντος**, πάνω από κάθε
άλλο χαρακτηριστικό.

Ο **admin του πελάτη** ορίζει ο ίδιος, σε runtime, ποια πεδία έχει η φόρμα — χωρίς
προγραμματιστή.

---

## 2. Αποφάσεις (decision log)

| # | Απόφαση | Σκεπτικό |
|---|---|---|
| D1 | **Single-tenant ανά πελάτη, με έργα μέσα του.** Ένα deployment ανά πελάτη· μέσα του N έργα (D18) | Χωρίς απομόνωση μεταξύ πελατών. Τα έργα απομονώνονται με ProjectId + query filter + σύνθετα FK, όχι με ξεχωριστή βάση |
| D2 | **Ξεχωριστό repo ανά πελάτη**, χωρίς merge-back | Το template μένει καθαρό και γενικό· τα client repos αποκλίνουν ελεύθερα |
| D3 | **Ο κοινός κώδικας διανέμεται ως internal NuGet packages** | Αφού δεν υπάρχει merge-back, ένα bugfix φτάνει στους πελάτες με bump έκδοσης πακέτου |
| D4 | **Σταθερός core + custom fields σε JSON στήλη** | Κρατάει search/statistics γρήγορα και απλά, με ευελιξία εκεί που χρειάζεται |
| D5 | **Ο admin του πελάτη αλλάζει πεδία σε runtime** | Χαρακτηριστικό προϊόντος, όχι εσωτερικό εργαλείο → θέλει guardrails |
| D6 | **Local-first, one-way push** προς το εξωτερικό repository | Η βάση μας είναι η αλήθεια. Χωρίς conflict resolution |
| D7 | **Η δημοσίευση είναι προαιρετική ανά έργο** (`IPublishingTarget`, μπορεί να είναι κανένα) | Δεν θα έχουν όλα τα έργα Omeka. Το προϊόν πουλιέται και σκέτο |
| D8 | **DevExpress + gov.gr theme** | Οι πελάτες είναι ιδιώτες — θέλουμε το look & feel, όχι επίσημη συμμόρφωση |
| D9 | **WCAG 2.1 AA δεν είναι απαίτηση** | Ιδιώτες, όχι δημόσιοι φορείς. Κρατάμε μόνο βασική υγιεινή (labels, contrast, keyboard) |
| D10 | **Αρχεία: jpeg / jpg / png / pdf** | Όχι TIFF → ο browser τα δείχνει native, μηδέν conversion pipeline |
| D11 | **Πολλά αρχεία ανά εγγραφή, με σειρά** | Ένα τεκμήριο = N σελίδες. `PagesCount` υπολογιζόμενο |
| D12 | **Το Omeka κάθε έργου είναι η πηγή αλήθειας για το σχήμα του έργου** (item sets, custom vocabs, resource templates). Τα δεδομένα μένουν local-first (D6) | → εισαγωγή σχήματος αντί για provisioning (βλ. §6.5). Αντικατέστησε την αρχική «το Omeka το στήνουμε εμείς → provisioning» (2026-09-24) |
| D13 | **Όγκος άγνωστος** → σχεδιασμός για μεσαία κλίμακα | Computed columns + indexes τώρα· Full-Text Search ως τεκμηριωμένη διέξοδος |
| D14 | **Δύο ρόλοι: Καταχωρητής + Administrator, και ανάθεση καταχωρητών σε έργα. Καμία διαδικασία έγκρισης** | Ο Administrator βλέπει όλα τα έργα· ο καταχωρητής μόνο όσα του έχουν ανατεθεί. Ο ποιοτικός έλεγχος γίνεται μηχανικός (§4.4) |
| D15 | **Η δημοσίευση γίνεται με ρητό κουμπί από τον καταχωρητή** | Ένα κλικ παραπάνω, αλλά καμία έκπληξη στο δημόσιο repository |
| D16 | **Ο καταχωρητής βλέπει και επεξεργάζεται όλες τις εγγραφές των έργων του** | Μικρές ομάδες, μηδενική τριβή. Soft delete + temporal table καλύπτουν το ρίσκο |
| D17 | **Το storage είναι pluggable, με ρητά capabilities** — local / NAS / FTPS / **Azure Blob** / S3 — επιλέγεται ανά έργο | Άλλοι πελάτες έχουν NAS, άλλοι θέλουν cloud. Οι providers δεν είναι ισοδύναμοι (browse, signed URL, sideload) → το UI ρωτάει, δεν υποθέτει (§7.1) |
| D18 | **Πολλά έργα σε ένα deployment** (2026-10-05). Κάθε έργο έχει δική του σύνδεση Omeka S, δικό του storage, δικό του σχήμα, δικές του εγγραφές και δικούς του καταχωρητές. Ο χρήστης δουλεύει σε ένα έργο τη φορά | Ένας οργανισμός με πολλές συλλογές. Σχεδιασμός: `docs/superpowers/specs/2026-10-05-multi-project-design.md` |

---

## 3. Αρχιτεκτονική

### 3.1 Δομή solution

```
C:\EXEO\DocProTemplate\
├─ DocPro.Template.slnx
├─ PLAN.md
├─ Directory.Build.props          ← net10.0, Nullable, analyzers
├─ Directory.Packages.props       ← Central Package Management
├─ docs/
└─ src/
   ├─ DocPro.Core/                ← Result, audit, TimeProvider, common abstractions
   ├─ DocPro.DynamicForms/        ← FieldDefinition engine, validation, renderers
   ├─ DocPro.Storage/             ← IDocumentStorage + providers
   ├─ DocPro.Publishing/          ← IPublishingTarget, outbox contracts
   ├─ DocPro.Publishing.OmekaS/   ← η μία υλοποίηση
   ├─ DocPro.Data/                ← DbContext, entities, migrations
   ├─ DocPro.Web/                 ← Blazor Server + gov.gr theme
   ├─ DocPro.AppHost/             ← Aspire
   └─ DocPro.ServiceDefaults/
```

### 3.2 Ο κανόνας των ορίων

> **Τα engine projects δεν γνωρίζουν το UI, και δεν γνωρίζουν τον συγκεκριμένο πελάτη.**

`DocPro.Core`, `DynamicForms`, `Storage`, `Publishing*` δεν έχουν καμία αναφορά προς
`DocPro.Web`. Αυτά είναι τα υποψήφια NuGet packages (D3).

Ξεκινάμε ως projects στο ίδιο solution με αυστηρά όρια. **Η μετατροπή σε πακέτα μετά είναι
μισή μέρα· η εκ των υστέρων διόρθωση χαλασμένων ορίων είναι μήνας.**

### 3.3 Ροή ανά πελάτη

```
DocProTemplate  ──clone──►  DocPro.Alpha      (repo πελάτη Α)
                ──clone──►  DocPro.Beta       (repo πελάτη Β)

bugfix στο engine ──► bump DocPro.Publishing.OmekaS 1.2.0 → 1.2.1 στο csproj του πελάτη
```

Χρειάζεται private feed: GitHub Packages ή Azure Artifacts (δωρεάν σε αυτή την κλίμακα).

---

## 4. Μοντέλο δεδομένων

### 4.1 Metadata (ορίζει ο admin του πελάτη)

```
FormTemplate      (Id, Name, Version, State[Draft|Published], PublishedAt)

FieldDefinition   (Id, TemplateId, Key, LabelEl, LabelEn, FieldType,
                   IsRequired, IsSearchable, IsDeprecated, DisplayOrder,
                   GroupName, ValidationJson, DefaultValue, VocabularyId?)

Vocabulary        (Id, Name, ExternalId?)          ← controlled lists
VocabularyTerm    (Id, VocabularyId, Value, SortOrder, IsActive, ExternalId?)
TermVariant       (Id, TermId, Variant)            ← authority control (συγγραφείς)

PublishingMapping (Id, SourceKey, TargetTerm, TargetPropertyId, ValueType,
                   CustomVocabId?, Language, MultiValueStrategy, Transform?)
```

**FieldType:** `Text | MultilineText | Number | Date | Boolean | SingleSelect | MultiSelect | Files`

### 4.2 Δεδομένα

```
Document       core στήλες:
                 Id, Title, CategoryId, SubCategoryId, DocumentTypeId,
                 DocumentationDate, ScanningDate, Language,
                 Status, TemplateVersionId,
                 ExternalItemId?, SyncState, RowVersion, audit
               + CustomData json        ← EF Core 10 ComplexProperty().ToJson()
               + persisted computed columns για τα IsSearchable πεδία
               + SYSTEM_VERSIONING (temporal table = δωρεάν full audit history)

DocumentFile   (Id, DocumentId, SortOrder, StorageProvider, RelativePath,
                FileName, MimeType, SizeBytes, Checksum,
                ThumbnailPath?, ExternalMediaId?, IngestState)

Category / SubCategory / DocumentType
               + ExternalItemSetId       ← το ID στο Omeka, όχι string matching

SyncOutbox     (Id, DocumentId, Operation, PayloadHash, Attempts,
                NextAttemptAt, State, LastError, CreatedAt)

InstanceSetting (Section, Key, Value, IsSecret)     ← encrypted secrets
```

`PayloadHash` δίνει ταυτόχρονα **idempotency** στα retries και «μην ξαναστείλεις αν δεν άλλαξε
τίποτα».

`PagesCount` **δεν είναι πεδίο** — υπολογίζεται από τα `DocumentFile`.

### 4.3 Ρόλοι & κατάσταση

**Δύο ρόλοι, καμία έγκριση.** Η ταχύτητα προηγείται της εποπτείας (D14).

| Ρόλος | Μπορεί |
|---|---|
| **Καταχωρητής** | Δημιουργία, επεξεργασία και διαγραφή **όλων** των εγγραφών· ανέβασμα αρχείων· δημοσίευση |
| **Administrator** | Τα παραπάνω + ορισμός πεδίων, ρυθμίσεις, χρήστες, setup δημοσίευσης, reports |

Καμία εμβέλεια ανά συλλογή — το `CollectionPermission` **αφαιρέθηκε**. Η διαγραφή είναι
soft delete και το temporal table κρατάει πλήρες ιστορικό, οπότε τίποτα δεν χάνεται
πραγματικά.

> **Συνέπεια του D16 + auto-save:** δύο καταχωρητές στην ίδια εγγραφή θα γράφουν σιωπηλά ο
> ένας πάνω στον άλλο. Υποχρεωτικό: **`RowVersion` optimistic concurrency** με μήνυμα «η
> εγγραφή άλλαξε από άλλον χρήστη» και δυνατότητα επαναφόρτωσης. Προαιρετικό αργότερα:
> ένδειξη παρουσίας «ο Γ.Φ. επεξεργάζεται αυτή την εγγραφή».

**Κατάσταση εγγραφής — ένα bit, όχι workflow:**

```
Draft ──[κουμπί «Δημοσίευση»]──► Published
```

Το `Draft` υπάρχει **μόνο** επειδή έχουμε auto-save: ο καταχωρητής συμπληρώνει 3 από τα 12
πεδία και φεύγει. Χωρίς αυτό, η μισοτελειωμένη εγγραφή θα έφευγε για το δημόσιο repository.

Η μετάβαση γίνεται με **ρητό κουμπί «Δημοσίευση»** από τον καταχωρητή (D15) — blocking
validation των required πεδίων, και μετά enqueue στο outbox. Καμία οθόνη έγκρισης, κανένας
δεύτερος άνθρωπος.

### 4.4 Έλεγχος ποιότητας χωρίς ανθρώπινη εποπτεία

Αφού δεν υπάρχει Reviewer, ό,τι θα έπιανε αυτός πρέπει να το πιάνει ο κώδικας:

| Έλεγχος | Πότε | Συμπεριφορά |
|---|---|---|
| Required fields (`IsRequired`) | Στη Δημοσίευση | **Blocking** |
| Duplicate detection | Στο save | Προειδοποίηση, όχι μπλοκάρισμα |
| Λογικοί έλεγχοι (ημερομηνία στο μέλλον, κενά πεδία) | Στο save | Προειδοποίηση |
| **Report ανωμαλιών** για τον admin | On demand | «34 εγγραφές χωρίς συγγραφέα», «12 με ημερομηνία στο μέλλον» |
| Temporal table | Πάντα | Ποιος, πότε, τι — και rollback |

Το report ανωμαλιών είναι η αντικατάσταση του Reviewer: ο admin το κοιτάει όποτε θέλει,
χωρίς να μπαίνει εμπόδιο στη ροή καταχώρησης.

---

## 5. Δυναμικά πεδία — guardrails

Επειδή τα πεδία τα αλλάζει μη-προγραμματιστής σε production βάση με δεδομένα (D5).

### 5.1 Η θεμελιώδης εγγύηση: καμία αλλαγή πεδίου δεν καταστρέφει παλιά δεδομένα

Οι τιμές ζουν στη **JSON στήλη της ίδιας της εγγραφής**, με κλειδί το `Key`:

```json
{ "topos_ekdosis": "Θεσσαλονίκη", "arithmos_antitypon": 3 }
```

Το `FieldDefinition` είναι **μόνο οδηγίες εμφάνισης** — δεν είναι FK, δεν κατέχει τα δεδομένα.
Σβήνοντας τη γραμμή του, η JSON δεν αγγίζεται.

> **Ο κανόνας rendering:** η φόρμα ζωγραφίζεται από την **ένωση** των ενεργών πεδίων του
> template **και** των κλειδιών που υπάρχουν πραγματικά στη JSON της εγγραφής.
>
> Ό,τι υπάρχει στα δεδομένα, φαίνεται — πάντα. Ακόμα και ορφανά κλειδιά χωρίς
> `FieldDefinition` εμφανίζονται read-only κάτω από «Παλαιά πεδία», ποτέ δεν αποσιωπώνται.

### 5.2 Ανά σενάριο

| Ενέργεια admin | Παλιές εγγραφές |
|---|---|
| **Μετονομασία** | Τίποτα — αλλάζει μόνο το `LabelEl/En`, το `Key` μένει. Γι' αυτό τα ξεχωρίζουμε |
| **Κατάργηση πεδίου** | Η τιμή μένει. Read-only με σήμανση «καταργημένο». Συμμετέχει σε export και αναζήτηση. Στο Omeka δεν αφαιρείται αναδρομικά |
| **Αλλαγή τύπου** | Μόνο ασφαλείς διευρύνσεις (`Text→MultilineText`, `SingleSelect→MultiSelect`). `Text→Number` απαγορεύεται: το «περίπου 1850» θα έσπαγε |
| **Νέο πεδίο** | Οι παλιές δεν έχουν το κλειδί. Κενό, όχι σφάλμα |
| **Διαγραφή όρου από λίστα** | `IsActive=false`, ποτέ delete. Δεν προσφέρεται σε νέες, εμφανίζεται κανονικά στις παλιές |
| **Πεδίο γίνεται required** | Δεν ισχύει αναδρομικά — το required ελέγχεται μόνο στη Δημοσίευση της συγκεκριμένης εγγραφής |

### 5.3 Κανόνες

- **Καμία διαγραφή πεδίου με δεδομένα** — μόνο `IsDeprecated`
- **Το `Key` είναι αμετάβλητο** μετά το publish, και **δεν επαναχρησιμοποιείται ποτέ** — ούτε
  καταργημένο. Αλλιώς ένα νέο `topos_ekdosis` θα κληρονομούσε τιμές 400 παλιών εγγραφών με
  άλλο νόημα
- **`SingleSelect → MultiSelect`**: ο reader πρέπει να είναι ανεκτικός και να δέχεται και
  σκέτη τιμή και array, χωρίς one-off migration
- **Προειδοποίηση όταν πεδίο γίνεται required**: «4.312 εγγραφές δεν έχουν τιμή σε αυτό το
  πεδίο» — αλλιώς ο καταχωρητής θα βρεθεί ξαφνικά υποχρεωμένος να συμπληρώσει πεδίο που δεν
  ξέρει, ανοίγοντας παλιά εγγραφή για μια μικροδιόρθωση
- **Draft / Publish στο ίδιο το template**, με preview της φόρμας πριν φτάσει στους καταχωρητές
- **Template versioning** — κάθε `Document` ξέρει με ποια έκδοση γράφτηκε
- **Η αντιστοίχιση δημοσίευσης είναι βήμα του wizard δημιουργίας πεδίου** (§6.4)

Rendering: ένα `<DynamicField>` component με switch στο `FieldType`, που παράγει DevExpress
editors μέσα σε gov.gr-styled markup.

---

## 6. Δημοσίευση (Omeka S)

### 6.1 Προαιρετική δυνατότητα

`IPublishingTarget` με `TestConnectionAsync`, discovery (`ListItemSetsAsync / ListVocabulariesAsync /
ListResourceTemplatesAsync / ListPropertiesAsync`) και `PublishAsync / UpdateAsync / UnpublishAsync / IngestMediaAsync`.
Μία υλοποίηση: `OmekaSPublishingTarget`. Η κατάσταση `Disabled` σημαίνει «κανένα target».

> Η λέξη «Omeka» δεν εμφανίζεται στον πυρήνα. Δεν χτίζουμε plugin system — απλώς δεν
> κλειδώνουμε την πόρτα.

### 6.2 Κύκλος ζωής

```
Disabled ──► Configured ──► SchemaImported ──► Active
             (credentials    (item sets, vocabs,
              ελέγχθηκαν)     resource templates
                              εισήχθησαν από το Omeka)
```

Το `Active` απαιτεί τουλάχιστον μία επιτυχημένη εισαγωγή σχήματος. Η «Ανανέωση σχήματος»
(§6.5) δεν γυρίζει την κατάσταση πίσω· απλώς ξανατρέχει preview → apply.

Στο `Disabled`, **όλα** τα σχετικά κομμάτια εξαφανίζονται από το UI — όχι disabled κουμπιά:
βήμα αντιστοίχισης, sync badge, outbox dashboard, μενού δημοσίευσης.

### 6.3 Έλεγχος σύνδεσης σε 3 επίπεδα

1. **Προσβασιμότητα** — το BaseUrl απαντάει και είναι όντως Omeka S API
2. **Διαπιστευτήρια** — authenticated read περνάει με `key_identity` / `key_credential`
3. **Δικαίωμα εγγραφής** — ο χρήστης του API key μπορεί να δημιουργήσει item

> Το επίπεδο 3 είναι που πραγματικά μετράει: ένα read-only key περνάει τα 1 και 2 και σκάει
> στην πρώτη καταχώρηση.

Επαναλαμβανόμενο: Aspire health check + μόνιμο status chip στο admin header
(Ενεργό / Σφάλμα σύνδεσης / Ανενεργό).

### 6.4 Setup wizard

| Βήμα | |
|---|---|
| 1 | Ενεργοποίηση ναι / όχι |
| 2 | BaseUrl + keys → **Έλεγχος σύνδεσης (blocking)** |
| 3 | Γενικά: Rights, License, Resource Class, default `is_public` |
| 4 | **Εισαγωγή σχήματος:** preview (τι έρχεται, τι αποσύρεται, πόσα τεκμήρια παύουν να είναι δημοσιεύσιμα) → apply. Ορισμός ιεραρχίας κατηγορία/υποκατηγορία πάνω στα item sets |
| 5 | **Αντιστοίχιση πεδίων:** αυτόματη για ό,τι ήρθε από resource template· χειροκίνητη μόνο για τοπικά πεδία που θέλει κανείς να δημοσιεύσει εκ των υστέρων |
| 6 | **Dry-run:** preview του JSON payload + προαιρετικό test push ως private item που διαγράφεται μετά |

**Στη δημιουργία κάθε νέου πεδίου**, τελευταίο βήμα:

> Δημοσίευση: ⦿ Αντιστοίχιση σε property `[searchable dropdown από GET /api/properties]`
> ⦾ Μόνο τοπικά

Το dropdown τροφοδοτείται live από το instance → παίρνεις `property_id` + term + valid data
types χωρίς να πληκτρολογήσει κανείς τίποτα. **Κανένα hardcoded ID πουθενά.**

### 6.5 Εισαγωγή σχήματος αντί για provisioning

Το Omeka ορίζει το σχήμα (D12)· το DocPro το **εισάγει** και δεν δημιουργεί ποτέ δομή εκεί. Το
`IPublishingSchemaImportService` δουλεύει σε τρία βήματα, ώστε ο admin να **διαλέγει** τι εισάγεται
και να βλέπει τις συνέπειες *πριν* συμβούν (οθόνη `/admin/publishing/schema`):

| | |
|---|---|
| `LoadAsync()` | Τι προσφέρει το Omeka — item sets, resource templates με τα properties τους, custom vocabs — σημειωμένο «Νέο» / εισαγμένο / «Αποσυρμένο», με αρχική επιλογή ό,τι είναι εισαγμένο τώρα |
| `PreviewAsync(selection)` | Πόσες κατηγορίες / λεξικά / τύποι έρχονται, ποια τοπικά αποσύρονται, πόσα τεκμήρια παύουν να είναι δημοσιεύσιμα |
| `ApplyAsync(selection)` | Ξαναδιαβάζει το Omeka και εκτελεί την ίδια επιλογή |

**Επιλεκτική εισαγωγή** (`SchemaImportSelection`):

- Η προηγούμενη επιλογή δεν αποθηκεύεται πουθενά· διαβάζεται από τους συνδέσμους που άφησε η
  τελευταία εισαγωγή (ζωντανή κατηγορία/τύπος με εξωτερικό id, ενεργό πεδίο στην τρέχουσα φόρμα
  του τύπου μέσω του `PublishingMapping`). Ό,τι είναι νέο στο Omeka ξεκινά ανεπίλεκτο.
- Τα **υποχρεωτικά** properties ενός template (`o:is_required`) εισάγονται πάντα μαζί του — η
  οθόνη τα δείχνει στην ενότητα «Υποχρεωτικά (Omeka)», επιλεγμένα και κλειδωμένα.
- Ένα custom vocab που χρησιμοποιεί επιλεγμένο πεδίο εισάγεται υποχρεωτικά.
- **Αποεπιλογή = όπως αν το Omeka το είχε αφαιρέσει**: κατηγορία/τύπος → `IsRetired`, πεδίο →
  deprecated στη νέα έκδοση της φόρμας (οι τιμές των εγγραφών μένουν).
- Όλα τα λεξιλόγια properties εισάγονται ισότιμα — Dublin Core (`dcterms:`), `bibo:`, `foaf:` ή
  όποιο έχει εισαγάγει ο admin του Omeka. Το πρόθεμα του όρου τα ξεχωρίζει στην οθόνη (η
  ετικέτα δεν αρκεί: ένα template μπορεί να μετονομάσει οποιοδήποτε property).

Αντιστοιχίσεις:

- item set → `Category` (`Name` + `ExternalItemSetId`). Το Omeka δίνει επίπεδη λίστα· η
  ιεραρχία κατηγορία/υποκατηγορία (`SubCategory.CategoryId`) ορίζεται στο DocPro από τον admin
- custom vocab → `Vocabulary` + `VocabularyTerm` (`ExternalId` και στα δύο)
- resource template → `DocumentType` (`ExternalTemplateId`) + νέα έκδοση `FormTemplate` με ένα
  `FieldDefinition` ανά property. Το `PublishingMapping` (SourceKey → TargetTerm +
  TargetPropertyId) συμπληρώνεται αυτόματα κατά την εισαγωγή

**Αντικατάσταση = απόσυρση, ποτέ διαγραφή.** Τα `Category` / `SubCategory` / `DocumentType` είναι
FK στο `Document`. Το ταίριασμα γίνεται πρώτα με το εξωτερικό id και μετά με το όνομα· ό,τι
συνδεδεμένο με τον στόχο (`ExternalItemSetId`/`ExternalTemplateId`) δεν ταιριάξει παίρνει `IsRetired`.
Κατηγορίες/υποκατηγορίες που έφτιαξε ο admin τοπικά (χωρίς `ExternalItemSetId`) δεν αποσύρονται
ποτέ από την εισαγωγή — μια εισαγωγή μόνο templates δεν πρέπει να αφήνει το έργο χωρίς ενεργή
κατηγορία (2026-11-02). Οι τοπικές αποσύρονται/επανενεργοποιούνται χειροκίνητα από το
`/admin/categories` (`ICategoryService.SetRetiredAsync`/`SetSubCategoryRetiredAsync`)· οι συνδεδεμένες
μόνο από την εισαγωγή. Ό,τι αποσύρεται — φεύγει από τις επιλογές νέων εγγραφών, μένει ορατό
στις παλιές. Ίδια λογική με το `VocabularyTerm.IsActive` (§5.2).

**Η πύλη δημοσίευσης** είναι το `FormTemplate.SourceTemplateExternalId`: `null` σημαίνει τοπικό
σχήμα προ-Omeka και ο outbox worker το προσπερνά. Το `Document.TemplateVersionId` ήδη καρφώνει
κάθε τεκμήριο στην έκδοση με την οποία γράφτηκε, οπότε τα παλιά τεκμήρια εμφανίζονται σωστά με
τα δικά τους πεδία — απλώς δεν φεύγουν για το Omeka.

**Drift:** το Omeka θα αλλάξει μετά την πρώτη εισαγωγή. Η «Ανανέωση σχήματος» ξανατρέχει το ίδιο
preview → apply.

> Η αρχική σχεδίαση (Phase 4B/4F) έκανε το αντίθετο — `ProvisionAsync` / `CreateResourceTemplateAsync`
> έσπρωχναν item sets, vocabs και template από το DocPro προς το Omeka. Αφαιρέθηκε στις 2026-09-24.

### 6.6 Outbox

Το push **δεν** γίνεται inline στο save. Το κουμπί «Δημοσίευση» (§4.3) γράφει εγγραφή στο
`SyncOutbox` και επιστρέφει αμέσως· ένας `BackgroundService` την επεξεργάζεται με exponential
backoff, batching και rate limiting. Ο καταχωρητής δεν περιμένει ποτέ το Omeka.

- `SyncState` ανά εγγραφή με UI badge + κουμπί retry
- Admin σελίδα «Αποτυχημένοι συγχρονισμοί» με το `LastError`
- **Backfill:** bulk enqueue όλων των Approved εγγραφών με progress — απαραίτητο για
  ενεργοποίηση εκ των υστέρων
- **Nightly reconciliation** (read-only report, καμία αυτόματη διόρθωση)

### 6.7 Απενεργοποίηση

Σταματάει ο worker, **κρατιούνται** τα `ExternalItemId`, **δεν** διαγράφεται τίποτα
απομακρυσμένα. Αν ξαναανάψει, συνεχίζει από εκεί.

---

## 7. Αρχεία & storage

`IDocumentStorage` με providers: `LocalDisk`, `Smb` (NAS), `Ftps`, `AzureBlob`, `S3Compatible`.
Επιλογή από `InstanceSetting`.

**Azure Blob** (`Azure.Storage.Blobs`, MIT): ένα container ανά instance, blob name = το
`RelativePath`. Auth κατά σειρά προτίμησης — **Managed Identity** (`DefaultAzureCredential`) όταν
το app τρέχει σε Azure, αλλιώς connection string στο `InstanceSetting` (`IsSecret`).
Ποτέ σε `appsettings.json`.

### 7.1 Capabilities ανά provider

Οι providers **δεν είναι ισοδύναμοι**. Το `IDocumentStorage` εκθέτει `StorageCapabilities` και
το UI/publishing ρωτάει, δεν υποθέτει:

| Capability | LocalDisk | Smb | Ftps | AzureBlob | S3 |
|---|:--:|:--:|:--:|:--:|:--:|
| `CanBrowse` — δέντρο φακέλων για το import dialog | ✔ | ✔ | ✔ | ✔ (prefix = virtual folder) | ✔ |
| `CanSignUrl` — προσωρινό public URL | ✖ | ✖ | ✖ | ✔ (SAS) | ✔ (presigned) |
| `CanSideload` — ο Omeka βλέπει το ίδιο filesystem | ✔* | ✔* | ✖ | ✖ | ✖ |

\* μόνο αν είναι πράγματι mounted στον Omeka server.

Συνέπεια: το browse dialog της οθόνης καταχώρησης (`docs/entry-screen.md` §2.1) οδηγείται από
τα capabilities — για blob/S3 δείχνει prefixes αντί για πραγματικούς φακέλους, με μαζική
επιλογή και search αντί για βαθιά πλοήγηση.

### 7.2 Ingest στο Omeka — τρεις adapters πίσω από `IOmekaMediaIngester`

- **Multipart** (default, δουλεύει πάντα): `multipart/form-data`, το JSON σε form field `data`,
  τα αρχεία ως `file[0]`, `file[1]`…, και κάθε `o:media` entry με
  `{ "o:ingester": "upload", "file_index": "0" }` (string, όπως στο παράδειγμα των docs του Omeka —
  έτσι στέλνεται και στην υλοποίηση της 4G).
  Τα bytes περνούν **δύο φορές** από το δίκτυο: storage → app → Omeka.
- **File Sideload** (module `FileSideload`): αν το NAS είναι mounted στον Omeka server →
  `{ "o:ingester": "sideload", "ingest_filename": "..." }`. Μηδέν bytes μέσω HTTP.
  Υπάρχει και `sideload_dir` ingester για ολόκληρο φάκελο.
- **Signed URL** (core `url` ingester — *το cloud ισοδύναμο του sideload*): για `AzureBlob`/`S3`
  εκδίδουμε short-lived read-only SAS/presigned URL και στέλνουμε
  `{ "o:ingester": "url", "ingest_url": "<sas>", "o:source": "<καθαρό όνομα αρχείου>" }`.
  Ο Omeka κατεβάζει μόνος του απευθείας από το blob — τα bytes δεν περνούν από το app.
  Επιβεβαιωμένο από `Omeka\Media\Ingester\Url`: keys `ingest_url` (required, absolute URI),
  `o:source` (αλλιώς αποθηκεύεται το ίδιο το URL — **πάντα να το περνάμε**, για να μη γραφτεί
  το SAS token στη βάση του Omeka), `store_original` (default true).

**Προϋποθέσεις του Signed URL adapter** — να ελεγχθούν στο connection test (§6.3), όχι τη στιγμή
της δημοσίευσης:
- ο Omeka server έχει outbound δικτυακή πρόσβαση στο `*.blob.core.windows.net`
- το SAS lifetime καλύπτει όλη την ουρά του batch (ζητάμε το URL **ανά αρχείο, τη στιγμή του
  ingest** από το outbox worker — όχι εκ των προτέρων για όλο το batch)

### 7.3 Σερβίρισμα στον viewer

Όταν `CanSignUrl`, ο viewer παίρνει SAS URL και ο browser κατεβάζει **απευθείας από το blob** —
το Blazor Server circuit δεν κάνει proxy megabytes. Όταν δεν υπάρχει (local/NAS/FTPS), σερβίρεται
από endpoint της εφαρμογής με auth check.

**UI:** ordered gallery με drag-to-reorder, bulk drop πολλών αρχείων, **natural sort** στο
auto-ordering (`p1, p2, p10` — όχι `p1, p10, p2`). Thumbnail strip + πλοήγηση με βελάκια στο
viewer.

**Thumbnails:** αρχικά μόνο για raster μέσω SkiaSharp. Για PDF, γενικό εικονίδιο στα drafts,
native browser viewer (`<iframe>`) στην καταχώρηση, και thumbnails από το Omeka για τα
συγχρονισμένα. Το `PDFtoImage` προστίθεται μόνο αν ενοχλήσει.

---

## 8. UI / UX

**Theme:** επέκταση του `DxThemes` προσέγγισης με gov.gr tokens — μπλε `#003375`, typography,
spacing, flat borders. Look & feel, όχι επίσημη συμμόρφωση (D8).

**Οθόνη καταχώρησης** (η σημαντικότερη οθόνη του προϊόντος):

- Split-screen: viewer αριστερά (zoom, rotate, page navigation), δυναμική φόρμα δεξιά
- **Keyboard-first:** σωστό tab order, autocomplete παντού, `Αποθήκευση & Νέο`,
  `Δημοσίευση & Νέο` — η συνηθισμένη ροή πρέπει να κλείνει με ένα πλήκτρο
- **«Αντιγραφή από προηγούμενο»** — ο καταχωρητής περνάει 80 σελίδες του ίδιου βιβλίου και
  αλλάζει μόνο τον αριθμό σελίδας. Αυτό είναι το #1 productivity feature
- Auto-save draft

**Grid:** server-side paging από μέρα 1. Όχι client-side φόρτωμα όλου του dataset.

**Localization:** resx (el / en) από την πρώτη μέρα. Καμία ελληνική συμβολοσειρά hardcoded.

---

## 9. Stack

**Βάση:** net10.0 / C# 14 · Blazor Server (interactive) · SQL Server + EF Core 10 · Aspire ·
ASP.NET Identity · SQL Project (.dacpac)

| Χρήση | Επιλογή |
|---|---|
| Resilience στα HTTP calls | `AddStandardResilienceHandler()` |
| Background jobs | Outbox table + `BackgroundService` |
| Object storage | **Azure.Storage.Blobs** (MIT) + `Azure.Identity` για Managed Identity |
| Raster thumbnails | **SkiaSharp** (MIT) |
| PDF rendering (αν χρειαστεί) | **PDFtoImage** (MIT, wrapper του PDFium/BSD-3) |
| Mapping | Mapperly (source-gen) |
| Tests | xUnit v3 + Testcontainers (SQL Server) + Respawn + **WireMock.Net** για fake Omeka |
| Secrets | `InstanceSetting` encrypted ή Key Vault |

### Απαγορευμένα

| ❌ | Γιατί |
|---|---|
| `net8.0` / `net9.0` | EOL 2026-11-10 |
| **ImageSharp** | Six Labors split license — θέλει πληρωμή σε commercial χρήση |
| **Magick.NET για PDF** | Delegate-άρει σε **Ghostscript (AGPL)** |
| MediatR (>12.5.0), AutoMapper (>14.0), FluentAssertions 8+, MassTransit v9 | Απαιτούν πλέον εμπορική άδεια |
| Swashbuckle / `AddSwaggerGen` | Νεκρό — built-in `AddOpenApi()` |
| EF InMemory provider σε tests | Testcontainers |
| Secrets σε `appsettings.json` | βλ. §11 |

---

## 10. Φάσεις

| # | Περιεχόμενο |
|---|---|
| **0** | **Spike (1–2 μέρες):** multipart upload σε πραγματικό Omeka· επιβεβαίωση συμπεριφοράς `PUT /api/items` με media (§11)· δοκιμή του `url` ingester με SAS (§7.2)· επιλογή endpoints για τον 3-επίπεδο έλεγχο σύνδεσης |
| **1** | Σκελετός: solution & όρια projects, Identity + 2 ρόλοι, `InstanceSetting`, gov.gr theme, `IDocumentStorage` |
| **2** | **Metadata engine:** `FieldDefinition` CRUD, `<DynamicField>` renderer, validation, template versioning, guardrails (§5) |
| **3** | **Καταχώρηση** — split-screen viewer, ordered gallery, keyboard-first, «αντιγραφή από προηγούμενο», drafts. *Η φάση που κρίνει το προϊόν· θα υποτιμηθεί· να πάρει τον περισσότερο χρόνο* |
| **4** | **Δημοσίευση:** `IPublishingTarget`, setup wizard, εισαγωγή σχήματος, mapping, dry-run, outbox worker, sync dashboard, backfill |
| **5** | Bulk import CSV, export, search, statistics, **report ανωμαλιών** (§4.4), reconciliation |

Κάθε φάση κλείνει με ένα commit πριν ξεκινήσει η επόμενη.

### Κατάσταση Φάσης 1 (2026-09-18)

| | |
|---|---|
| ✅ | Solution 9 projects, CPM, `global.json` σε 10.0.301 |
| ✅ | Όρια engine projects — επιβάλλονται από το build (`DOCPRO0001`), επαληθευμένο |
| ✅ | Package source mapping· το DevExpress token μένει εκτός repo |
| ✅ | Blazor Server + Identity, `DocProDbContext` σε SQL Server, `DocProRoles` (2 ρόλοι) |
| ✅ | DevExpress Fluent με accent `#003375` + `govgr.css` (tokens μόνο) |
| ✅ | Aspire AppHost με SQL Server container |
| ✅ | Seeding ρόλων + πρώτου administrator (`IdentitySeeder`, idempotent, από `Seed:AdminEmail`/`Seed:AdminPassword`) |
| ✅ | Απενεργοποίηση self-registration — τους χρήστες τους δημιουργεί ο admin |
| ✅ | `InstanceSetting` + encryption (Data Protection, keys στη βάση) |
| 🟨 | `IDocumentStorage`: interface + `StorageCapabilities` + FileSystem (LocalDisk/Smb) + Ftps (FluentFTP) — AzureBlob/S3Compatible εκκρεμούν, tests στο `tests/DocPro.Storage.Tests` |
| ✅ | Πλήρες gov.gr theme — top-bar header (αντί sidebar, βλ. `docs/entry-screen.md`), τυπογραφία/κουμπιά σε `app.css`, gov.gr χρώματα σε επεξεργασμένα σφάλματα |
| ✅ | resx localization (el default / en) — 6 app/layout αρχεία + 12 "core" σελίδες Identity· τα ~26 self-service Manage/2FA/passkey/external-login αρχεία μένουν αγγλικά (βλ. §12) |

### Κατάσταση Φάσης 2 (2026-09-19)

| | |
|---|---|
| ✅ | Domain model: `FormTemplate`/`FieldDefinition`/`Vocabulary`/`VocabularyTerm` σε `DocPro.DynamicForms` (καμία εξάρτηση σε EF) |
| ✅ | Guardrails: `FieldKeyValidator`, `FieldTypeCompatibility` (ασφαλείς διευρύνσεις μόνο), `MultiSelectValueReader` — με tests στο `tests/DocPro.DynamicForms.Tests` |
| ✅ | EF entities/configs στο `DocPro.Data/Metadata/`, migration `AddMetadataEngine`, επαληθευμένο σε πραγματική SQL Server |
| ✅ | `FormTemplateService`: snapshot-per-publish versioning (Publish = state flip, ποτέ ξαναγράφεται· νέο Draft = clone του τελευταίου Published), απαγόρευση επαναχρησιμοποίησης `Key`, όλες οι δομικές αλλαγές μόνο σε Draft — επαληθευμένο χειροκίνητα end-to-end |
| ✅ | `<DynamicField>`/`<DynamicForm>` Razor components στο `DocPro.DynamicForms` (RCL, αναφορά σε `DevExpress.Blazor`) — κανόνας ένωσης §5.1 (ενεργά + καταργημένα-με-τιμή + ορφανά κλειδιά) |
| ✅ | **Phase 2C — admin CRUD UI**: `/admin/fields` (`DxGrid` PopupEditForm για `FieldDefinition` — προσθήκη/επεξεργασία/αναδιάταξη Up-Down/κατάργηση-επανενεργοποίηση, καρτέλα «Προεπισκόπηση» με πραγματικά δεδομένα Draft αντί του παλιού throwaway `/admin/dynamic-form-preview`, κουμπί Δημοσίευση), `/admin/vocabularies` (master-detail `Vocabulary`/`VocabularyTerm`, όροι ποτέ δεν διαγράφονται — μόνο ανενεργοποιούνται) — επαληθευμένο end-to-end μέσω σεναρίου κονσόλας πάνω στην πραγματική SQL Server |
| ⬜ | Προειδοποίηση «Χ εγγραφές χωρίς τιμή» όταν πεδίο γίνεται υποχρεωτικό (§5.3) — χρειάζεται τον πίνακα `Document`, Phase 3 |

### Κατάσταση Φάσης 3 (2026-09-19)

Χωρίζεται σε 3A (μοντέλο δεδομένων + guardrails + lookup CRUD, αυτό το πέρασμα) / 3B (η ίδια η
οθόνη καταχώρησης, `docs/entry-screen.md`) / 3C (λίστα εγγραφών με server-side paging + αναζήτηση).

| | |
|---|---|
| ✅ | Domain model: `Document`/`DocumentFile`/`Category`/`SubCategory`/`DocumentType` στο `DocPro.Data/Cataloguing/` (όχι σε engine project — δεδομένα πελάτη, όχι επαναχρησιμοποιήσιμος μηχανισμός), migration `AddCataloguingEngine`, `SYSTEM_VERSIONING` στο `Documents` (επαληθευμένο ότι δημιουργεί πραγματικό `DocumentsHistory` στη SQL Server) |
| ✅ | `Document.CustomData`: `IDictionary<string, JsonElement>` σε στήλη JSON — storage shape, όχι το `Dictionary<string, object?>` shape που καταναλώνει `DynamicForm`/`MultiSelectValueReader`· η FieldType-aware μετατροπή μένει για το Phase 3B δίπλα στην οθόνη καταχώρησης |
| ✅ | Αναζήτηση σε `CustomData`: αποφασίστηκε query-time `JSON_VALUE`/LINQ αντί για dynamic persisted computed columns (§4.2/D13) — λιγότερο ρίσκο τώρα, οι πραγματικές computed columns/indexes μένουν ως τεκμηριωμένη διέξοδος όταν χρειαστεί όγκος |
| ✅ | `DocumentService`: Draft με `TemplateVersionId` καρφωμένο στο τελευταίο Published πρότυπο, blocking validation υποχρεωτικών πεδίων στη Δημοσίευση (χωρίς un-publish — ξαναδημοσίευση = no-op), `RowVersion` optimistic concurrency, soft delete, duplicate/future-date προειδοποιήσεις (§4.4), αρχεία με reorder — επαληθευμένο end-to-end σε πραγματική SQL Server (σενάριο κονσόλας, ίδιο μοτίβο με Phase 2A) |
| ✅ | `ICategoryService`/`IDocumentTypeService`: CRUD για τα τρία lookups, delete guarded με ρητό `AnyAsync` (ίδια διόρθωση με το `VocabularyService.DeleteAsync` του Phase 2C — το `DeleteBehavior.Restrict` από μόνο του δεν αρκεί) |
| ✅ | Admin CRUD: `/admin/categories` (master-detail `Category`/`SubCategory`), `/admin/document-types` |
| ⬜ | `Document.ExternalItemId`/`SyncState` (§4.2) — αφαιρέθηκαν από αυτό το πέρασμα σκόπιμα, αφορούν το Phase 4 (outbox/δημοσίευση) και προστίθενται τότε με δικό τους migration |
| ✅ | **Phase 3B-1 — φόρμα καταχώρησης (χωρίς viewer ακόμα)**: `/documents/new` + `/documents/{id}`, `DocumentFormValueMapper` (γέφυρα `CustomData` JSON ↔ `Dictionary<string, object?>` του `DynamicForm`, FieldType-aware), `<DynamicForm>` δεμένο σε πραγματικό `Document` με σωστά `VocabularyTermsByVocabularyId` (κενό gap που έχει ακόμα το preview tab του `/admin/fields`), auto-save με debounce, inline duplicate hint, «Αντιγραφή από προηγούμενο» (πεδία εκτός Τίτλου, από την τελευταία *δημοσιευμένη* εγγραφή του χρήστη — `GetLastPublishedByUserAsync`), προεπιλογή Συλλογής/Τύπου νέας εγγραφής από την πιο πρόσφατη εγγραφή του χρήστη ανεξαρτήτως κατάστασης (`GetMostRecentByUserAsync`), Αποθήκευση/Δημοσίευση/…&Νέο — επαληθευμένο end-to-end σε πραγματική SQL Server + curl |
| ✅ | **Phase 3B-2a — upload, thumbnails, serving, λίστα αρχείων**: `<DxFileInput>`→`IDocumentStorage` (χωρίς ξεχωριστό Web API controller, σε αντίθεση με `DxUpload`), `IThumbnailGenerator`/`SkiaThumbnailGenerator` στο `DocPro.Storage` (raster→JPEG ~320px), endpoints `/files/{id}` και `/files/{id}/thumbnail` (`RequireAuthorization`, καμία ανά-συλλογή εξουσιοδότηση — D16), λίστα αρχείων με Up/Down/Διαγραφή (ίδιο μοτίβο με το `DisplayOrder` του `/admin/fields`) — επαληθευμένο end-to-end (πραγματικό PNG/JPEG μέσω SQL Server + curl με πραγματικό storage). Βρέθηκε ότι το `SKBitmap.Decode(Stream)` κλείνει το stream που του δίνεις· ο `SkiaThumbnailGenerator` αντιγράφει πρώτα σε δικό του buffer ώστε να μην κλείνει το stream του caller |
| ✅ | **Phase 3B-2b — split-screen viewer**: `MediaViewer.razor` (νέο component) με page rail thumbnails (ενεργό αρχείο, Up/Down — **όχι drag-and-drop**: τα επίσημα docs του Blazor λένε ρητά ότι drag-and-drop θέλει JS interop με το HTML Drag and Drop API, οπότε το πραγματικό drag μετατέθηκε στο Phase 3B-3 μαζί με το πληκτρολόγιο, ως ένα πέρασμα JS interop αντί για δύο) και viewer canvas (zoom/rotate μέσω CSS `transform`, PDF μέσω `<iframe>` — καμία JS interop χρειάστηκε τελικά), σταθερή αναλογία 45/55 (μετακινούμενος splitter μένει για το 3B-3) — επαληθευμένο δομικά μέσω curl με πραγματική εγγραφή δύο αρχείων (PNG + PDF) |
| ✅ | **Phase 3B-3 — πληκτρολόγιο**: `DocumentEntry.razor.js` (πρώτο collocated JS interop module γραμμένο για αυτό το app — υπάρχει ήδη ένα `PasskeySubmit.razor.js` από το Identity scaffolding, αλλά διαφορετικό μοτίβο/custom element), `Ctrl+S`/`Ctrl+Enter`/`Ctrl+D`/`F2`/`Alt+←→`/`Ctrl +/-/0` μέσω `DotNetObjectReference`+`[JSInvokable]`, `MediaViewer`'s zoom/rotate/prev-next έγιναν `public` για κλήση μέσω `@ref`. **Δεν επαληθεύτηκε διαδραστικά** — δεν υπάρχει browser automation σε αυτό το sandbox· επαληθεύτηκε μόνο ότι το script σερβίρεται σωστά και η σελίδα δεν σκάει. Ο χρήστης πρέπει να το δοκιμάσει σε πραγματικό browser πριν το εμπιστευτεί. Drag-to-reorder και μετακινούμενος/persisted splitter **δεν προγραμματίστηκαν** — καθαρό UX polish πάνω σε λειτουργίες που ήδη δουλεύουν πλήρως (Up/Down, σταθερή αναλογία 45/55) |
| ✅ | **Phase 3C — λίστα εγγραφών**: `/documents`, νέο `DocumentService.SearchAsync` (φίλτρα Τίτλος/Συλλογή/Τύπος/Κατάσταση, `DocumentSummary` προβολή με join σε Category/SubCategory/DocumentType — το `Document` σκόπιμα δεν έχει navigation properties σε αυτά, ίδιο στυλ με τα υπόλοιπα entities), server-side paging με χειροκίνητο pager (Προηγούμενη/Επόμενη) αντί για `EntityInstantFeedbackSource` (θα απαιτούσε άμεση πρόσβαση σε `DbContext` από τη σελίδα, σπάζοντας τον κανόνα "μόνο services αγγίζουν persistence" που κρατάει σε όλο το app) ή `GridCustomDataSource` (άγνωστο API, μη επαληθεύσιμο διαδραστικά εδώ) — επαληθευμένο end-to-end σε πραγματική SQL Server + curl. **Διόρθωση εμβέλειας**: η πλήρης αναζήτηση σε `IsSearchable` custom πεδία (`JSON_VALUE` σε ό,τι έχει σημαδέψει ο admin) είναι ρητά Phase 5 δουλειά στο §10 του αρχικού πλάνου, όχι Phase 3 — αυτή η λίστα κάνει μόνο Τίτλο+lookups, όχι πλήρη αναζήτηση |

### Κατάσταση Φάσης 4 (2026-09-19)

**Δεν υπάρχει πραγματικό instance Omeka S σε αυτό το sandbox** — σε αντίθεση με κάθε προηγούμενη
φάση (πραγματική SQL Server, πραγματικό filesystem, πραγματικός τοπικός web server), οπότε αυτή η
φάση χτίστηκε πάνω σε **WireMock.Net** (ήδη προδιαγεγραμμένο στο §9 ως το εργαλείο για «fake
Omeka» στα tests), όχι πραγματική επαλήθευση. Το Phase 0 spike του §10 (ποτέ δεν έγινε στην
πράξη σε αυτό το project) προόριζε να επιβεβαιώσει ακριβώς αυτά τα πράγματα σε πραγματικό Omeka
πριν χτιστεί το publishing — δεν συνέβη, οπότε ό,τι ακολουθεί βασίζεται στην τεκμηρίωση του Omeka
S + στη δική μου γνώση του JSON-LD format, όχι σε επιβεβαιωμένη συμπεριφορά.

| | |
|---|---|
| ✅ | **Phase 4A — contracts + έλεγχος σύνδεσης**: `IPublishingTarget`/`ConnectionTestResult`/`PublishingState` στο `DocPro.Publishing` (η λέξη Omeka δεν εμφανίζεται εκεί — §6.1)· `OmekaApiClient`/`OmekaSPublishingTarget` στο `DocPro.Publishing.OmekaS` με τον 3-επίπεδο έλεγχο του §6.3 (Προσβασιμότητα/Διαπιστευτήρια/Δικαίωμα εγγραφής — το τρίτο επίπεδο δημιουργεί ένα ιδιωτικό δοκιμαστικό item και το διαγράφει αμέσως)· `PublishingTargetResolver` στο `DocPro.Data/Publishing/` (ίδιο μοτίβο με το `DocumentStorageResolver` — το engine project δεν μπορεί να ξέρει για `InstanceSetting`, οπότε η γέφυρα ζει στο Data)· `/admin/publishing` (βήματα 1-2 του wizard §6.4 μαζί, χωρίς ακόμα provisioning/mapping/dry-run)· `key_identity`/`key_credential` ως query params (επιβεβαιωμένο από τα developer docs του Omeka)· 5 tests με πραγματικό `WireMockServer` που επιβεβαιώνουν short-circuit στο unreachable/401/403 και το πλήρες happy path με cleanup του δοκιμαστικού item |
| ✅ | **Phase 4B — provisioning (item sets + custom vocabs)**: `ProvisioningRequest`/`ProvisioningResult`/`ProvisioningItemSetRequest`/`ProvisioningVocabularyRequest`/κ.λπ. στο `DocPro.Publishing` (ξανά, χωρίς αναφορά σε `Category`/`Vocabulary` — μόνο `CorrelationKey` strings)· `OmekaSPublishingTarget.ProvisionAsync` υλοποιημένο: λύνει το `property_id` του `dcterms:title` **live** μέσω `GET /api/properties?term=dcterms:title` (ποτέ hardcoded, §11 pitfall 2) και το ξαναχρησιμοποιεί για όλα τα item sets στο batch, μετά `POST /api/item_sets` / `POST /api/custom_vocabs` ανά εγγραφή με isolation αποτυχιών (μία αποτυχημένη εγγραφή δεν σταματά το batch)· νέο `PublishingProvisioningService` στο `DocPro.Data/Publishing/` (ίδιο μοτίβο σύνθεσης με το `PublishingTargetResolver`) διαβάζει τα μη-provisioned `Category`/`SubCategory`/`DocumentType`/`Vocabulary`, χτίζει το request, γράφει πίσω τα `ExternalItemSetId`/`ExternalId` (καμία νέα migration — οι στήλες υπήρχαν ήδη από τη Φάση 3)· νέα ενότητα «Provisioning» στο `/admin/publishing` με μετρητές εκκρεμών/ολοκληρωμένων + λίστα αποτυχιών· 9 tests (5 από 4A + 4 νέα) με πραγματικό `WireMockServer`, όλα περνάνε· επαληθεύτηκε end-to-end σε πραγματική SQL Server + curl (μετρητές "0/1" εμφανίστηκαν σωστά για seeded Category/Vocabulary). **Σκόπιμα εκτός εμβέλειας**: δημιουργία resource template (αφήνεται για τη Φάση 4C μαζί με το field mapping, αφού ένα template χωρίς αντιστοιχισμένα properties δεν έχει νόημα)· `VocabularyTerm.ExternalId` παραμένει άγγιχτο (το Omeka custom vocab τύπου "Terms" δεν έχει per-term id) |
| ✅ | **Phase 4C — αντιστοίχιση πεδίων σε properties**: `PublishingPropertyOption` στο `DocPro.Publishing`· `OmekaSPublishingTarget.ListPropertiesAsync` διαβάζει `/api/vocabularies` μία φορά (χάρτης id→prefix) και σελιδοποιεί πλήρως το `/api/properties` (ποτέ μόνο η σελίδα 1 — §11 pitfall 1), προτιμώντας ένα έτοιμο `o:term` και αλλιώς χτίζοντας `{prefix}:{local_name}`, παραλείποντας properties με άγνωστο λεξικό αντί να μαντεύει· νέα οντότητα `PublishingMapping` (+ `PublishingValueType`/`MultiValueStrategy` enums) στο `DocPro.DynamicForms`, keyed by `FieldDefinition.Key` (όχι Id — ισχύει σε όλες τις εκδόσεις προτύπου, §5.1)· νέο migration `AddPublishingMapping` (πρώτο πραγματικό migration της Φάσης 4 — οι 4A/4B δεν χρειάστηκαν κανένα)· νέο `FieldMappingService` στο `DocPro.Data/Publishing/`· το `/admin/fields` δείχνει τώρα, ανά πεδίο (εκτός `FieldType.Files`), ένα checkbox «Δημοσίευση σε property» + searchable dropdown από τα ζωντανά properties + επιλογή τύπου τιμής/γλώσσας/πολλαπλών τιμών· 13 tests (9 από πριν + 4 νέα) με πραγματικό `WireMockServer`, όλα περνάνε. **Bug που βρέθηκε και διορθώθηκε σε αυτό το πέρασμα** (επηρέαζε ήδη τις Φάσεις 4A/4B, όχι μόνο τη 4C): το `AddStandardResilienceHandler()` μπορεί να πετάξει `Polly.Timeout.TimeoutRejectedException` αντί για `HttpRequestException` όταν εξαντλούνται τα retries — τα tests δεν το έπιαναν ποτέ γιατί χτίζουν το `OmekaApiClient` με απλό `HttpClient`, χωρίς τον resilience handler. Βρέθηκε μέσω curl στο πραγματικό app (500 σφάλμα στο `/admin/fields` με Omeka ενεργοποιημένο αλλά μη προσβάσιμο). Διορθώθηκε σε όλα τα σημεία δικτύου του `OmekaSPublishingTarget` με ένα κοινό `IsTransientFailure` helper. **Σκόπιμα εκτός εμβέλειας**: resource template generation (χρειάζεται ολοκληρωμένο mapping πρώτα, Phase 4D)· αν ένα πεδίο αντιστοιχιστεί πριν provisioned το λεξικό του, το `CustomVocabId` μένει null μέχρι να ξανααποθηκευτεί το mapping — δεν υπάρχει auto-refresh |
| ✅ | **Phase 4D — dry-run**: νέα `DocumentPublishingSnapshot`/`DocumentPublishingFieldValue`/`DryRunPreviewResult`/`DryRunPushResult` στο `DocPro.Publishing` (το `ValueType`/`MultiValueStrategy` περνάνε ως plain strings/bool, όχι τα enums του `DocPro.DynamicForms` — ίδιος λόγος με το `CorrelationKey` της 4B: αποφυγή νέου cross-engine dependency)· `OmekaSPublishingTarget.BuildDryRunPreviewAsync`/`TestPushAsync` χτίζουν το πραγματικό payload (τίτλος → `dcterms:title` με live-resolved property id, `o:item_set` από τα ήδη provisioned item sets, ανά mapped πεδίο value object ανά `ValueType`/`Language`/`MultiValueStrategy`, με warnings αντί για throw όταν κάτι δεν επιλύεται — π.χ. CustomVocab χωρίς provisioned λεξικό)· `TestPushAsync` κάνει το ίδιο create-then-delete idiom με το connection test· νέο `DryRunService` στο `DocPro.Data/Publishing/` συνθέτει το snapshot από πραγματικό `Document` (μέσω `DocumentFormValueMapper.ToFormValues`, ήδη υπάρχον) + `PublishingMappings` + τα item sets Category/SubCategory/DocumentType· νέα ενότητα «Δοκιμαστική εκτέλεση» στο `/admin/publishing` με επιλογέα εγγραφής, προεπισκόπηση JSON, και δοκιμαστική δημοσίευση· 19 tests (13 από πριν + 6 νέα) με πραγματικό `WireMockServer`, όλα περνάνε· επαληθεύτηκε end-to-end με seeded Category/DocumentType/FormTemplate/Document/PublishingMapping (μέσω scratch console app, όχι raw SQL — ο πίνακας `Documents` είναι temporal + έχει `rowversion`) + curl, η ενότητα εμφανίστηκε σωστά με την εγγραφή στον επιλογέα. **Σκόπιμα εκτός εμβέλειας**: resource template generation (ξεχωριστή δουλειά τώρα που υπάρχει mapping, όχι προαπαιτούμενο πια)· `Document.ExternalItemId`/outbox worker παραμένουν Phase 4E+ δουλειά — το dry-run είναι σκόπιμα το μόνο σημείο που κάνει άμεσο push, ακριβώς επειδή δεν υπάρχει πού να αποθηκευτεί μόνιμο id ακόμα |
| ⬜ | **Ανεπιβεβαίωτες υποθέσεις προς έλεγχο όταν υπάρξει πραγματικό instance**: το ακριβές JSON-LD shape για items/item-sets/properties (`o:item_set`, `o:media`, `type: literal\|uri\|resource`) δεν επιβεβαιώθηκε ποτέ σε πραγματικό Omeka αυτή τη φορά· το §11 pitfall 7 (αν το `PUT /api/items` πράγματι σβήνει το `o:media` χωρίς να συμπεριλάβεις τα υπάρχοντα) παραμένει ρητά «προς επιβεβαίωση»· το JSON body του `POST /api/custom_vocabs` (`{"o:label", "o:terms"}` με τα terms newline-joined) δεν τεκμηριώνεται πουθενά δημόσια από το CustomVocab module· ότι το `dcterms:title` πράγματι επιστρέφεται από `GET /api/properties?term=dcterms:title` δεν έχει δοκιμαστεί σε πραγματικό Omeka· αν το `/api/properties` πράγματι επιστρέφει ένα έτοιμο `o:term` ή μόνο `o:local_name`+`o:vocabulary` δεν επιβεβαιώθηκε πουθενά δημόσια· **νέο από τη 4D**: το `"o:item_set": [{"o:id": "..."}]` shape για να συνδεθεί ένα item με item sets κατά τη δημιουργία είναι βασισμένο στο γενικό idiom αναφοράς του Omeka, όχι σε τεκμηριωμένο παράδειγμα |
| ✅ | **Phase 4E — outbox worker: η δημοσίευση γίνεται πραγματική**: διορθώθηκε η υπογραφή `IPublishingTarget.PublishAsync`/`UnpublishAsync` — στο 4A ήταν `PublishAsync(int documentId, ...)`, αδύνατο να υλοποιηθεί ποτέ όπως ήταν γραμμένο χωρίς να σπάσει το engine boundary· τώρα παίρνουν `DocumentPublishingSnapshot`/`externalItemId` όπως το `BuildDryRunPreviewAsync` ήδη έκανε. `OmekaSPublishingTarget.PublishAsync` ξαναχρησιμοποιεί το `BuildPayloadBodyAsync` της 4D αυτούσιο (`POST api/items`, **χωρίς** το delete-μετά του `TestPushAsync`)· `UnpublishAsync` κάνει `DELETE api/items/{id}`, με 404 να μετράει ως επιτυχία (idempotent). Το `DryRunService.BuildSnapshotAsync` έγινε το νέο κοινό `PublishingSnapshotBuilder` στο `DocPro.Data/Publishing/`, μοιρασμένο τώρα ανάμεσα στο dry-run και τον worker. Νέες στήλες `Document.ExternalItemId`/`SyncState` + νέος πίνακας `SyncOutboxes` (migration `AddOutbox` — **ξαναφτιάχτηκε μία φορά** επειδή το πρώτο πέρασμα είχε `DbSet<SyncOutbox> SyncOutbox` ενικό, μετά μετονομάστηκε σε `SyncOutboxes` πληθυντικό *μετά* το migration, δημιουργώντας mismatch· λύθηκε με rollback+remove+regenerate πριν committaristεί οτιδήποτε). Το `DocumentService.PublishAsync` γράφει τώρα εγγραφή στο outbox (μόνο αν υπάρχει ενεργό target — η δημοσίευση παραμένει προαιρετική, D7) ατομικά με το flip του Status. Νέο `PublishingOutboxWorker : BackgroundService` (το πρώτο background service σε αυτό το codebase — δεν υπήρχε κανένα προηγούμενο μοτίβο, το πλησιέστερο ήταν το `CreateAsyncScope()` idiom του `IdentityRevalidatingAuthenticationStateProvider`)· `PeriodicTimer` 10 δευτερολέπτων, batch έως 10 εγγραφές, exponential backoff (`min(2^attempts × 10s, 30min)`), `Failed` μετά από 5 προσπάθειες. Μία γραμμή κατάστασης συγχρονισμού στο `DocumentEntry.razor` δίπλα στο κουμπί «Δημοσίευση». 25 tests (19 από πριν + 6 νέα) με πραγματικό `WireMockServer`, όλα περνάνε· **επαληθεύτηκε πραγματικό end-to-end σενάριο**: πραγματικό `WireMockServer` process σε ξεχωριστή διεργασία (σταθερή θύρα 9191) + seeded Category/DocumentType/FormTemplate/Document μέσω scratch console app που καλεί απευθείας `DocumentService.PublishAsync` + το πραγματικό `DocPro.Web` (με τον πραγματικό worker μέσα του) έτρεχε ταυτόχρονα· μετά από ένα tick του worker, το `Document` έδειξε `SyncState=Synced`, `ExternalItemId="999"` (από το WireMock stub) και το `SyncOutboxes` row `State=Completed`. **Σκόπιμα εκτός εμβέλειας**: admin σελίδα «Αποτυχημένοι συγχρονισμοί», κουμπί χειροκίνητου retry, backfill ήδη-δημοσιευμένων εγγραφών, nightly reconciliation, re-queue συγχρονισμού όταν επεξεργάζεται ήδη-δημοσιευμένη εγγραφή, και resource template generation — όλα Phase 4F+. Το `/documents` list δεν άλλαξε καθόλου σε αυτό το πέρασμα |
| ⬜ | **Ανεπιβεβαίωτες υποθέσεις προς έλεγχο όταν υπάρξει πραγματικό instance**: το ακριβές JSON-LD shape για items/item-sets/properties (`o:item_set`, `o:media`, `type: literal\|uri\|resource`) δεν επιβεβαιώθηκε ποτέ σε πραγματικό Omeka αυτή τη φορά· το §11 pitfall 7 (αν το `PUT /api/items` πράγματι σβήνει το `o:media` χωρίς να συμπεριλάβεις τα υπάρχοντα) παραμένει ρητά «προς επιβεβαίωση»· το JSON body του `POST /api/custom_vocabs`· ότι το `dcterms:title` πράγματι επιστρέφεται από `GET /api/properties?term=dcterms:title`· αν το `/api/properties` πράγματι επιστρέφει `o:term` ή μόνο `o:local_name`+`o:vocabulary`· το `"o:item_set": [{"o:id": "..."}]` shape — καμία από αυτές δεν έχει αλλάξει κατάσταση, όλες παραμένουν ανεπιβεβαίωτες μέχρι να υπάρξει πραγματικό instance |
| ✅ | **Phase 4F — επιχειρησιακά εργαλεία γύρω από τον συγχρονισμό**: τρία νέα μέλη στο `IPublishingTarget` (`UpdateAsync`, `ItemExistsAsync`, `CreateResourceTemplateAsync`) με τα αντίστοιχα `ItemExistenceResult`/`ResourceTemplateRequest`/`ResourceTemplateResult`. Το `ItemExistence` είναι **τριών καταστάσεων** (`Exists`/`Missing`/`Unknown`) σκόπιμα: ένα 401 από rotated key ή ένα 503 σε μια κακή ώρα δεν επιτρέπεται ποτέ να διαβαστεί ως διαγραφή, αλλιώς το reconciliation θα ανέφερε ολόκληρο τον κατάλογο χαμένο. Το `OmekaSPublishingTarget.UpdateAsync` διαβάζει πρώτα το item και **μεταφέρει το υπάρχον `o:media` μέσα στο PUT payload** (§11 pitfall 7) — αν το item δεν διαβάζεται, το update προχωράει αλλά με warning. **Bug που έπιασαν τα tests εδώ**: το πρώτο πέρασμα έβγαζε τα media ids με `GetRawText()`, δηλαδή τα ξανα-σειριοποιούσε ως JSON strings (`"101"`) — ο στόχος πιθανότατα θα τα απέρριπτε και η σιωπηλή απώλεια media είναι ακριβώς αυτό που η ανάγνωση του item υποτίθεται ότι αποτρέπει· διορθώθηκε με `Clone()` ώστε να διατηρείται ο αρχικός JSON τύπος. Νέο `PublishingPayloadHash` (SHA-256 πάνω στο serialised snapshot, όχι security boundary) + νέες στήλες `Document.LastSyncedPayloadHash`/`LastSyncedAt` (migration `AddSyncOperations`): ο worker συγκρίνει το hash πριν αγγίξει το δίκτυο, οπότε μια επεξεργασία που δεν αλλάζει τίποτα ορατό στον στόχο δεν κοστίζει HTTP write. Ο worker αποφασίζει create-vs-update με βάση το `ExternalItemId`, **όχι** το `Operation` της γραμμής — έτσι καμία διαδρομή (re-queued πρώτη δημοσίευση, backfill που τρέχει μαζί με retry) δεν μπορεί να κάνει POST δεύτερο αντίγραφο. Το `DocumentService.UpdateAsync` ξαναβάζει στην ουρά όταν η εγγραφή δεν είναι `NotSynced`· μια γραμμή που ήδη περιμένει μένει ως έχει, οπότε είκοσι autosaves ενώνονται σε ένα push (το snapshot χτίζεται τη στιγμή της εκτέλεσης). Νέο `ISyncAdministrationService` (λίστα αποτυχιών με left-outer join ώστε μια soft-deleted εγγραφή να μη χάνεται από τη λίστα, retry, retry-all, backfill ήδη-δημοσιευμένων). Το reconciliation είναι **read-only report, καμία αυτόματη διόρθωση** (§6.6): νέα οντότητα `ReconciliationRun` + migration `AddReconciliationRuns`, cursor-based (500 εγγραφές ανά πέρασμα, `LastCheckedDocumentId`, wrap στο 0 στο τέλος του καταλόγου) ώστε ένας μεγάλος κατάλογος να καλύπτεται σε πολλές νύχτες αντί για μια έκρηξη HTTP κλήσεων· η γραμμή αποθηκεύεται *πριν* το πέρασμα, οπότε ένα crash αφήνει `CompletedAt == null` ως απόδειξη· `ReconciliationWorker` με παράθυρο 01:00-04:00 UTC και ελάχιστο διάστημα 20 ωρών. Resource template generation στο `/admin/publishing` (σειρά πεδίων του προτύπου, όχι σειρά mappings· deprecated πεδία εξαιρούνται· το id θυμάται σε `InstanceSetting`). Νέα σελίδα `/admin/sync` (el/en resx) με τις τρεις ενότητες και νέα στήλη κατάστασης συγχρονισμού στο `/documents`. 40 Omeka tests (25 από πριν + 15 νέα), 85 συνολικά· **επαληθεύτηκε end-to-end** με scratch console app πάνω σε πραγματική SQL Server + `WireMockServer`, 26 έλεγχοι: πρώτη δημοσίευση → POST + `Synced`, επεξεργασία → PUT (όχι δεύτερο POST) με τα media να επιβιώνουν ως αριθμοί, τρεις επιπλέον επεξεργασίες να ενώνονται σε μία γραμμή, μη-ορατή επεξεργασία να παρακάμπτεται χωρίς HTTP write, backfill/retry/reconciliation/resource template. **Γνωστό πρόβλημα που αφέθηκε σκόπιμα**: το `ProcessRowAsync` εξακολουθεί να μην έχει try/catch, οπότε μία δηλητηριασμένη γραμμή μπορεί να μπλοκάρει την ουρά — η νέα διαδρομή Update τροφοδοτείται από autosave και άρα **πολλαπλασιάζει** την έκθεση σε αυτό το ήδη γνωστό P1 |
| ✅ | **Phase 4G — media ingest (§7.2): τα αρχεία ανεβαίνουν στο Omeka ως `o:media`**: νέα contracts στο `DocPro.Publishing` (`MediaIngestMode`, `DocumentMediaSnapshot`, `MediaIngestItemResult`, `MediaIngestResult`) και δέκατο μέλος `IngestMediaAsync(externalItemId, media, ct)` στο `IPublishingTarget` — **ξεχωριστή λειτουργία από Publish/Update επίτηδες**: ένα metadata push είναι ένα μικρό request, ένα ingest είναι εκατοντάδες MB που μπορούν να πετύχουν μισά, και το §11 pitfall 7 απαγορεύει στο PUT να αγγίζει τη λίστα media. Το snapshot **δεν** κουβαλάει stream ούτε υπογεγραμμένο URL αλλά **delegates** (`OpenReadAsync`, `GetSignedUrlAsync`): έτσι το engine boundary μένει άθικτο (καμία αναφορά σε `IDocumentStorage`) και το SAS κόβεται ανά αρχείο τη στιγμή του ανεβάσματος, όχι μπροστά για όλη την παρτίδα (§7.2) — υπάρχει test που μετράει τις κλήσεις έκδοσης URL ακριβώς γι' αυτό. Τρεις ingesters πίσω από internal `IOmekaMediaIngester`: **multipart** (νέο `OmekaApiClient.PostMultipartAsync` — το `name="data"` γράφεται με ρητά εισαγωγικά, γιατί το .NET αφήνει άκυρα-μη-απαραίτητα ονόματα χωρίς quotes ενώ στην άλλη άκρη διαβάζει PHP· τα αρχεία ως `file[0]` + `file_index`), **sideload** (`ingest_filename`) και **url** (`ingest_url` + πάντα `o:source` = το όνομα αρχείου, ώστε το SAS να μη γραφτεί ποτέ στη βάση του Omeka). Η **επιλογή τρόπου ζει στο `DocPro.Data`** (`MediaIngestSnapshotBuilder`), όχι στον στόχο: χρειάζεται `StorageCapabilities` + `InstanceSetting`, τίποτα από τα δύο δεν είναι ορατό στο engine· σειρά προτεραιότητας signed URL → sideload → multipart, με το sideload **κλειδωμένο πίσω από `Omeka:SideloadEnabled`** επειδή το `CanSideload` λέει «υπάρχει filesystem που θα *μπορούσε* να γίνει mount», όχι ότι αυτή η εγκατάσταση το έκανε· αρχείο γραμμένο υπό άλλον provider δεν διαβάζεται ποτέ μέσα από τον νέο store — μπαίνει στα `Unresolvable` με ρητό μήνυμα. **Σημείωση εμβέλειας**: δεν υπάρχει ακόμα cloud provider (`CanSignUrl == false` παντού), οπότε η διαδρομή signed URL καλύπτεται μόνο από tests. Νέα τιμή `SyncOperation.IngestMedia` (καμία migration — int enum στήλη) και νέο `UpdatesDocumentSync` στο outcome του worker: το ingest **δεν γράφει ποτέ** `SyncState`/`LastSyncedAt`, γιατί το αν κουνήθηκαν τα bytes δεν λέει τίποτα για το αν το metadata είναι ενημερωμένο. **Bug που πιάστηκε σε review, όχι από compiler**: η πρώτη έκδοση επέστρεφε *επιτυχία* όταν η εγγραφή δεν είχε ακόμα `ExternalItemId` — επειδή Publish και IngestMedia γράφονται στην ίδια συναλλαγή με το ίδιο `CreatedAt`, μια γραμμή ingest που θα έτρεχε πρώτη θα ολοκληρωνόταν σιωπηλά και τα αρχεία θα έμεναν για πάντα εκτός· τώρα είναι retryable αποτυχία **και** ο worker ταξινομεί `.ThenBy(o => o.Id)`. Δύο πραγματικά bugs βρέθηκαν ως συνέπεια στο `SyncAdministrationService`: το `RequeueAsync` γύριζε την εγγραφή σε `Pending` ακόμα και για γραμμή ingest (που πλέον δεν ξαναγράφει `SyncState` — θα έμενε κολλημένη για πάντα) και το `BackfillAsync` δεν έβαζε καθόλου γραμμή ingest για τις προ-Omeka εγγραφές. Η ουρά τροφοδοτείται από `DocumentService.PublishAsync` + `AddFileAsync` με coalescing ανά operation. UI: ενότητα «Αρχεία στον στόχο» στο `/admin/sync` (`GetMediaIngestSummaryAsync`) και σήμα αποτυχίας στο page rail του `MediaViewer` — **μόνο** οι αποτυχίες σημαδεύονται, το «δεν ανέβηκε ακόμα» είναι η κανονική κατάσταση κάθε σελίδας κάθε πρόχειρου. 48 Omeka tests (40 από πριν + 8 νέα), 93 συνολικά. **Επαληθεύτηκε end-to-end** με scratch console app πάνω σε πραγματική SQL Server, πραγματικό local-disk storage και **τον πραγματικό `PublishingOutboxWorker` μέσω `IHostedService`** (όχι αντιγραφή του tick μέσα στο harness — η ιδιωτική αντιγραφή της 4F είχε κάποτε παραγάγει λανθασμένη διάγνωση), 33 έλεγχοι: αρχεία σε πρόχειρο δεν βάζουν τίποτα στην ουρά· η δημοσίευση βάζει δύο ξεχωριστές γραμμές· δύο σελίδες ανεβαίνουν ως multipart με `o:item` **αριθμό** και `o:source` το όνομα αρχείου, χωρίς κανένα PUT στο item· δύο σελίδες που προστίθενται μετά τη δημοσίευση ενώνονται σε μία γραμμή και ξαναστέλνονται **μόνο αυτές**· ένα 500 αφήνει τη σελίδα `Failed` με τη γραμμή σε backoff (`Attempts=1`) και την εγγραφή να παραμένει `Synced`· άναμμα του `Omeka:SideloadEnabled` γυρίζει την επόμενη προσπάθεια σε JSON `ingest_filename` με το prefix του operator· σελίδα από αποσυρμένο provider αποτυγχάνει χωρίς να αγγίξει το δίκτυο· οι μετρητές της admin σελίδας βγαίνουν 5 ανεβασμένα / 1 αποτυχημένο. **Σκόπιμα εκτός εμβέλειας**: αποστολή thumbnails ως ξεχωριστά media, και το ότι το `RemoveFileAsync` αφήνει πλέον **ορφανό `o:media`** στον στόχο όταν σβήνεται ήδη ανεβασμένο αρχείο (νέα όψη του ήδη γνωστού blob-orphaning P1)· το `ProcessRowAsync` εξακολουθεί να μην έχει try/catch και η διαδρομή ingest **διευρύνει** αυτή την έκθεση, αφού τώρα μια αποτυχία storage ή HTTP μέσα στο tick μπορεί να ρίξει ολόκληρο το tick |
| ✅ | **Phase 4H — εισαγωγή σχήματος από τον στόχο (2026-09-24, §6.5 / D12)**: το provisioning (4B/4F) αφαιρέθηκε και αντικαταστάθηκε από το `IPublishingSchemaImportService` (`PreviewAsync`/`ApplyAsync`) στο `DocPro.Data/Publishing/`. Νέο `IPublishingTarget.ReadSchemaAsync` — **all-or-nothing**, σε αντίθεση με τα `List*` της discovery: μια κομμένη σελίδα θα απέσυρε ό,τι ζει στη σελίδα 2. Item set → `Category`, custom vocab → `Vocabulary`+όροι (μόνο με literal όρους· χωρίς όρους → προειδοποίηση, όχι συγχρονισμός)· χωρίς το module Custom Vocab (το Omeka απαντά 500 «does not support the "custom_vocabs" resource») → κανένα λεξικό, όχι αποτυχία ανάγνωσης, resource template → `DocumentType.ExternalTemplateId` + νέα Published έκδοση της **δικής του** φόρμας (`FormTemplate.DocumentTypeId`, `SourceTemplateExternalId` = η πύλη δημοσίευσης). Επιλεκτική εισαγωγή: `LoadAsync` → οθόνη `/admin/publishing/schema` με checkbox ανά item set / template / πεδίο / vocab (αρχική επιλογή = ό,τι είναι εισαγμένο, υποχρεωτικά πεδία του Omeka κλειδωμένα, vocab επιλεγμένου πεδίου κλειδωμένο, αποεπιλογή = απόσυρση/deprecation) → `PreviewAsync`/`ApplyAsync(selection)`· το `/admin/publishing` κρατά μόνο την ημερομηνία και σύνδεσμο. Όλα τα λεξιλόγια properties (όχι μόνο Dublin Core)· `dcterms:title` είναι το built-in Title. Κλειδιά πεδίων από τον όρο (`dcterms:alternative` → `dcterms_alternative`, `foaf:name` → `foaf_name`) με επίθημα ανά είδος τιμής (`_cvN`/`_date`/`_number`/`_uri`) ώστε ένα κλειδί να μη σημαίνει δύο πράγματα σε δύο φόρμες. Η διάταξη του admin (ετικέτα EN, ομάδα, πλάτος, searchable) μεταφέρεται· πεδίο που έφυγε από το template → deprecated· τοπικά πρόσθετα πεδία μένουν· αμετάβλητο template → καμία νέα έκδοση· draft σε lineage που άλλαξε → απορρίπτεται (συγκρούεται ο αριθμός έκδοσης). `PublishingMapping` συμπληρώνεται αυτόματα κρατώντας `Language`/`MultiValueStrategy`. Απόσυρση (`IsRetired`) αντί για διαγραφή· τα λεξικά δεν αποσύρονται ποτέ. Τα αποσυρμένα κρύβονται από τις επιλογές νέων εγγραφών (`ClassificationCatalog.Selectable*`) αλλά μένουν σε όσες ήδη τα έχουν. Νέα εγγραφή παίρνει τη φόρμα του τύπου της και την αλλάζει αν αλλάξει ο τύπος όσο είναι πρόχειρη που δεν έχει φτάσει ποτέ στον στόχο (`Document.CanChangeTemplate`/`RepinTemplate` — όχι μόνο πριν την πρώτη αποθήκευση: η αυτόματη αποθήκευση την εισάγει 2″ μετά το πρώτο πλήκτρο)· δημοσιευμένη ή συγχρονισμένη ποτέ (§5.1). `/admin/fields` επιλέγει lineage ανά τύπο· `/admin/categories` μετακινεί κατηγορία κάτω από άλλη και αντίστροφα (`ICategoryService.MoveUnderAsync`/`PromoteAsync`, με τις εγγραφές τους και re-queue όσων έχει ήδη ο στόχος). Migration `AddSchemaImport` (`ExternalItemSetId` του τύπου → drop + add `ExternalTemplateId`, όχι rename: άλλο νόημα). 8 WireMock tests για το strict read, 26 για τον importer και τον κατάλογο επιλογής, 4+2 για catalog/`RepinTemplate` |
| ⬜ | **Υπόλοιπο Φάσης 4**: με το media ingest η Φάση 4 έχει καλύψει όλη την προδιαγεγραμμένη λειτουργικότητα· μένουν (α) το Phase 0 spike του §10 που δεν έγινε ποτέ — καμία γραμμή αυτής της φάσης δεν έχει δει πραγματικό Omeka S, (β) όλα τα ευρήματα του audit (P0 stored XSS, διαρροή credentials σε logs, focus ring, DevExpress licence· P1 circuit-scoped `DbContext`, poison outbox row, blob orphaning στο `RemoveFileAsync` — τώρα και ορφανά `o:media`), που παραμένουν αναβληθέντα κατόπιν ρητής απόφασης, να αντιμετωπιστούν αφού ολοκληρωθούν οι φάσεις |

---

## 11. Παγίδες που εντοπίστηκαν στο προηγούμενο project

Καταγράφονται για να **μην** επαναληφθούν:

1. **`GET item_sets` χωρίς `per_page`** (`DocumentPro/Services/OmekaS/DocumentationEditClient.cs:112`)
   → επιστρέφεται μόνο η πρώτη σελίδα· αν οι συλλογές ξεπεράσουν το page size, το matching
   αποτυγχάνει **σιωπηλά** με «Δεν βρέθηκε συλλογή». Επιπλέον τρέχει σε κάθε POST/PUT.
   → **Λύση:** `ExternalItemSetId` ως FK (§6.5)
2. **Hardcoded Omeka property IDs** (γρ. 152-162: `1, 7, 2, 20, 8, 257, 9, 12, 106, 15, 49`)
   και `customvocab:3/5/6/9/16` → σπάνε σε κάθε άλλο instance
   → **Λύση:** `PublishingMapping` + live dropdown (§6.4)
3. **API keys committed στο `appsettings.json`** → ποτέ ξανά· `InstanceSetting` encrypted
4. **Omeka push inline στο save** → outbox (§6.6)
5. **Καμία resilience στον HttpClient** → `AddStandardResilienceHandler()`
6. **Μηδέν tests** → ο mapping engine και ο publishing client έχουν tests από την αρχή
7. **`PUT /api/items` αντικαθιστά τη λίστα `o:media`** — αν κάνεις update χωρίς να
   συμπεριλάβεις τα υπάρχοντα media με το id τους, **σβήνονται**. Για προσθήκη σελίδων σε
   υπάρχον τεκμήριο: `POST /api/media` με reference στο `o:item`· το `PUT` μόνο για metadata.
   → *προς επιβεβαίωση στο spike της Phase 0*
8. **Το Omeka απαντάει `200 OK` σε επιτυχημένο create, ποτέ `201 Created`** — ο
   `ApiController::create()` δεν θέτει status code καθόλου· ο `ApiJsonStrategy` δίνει `200` όταν
   η απάντηση έχει περιεχόμενο και `204` όταν δεν έχει. Και τα επτά create paths απαιτούσαν `201`,
   οπότε **κάθε** επιτυχημένη εγγραφή αναφερόταν ως αποτυχία — και στα δύο write probes το
   `probeItemId` διαβαζόταν *μετά* τον έλεγχο status, άρα το cleanup δεν έτρεχε ποτέ και έμενε
   ορφανό item στο live catalogue. Εντοπίστηκε στην πρώτη επαφή με πραγματικό instance (2026-09-22):
   το test suite έκανε stub `201` παντού, οπότε ήταν πράσινο ενώ το προϊόν δεν δούλευε.
   → **Λύση:** `CreateSucceeded()` = οποιοδήποτε 2xx· το `o:id` στο body είναι η πραγματική
   επιβεβαίωση. Τα stubs στα tests δείχνουν πλέον `200`, όπως το αληθινό Omeka.

---

## 12. Ανοιχτά θέματα

- **Όγκος τεκμηρίων ανά πελάτη** — άγνωστος (D13). Επηρεάζει μόνο τη στρατηγική search
- Ακριβή endpoints για τα επίπεδα 2 και 3 του ελέγχου σύνδεσης → Phase 0
- Επιβεβαίωση συμπεριφοράς media στο `PUT /api/items` → Phase 0
- Private NuGet feed: GitHub Packages ή Azure Artifacts;
- Χρονοδιάγραμμα / ημερομηνία παράδοσης πρώτου πελάτη
- **`ExternalLogin.razor`** παραμένει scaffolded αλλά ανενεργό — κανένας external login provider
  δεν έχει registered στο `Program.cs`. Αν προστεθεί κάποιος (π.χ. Microsoft/Google), να
  ξανακοιταχτεί αν το self-account-creation μέσω αυτού του flow πρέπει κι αυτό να κλείσει (D14)
- ~~Data Protection keys στη βάση δεν είναι encrypted-at-rest~~ → **λύθηκε**: τα τυλίγει το
  key `dataprotection` του Key Vault του πελάτη (`ProtectKeysWithAzureKeyVault`, managed identity
  του Azure VM). Εκτός Development η εφαρμογή δεν ξεκινά χωρίς `KeyVault:Uri` — βλ. README «Secrets»
- **Rate limiting πίσω από proxy** — σήμερα κλειδώνει στη διεύθυνση της σύνδεσης (`RateLimiting.cs`)·
  production είναι σκέτο IIS χωρίς proxy, οπότε ισχύει. Αν μπει ποτέ proxy/load balancer, χρειάζεται
  `UseForwardedHeaders` με trusted proxies μαζί με αλλαγή του partition key. Μελλοντικό task
- **`AzureBlob` / `S3Compatible` storage providers εκκρεμούν** — δεν υπήρχε cloud λογαριασμός/
  emulator διαθέσιμο για να επαληθευτούν end-to-end όταν χτίστηκαν το FileSystem και το Ftps
  provider. Η υλοποίηση `Azure.Storage.Blobs` περιγράφεται ήδη στο §7
- **~26 self-service σελίδες Identity παραμένουν αμετάφραστες** — ό,τι είναι κάτω από
  `Components/Account/Pages/Manage/`, συν 2FA/passkey/external-login flows. Χαμηλή
  προτεραιότητα αφού δεν υπάρχει πια self-registration και τους χρήστες τους φτιάχνει ο admin
- **DataAnnotations validation messages (`[Required]`, `[EmailAddress]`, κ.λπ.) δεν είναι
  localized** στις σελίδες Identity — μόνο το rendered markup μεταφράστηκε. Χρειάζεται
  `ErrorMessageResourceType`/`DisplayAttribute.ResourceType` σε ξεχωριστό πέρασμα
- **`DeleteBehavior.Restrict` δεν εμποδίζει πάντα το delete ενός parent με tracked dependents**
  (εντοπίστηκε στο Phase 2C, `VocabularyService.DeleteAsync`): σε EF Core, `Restrict` μηδενίζει
  το nullable FK ενός ήδη-tracked dependent στον ίδιο `DbContext` πριν στείλει το DELETE — η DB
  απορρίπτει τη διαγραφή μόνο όταν ο dependent ΔΕΝ είναι tracked. Σε Blazor Server, όπου ο
  `DbContext` είναι scoped στο circuit (μπορεί να ζήσει σε πολλαπλές σελίδες/πλοηγήσεις της ίδιας
  σύνδεσης), αυτό είναι εύκολο να συμβεί σιωπηλά. Η λύση εδώ ήταν ρητός έλεγχος
  `AnyAsync(f => f.VocabularyId == id)` πριν το delete — το ίδιο μοτίβο (guardrail στο service
  layer, όχι εξάρτηση σε DB constraint) να ακολουθείται για κάθε μελλοντικό FK-based "in use"
  έλεγχο
