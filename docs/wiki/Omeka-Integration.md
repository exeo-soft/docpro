# Επικοινωνία με το Omeka S

[[_TOC_]]

## Σύνοψη

Το DocPro επικοινωνεί με το Omeka S **μόνο μέσω του REST API του** (`/api/...`), με HTTPS και API key. Η επικοινωνία έχει τρία σκέλη:

| Σκέλος | Κατεύθυνση | Πότε |
|---|---|---|
| **Ανάγνωση σχήματος** (item sets, custom vocabs, resource templates) | Omeka → DocPro | Χειροκίνητα, από τη σελίδα εισαγωγής σχήματος |
| **Αποθήκευση καταχωρήσεων** (metadata: create / update / delete item) | DocPro → Omeka | Από τον `PublishingOutboxWorker` (βλ. [Publishing Outbox](Publishing-Outbox.md)) |
| **Μεταφορά αρχείων** (scans / images ως media) | DocPro → Omeka | Από τον ίδιο worker, ως ξεχωριστή λειτουργία `IngestMedia` |

Η μεταφορά είναι **μονόδρομη**: το DocPro είναι η πηγή της αλήθειας για τις καταχωρήσεις και το Omeka ο χώρος δημοσίευσης. Από το Omeka διαβάζουμε μόνο το σχήμα. Η μόνη εξαίρεση είναι η εφεδρική ανάγνωση αρχείων (βλ. «Εφεδρική ανάγνωση αρχείων» παρακάτω).

## Αρχιτεκτονική

![Αρχιτεκτονική επικοινωνίας με το Omeka](images/omeka-architecture.png)

| Project | Ρόλος |
|---|---|
| `DocPro.Publishing` | Η αφαίρεση `IPublishingTarget` και τα DTOs (snapshots, results). **Η λέξη «Omeka» δεν εμφανίζεται εδώ.** |
| `DocPro.Publishing.OmekaS` | Η μόνη υλοποίηση: `OmekaSPublishingTarget`, `OmekaApiClient`, ingesters, resilience. Δεν εξαρτάται από το `DocPro.Data`. |
| `DocPro.Data` | Η «κόλλα»: `PublishingTargetResolver` (ρυθμίσεις ανά project), snapshot builders, εισαγωγή σχήματος, outbox worker. |
| `DocPro.Web` | Σελίδες διαχείρισης και εγγραφή στο DI (`Program.cs`). |

Όλη η υπόλοιπη εφαρμογή βλέπει μόνο το `IPublishingTarget`. Αν αύριο προστεθεί άλλο σύστημα δημοσίευσης, αρκεί μια νέα υλοποίηση.

## Σύνδεση και αυθεντικοποίηση

### Ρυθμίσεις (ανά project)

Αποθηκεύονται στα `ProjectSettings`, ενότητα `Omeka`, και ορίζονται από τη σελίδα **`/p/{slug}/admin/publishing`** (`PublishingSettings.razor`).

| Key | Περιγραφή |
|---|---|
| `Enabled` | `true` για ενεργή δημοσίευση. Αλλιώς ο resolver επιστρέφει `null` και όλα τα σχετικά με τη δημοσίευση μένουν ανενεργά. |
| `BaseUrl` | Η βάση του Omeka (π.χ. `https://omeka.example.gr/`). Τα paths `api/...` προστίθενται από πάνω. |
| `KeyIdentity` | API key identity του Omeka χρήστη. |
| `KeyCredential` | API key credential. **Αποθηκεύεται κρυπτογραφημένο** (`isSecret: true`, ASP.NET Data Protection). |
| `PublishAsPublic` | Τιμή του `o:is_public` στα items. Αν λείπει, θεωρείται `true`. |
| `SideloadEnabled` | Ενεργοποιεί το sideload για τα αρχεία (βλ. «Μεταφορά αρχείων» παρακάτω). |
| `SideloadPathPrefix` | Πρόθεμα διαδρομής ώστε να ταιριάζει το storage root μας με το `sideload_dir` του Omeka. |
| `SchemaImportedAt` | Γράφεται αυτόματα μετά από επιτυχή εισαγωγή σχήματος. |

Ο `PublishingTargetResolver` **διαβάζει τις ρυθμίσεις από τη βάση σε κάθε κλήση** και φτιάχνει νέο `OmekaSPublishingTarget`. Έτσι μια αλλαγή ρυθμίσεων ισχύει αμέσως, χωρίς restart.

### API key

Το Omeka S δέχεται το key ως **query string**, όχι ως header:

```
GET https://omeka.example.gr/api/items/123?key_identity=XXXX&key_credential=YYYY
```

Το χτίζει το `OmekaApiClient.BuildUri` σε κάθε request. Εξαίρεση είναι τα URLs αρχείων (`o:original_url`): σερβίρονται από τον web server και όχι από το API, οπότε το key **δεν** στέλνεται εκεί, για να μην καταλήξει σε access logs ή σε τρίτο host.

> Ο Omeka χρήστης του key χρειάζεται δικαίωμα δημιουργίας, επεξεργασίας και διαγραφής items και media.

### Έλεγχος σύνδεσης (`TestConnectionAsync`)

Τρία βήματα, από τη σελίδα ρυθμίσεων:

| Βήμα | Request | Επιτυχία |
|---|---|---|
| Reachable | `GET api/vocabularies` | `200`, `401` ή `403` (απαντά πραγματικό Omeka API) |
| Authenticated | `GET api/users` | `200` |
| Can write | `POST api/items` με `{"o:is_public": false}` και αμέσως `DELETE` | Επιστρέφεται `o:id` |

Υπάρχει επίσης **dry run** (`IDryRunService`):
- `BuildDryRunPreviewAsync` δείχνει το JSON που θα σταλεί, χωρίς να το στείλει.
- `TestPushAsync` δημιουργεί πραγματικό **private** item και το σβήνει αμέσως, για να επιβεβαιώσει ότι το Omeka δέχεται το mapping.

### Resilience (`OmekaResilience`)

Ο `HttpClient` του `OmekaApiClient` εγγράφεται με `AddHttpClient<OmekaApiClient>().AddOmekaResilienceHandler()`:

- **Αντικαθιστά** το standard resilience handler της εφαρμογής αντί να προσθέσει δεύτερο. Δύο handlers ο ένας μέσα στον άλλο θα έκαναν 4 × 4 retries.
- **Δεν κάνει retry σε `POST`.** Ένα POST που έληξε από τη δική μας πλευρά μπορεί να έχει αποθηκευτεί στο Omeka, και η επανάληψη θα έφτιαχνε διπλό item ή media. Το retry το αναλαμβάνει το outbox. Τα `GET`, `PUT` και `DELETE` είναι idempotent και κάνουν retry.
- **Timeouts:** 2 λεπτά ανά προσπάθεια και 5 λεπτά συνολικά. Τα defaults (10s/30s) είναι μικρά για upload scan δεκάδων MB.
- **Δεν κάνει retry** στο `500 "The API does not support the "X" resource"`. Αυτό σημαίνει ότι λείπει το module, όχι ότι υπάρχει προσωρινό πρόβλημα.

> **Ιδιαιτερότητα του Omeka:** σε επιτυχή δημιουργία απαντά `200 OK`, **όχι** `201 Created`. Ο κώδικας δέχεται οποιοδήποτε 2xx και θεωρεί πραγματική επιβεβαίωση το `o:id` στο body.

## Ανάγνωση σχήματος

Το σχήμα του Omeka γίνεται το **τοπικό σχήμα** του DocPro: κατηγορίες, λεξιλόγια, τύποι τεκμηρίων και φόρμες. Γίνεται από τη σελίδα **`/p/{slug}/admin/publishing/schema`** (`SchemaImport.razor`) → `PublishingSchemaImportService`.

### Ροή

![Ανάγνωση σχήματος](images/omeka-schema-read.png)

Η υπηρεσία έχει τρεις λειτουργίες:

| Μέθοδος | Τι κάνει |
|---|---|
| `LoadAsync` | Διαβάζει το σχήμα και δείχνει στον admin τι υπάρχει, ώστε να επιλέξει item sets, vocabularies, templates και πεδία. |
| `PreviewAsync` | Τρέχει **ακριβώς την ίδια λογική** με το Apply αλλά δεν αποθηκεύει. Επιστρέφει αναφορά με τι θα προστεθεί, αλλάξει ή αποσυρθεί. |
| `ApplyAsync` | Αποθηκεύει, σε ένα transaction με δύο `SaveChanges`. Στο τέλος γράφει το `Omeka:SchemaImportedAt`. |

### Τι διαβάζεται (`ReadSchemaAsync`)

| Endpoint | Χρήση |
|---|---|
| `GET api/item_sets` | Item sets → κατηγορίες. Το όνομα από `o:title`, αλλιώς από το `dcterms:title` value. |
| `GET api/vocabularies` | Prefixes (π.χ. `dcterms`, `dc`) για να χτιστούν terms όπου λείπει το `o:term`. |
| `GET api/properties` | Όλα τα properties: `o:id` → term (π.χ. `dcterms:date`) και label. |
| `GET api/resource_templates` | Templates με `o:resource_template_property`: property id, `o:alternate_label`, `o:is_required`, `o:data_type`. |
| `GET api/custom_vocabs` | Custom vocabs (module **Custom Vocab**) με τους όρους τους (`o:terms`). |

**Paging:** κάθε λίστα διαβάζεται με `per_page=100` μέχρι να έρθει σελίδα με λιγότερα από 100 στοιχεία (`ReadAllPagesAsync`), με όριο 50 σελίδες. Δεν εμπιστευόμαστε ποτέ μόνο την πρώτη σελίδα.

**Όλο ή τίποτα:** αν αποτύχει οποιαδήποτε σελίδα, αποτυγχάνει όλη η ανάγνωση. Η εισαγωγή αποσύρει ό,τι δεν βρίσκει στη λίστα, οπότε μια ελλιπής λίστα θα απέσυρε πράγματα που υπάρχουν ακόμη.

**Custom vocabs:** είναι προαιρετικά. Αν δεν είναι εγκατεστημένο το module, το Omeka απαντά `500 "does not support the "custom_vocabs" resource"` και αυτό ερμηνεύεται ως «κανένα vocab». Η ανάγνωση γίνεται υποχρεωτική μόνο αν κάποιο template χρησιμοποιεί `customvocab:*`.

### Πώς γίνεται τοπικό σχήμα (`SchemaImporter`)

![Αντιστοίχιση σχήματος](images/omeka-schema-mapping.png)

| Omeka S | DocPro | Σύνδεση |
|---|---|---|
| Item set | `Category` (ή `SubCategory`) | `ExternalItemSetId` |
| Custom vocab + terms | `Vocabulary` + `VocabularyTerm` | `Vocabulary.ExternalId` |
| Resource template | `DocumentType` | `ExternalTemplateId` |
| Resource template (περιεχόμενο) | Νέα έκδοση `FormTemplate` | `SourceTemplateExternalId` |
| Template property | `FieldDefinition` + `PublishingMapping` | key = `TermToKey(term)` |

**Κανόνες αντιστοίχισης:**

- **Ταίριασμα** πρώτα με external id και μετά με όνομα, ανάμεσα σε τοπικές εγγραφές που δεν είναι ακόμη συνδεδεμένες.
- **Τίποτα δεν διαγράφεται.** Ό,τι δεν επιλέχθηκε ή δεν υπάρχει πια στο Omeka γίνεται **retired**. Οι όροι vocabulary που χάθηκαν απενεργοποιούνται, και οι καταχωρήσεις κρατούν την τιμή τους.
- **Ιεραρχία:** τα item sets του Omeka είναι επίπεδα. Νέα item sets έρχονται ως κατηγορίες πρώτου επιπέδου, και η ιεραρχία Category → SubCategory στήνεται τοπικά.
- **Το `dcterms:title`** αντιστοιχεί πάντα στο ενσωματωμένο πεδίο Τίτλος, ποτέ σε custom πεδίο.
- **Τα required properties** εισάγονται πάντα. Τα υπόλοιπα μόνο αν τα επέλεξε ο admin.
- **Νέα έκδοση φόρμας** δημοσιεύεται μόνο αν διαφέρει από την τρέχουσα. Οι επιλογές διάταξης του admin διατηρούνται: column span, ομάδα, searchability, αγγλικό label. Πεδία που αφαιρέθηκαν από το template μένουν ως **deprecated**, ώστε να μη χαθούν τιμές.
- **Key πεδίου:** ντετερμινιστικό από το term, π.χ. `dcterms:tableOfContents` → `dcterms_table_of_contents`, με suffix ανάλογα με τον τύπο. Μια επανεισαγωγή καταλήγει στο ίδιο key και στο ίδιο mapping.

**Τύπος πεδίου ανάλογα με τα `o:data_type` του property (`ResolveShape`):**

| Data type στο Omeka | Πεδίο DocPro | `PublishingValueType` |
|---|---|---|
| `customvocab:N` (με όρους κειμένου) | SingleSelect δεμένο στο Vocabulary | `CustomVocab` |
| κανένα ή `literal` | Text (MultilineText για description, abstract, tableOfContents) | `Literal` |
| `numeric:timestamp` | Date | `Literal` |
| `numeric:integer` | Number | `Literal` |
| `uri` | Text | `Uri` |
| οτιδήποτε άλλο | Text, με προειδοποίηση | `Literal` |

### Publishing gate

Καταχωρήσεις που είναι δεμένες σε **τοπικό** template (`SourceTemplateExternalId == null`), δηλαδή που δεν προήλθε από το Omeka, **δεν στέλνονται ποτέ**. Ο worker τις μαρκάρει `NotPublishable`. Το preview της εισαγωγής δείχνει πόσες καταχωρήσεις επηρεάζονται.

## Αποθήκευση καταχωρήσεων (metadata)

Οι κλήσεις γίνονται **μόνο** από τον `PublishingOutboxWorker`, ποτέ απευθείας από το κουμπί «Δημοσίευση». Λεπτομέρειες ουράς, retries και locking υπάρχουν στο [Publishing Outbox](Publishing-Outbox.md).

![Δημοσίευση και ενημέρωση item](images/omeka-publish.png)

### 1. Snapshot (`PublishingSnapshotBuilder`)

Από την καταχώρηση χτίζεται ένα `DocumentPublishingSnapshot`:

- **Title**: ο τίτλος της καταχώρησης.
- **ItemSetExternalIds**: το `ExternalItemSetId` της κατηγορίας και της υποκατηγορίας.
- **FieldValues**: για κάθε πεδίο της φόρμας που έχει `PublishingMapping` και τιμή, το term, το property id, τον τύπο τιμής, το custom vocab, τη γλώσσα και τις τιμές.
- **ResourceTemplateExternalId**: το template από το οποίο προήλθε η φόρμα.

Μετατροπή τιμών: ημερομηνίες σε `yyyy-MM-dd`, αριθμοί σε invariant culture, boolean σε `true`/`false`. Τα πεδία πολλαπλών τιμών στέλνονται είτε ως ξεχωριστά value objects είτε ενωμένα με `, `, ανάλογα με το `MultiValueStrategy` του mapping.

Από το snapshot υπολογίζεται SHA-256 (`PublishingPayloadHash`). Αν είναι ίδιο με το `LastSyncedPayloadHash` και το item υπάρχει ήδη, **δεν γίνεται καμία κλήση HTTP**.

### 2. Payload

Το `OmekaSPublishingTarget.BuildPayloadBodyAsync` μετατρέπει το snapshot σε JSON-LD του Omeka:

```json
{
  "o:is_public": true,
  "dcterms:title": [
    { "type": "literal", "property_id": 1, "@value": "Πρακτικά Δημοτικού Συμβουλίου 1923" }
  ],
  "o:resource_template": { "o:id": "5" },
  "o:item_set": [ { "o:id": "12" }, { "o:id": "14" } ],
  "dcterms:date": [
    { "type": "literal", "property_id": "7", "@value": "1923-05-01", "@language": null }
  ],
  "dcterms:subject": [
    { "type": "customvocab:3", "property_id": "3", "@value": "Δημοτική Αρχή" }
  ],
  "dcterms:source": [
    { "type": "uri", "property_id": "11", "@id": "https://example.gr/archive/123" }
  ]
}
```

| `ValueType` | Value object |
|---|---|
| `Literal` | `type: literal`, `@value`, `@language` |
| `Uri` | `type: uri`, `@id` |
| `Resource` | `type: resource`, `value_resource_id` (αριθμός, αλλιώς το πεδίο παραλείπεται με warning) |
| `CustomVocab` | `type: customvocab:{id}`, `@value` |

> **Ποτέ hardcoded property ids.** Ακόμα και το id του `dcterms:title` διαφέρει ανά εγκατάσταση. Γι' αυτό σε κάθε push γίνεται `GET api/properties?term=dcterms:title`. Αν δεν βρεθεί, το push αποτυγχάνει. Τα ids των υπόλοιπων πεδίων αποθηκεύονται στο `PublishingMapping.TargetPropertyId` κατά την εισαγωγή σχήματος.

### 3. Κλήσεις

| Περίπτωση | Request | Επιτυχία |
|---|---|---|
| Δεν υπάρχει `ExternalItemId` | `POST api/items` | 2xx + `o:id` στο body, που αποθηκεύεται ως `ExternalItemId` |
| Υπάρχει `ExternalItemId` | `GET api/items/{id}` και μετά `PUT api/items/{id}` | `200` |
| Διαγραφή (`Unpublish`) | `DELETE api/items/{id}` | `200`, `204` ή `404` (ήδη διαγραμμένο) |

Το αν θα γίνει create ή update αποφασίζεται από την ύπαρξη `ExternalItemId` και όχι από τον τύπο της γραμμής στην ουρά. Έτσι ένα `Publish` που ξαναμπήκε στην ουρά δεν δημιουργεί ποτέ δεύτερο item.

> **Γιατί GET πριν από το PUT:** το `PUT` του Omeka αντικαθιστά όλο το item, και media που δεν αναφέρονται στο payload θα χάνονταν. Γι' αυτό διαβάζουμε πρώτα τα υπάρχοντα `o:media` ids, συμπεριλαμβανομένων όσων πρόσθεσε κάποιος χειροκίνητα στο Omeka, και τα στέλνουμε πίσω. **Αν το GET αποτύχει, το PUT δεν στέλνεται** και το outbox θα ξαναδοκιμάσει. Μια αποτυχημένη ενημέρωση επαναλαμβάνεται, ενώ χαμένα αρχεία δεν επιστρέφουν.

Οι ενημερώσεις metadata **δεν μεταφέρουν ποτέ αρχεία**. Αυτό γίνεται αποκλειστικά από το `IngestMedia`.

## Μεταφορά αρχείων (images)

Τα αρχεία (scans) ανεβαίνουν ως **media** σε item που υπάρχει ήδη. Είναι ξεχωριστή λειτουργία στην ουρά (`IngestMedia`), γιατί το metadata είναι ένα μικρό request ενώ τα αρχεία μπορεί να είναι εκατοντάδες MB και να πετύχουν μερικώς.

![Μεταφορά αρχείων](images/omeka-media.png)

### 1. Επιλογή αρχείων (`MediaIngestSnapshotBuilder`)

- Επιλέγονται τα `DocumentFile` της καταχώρησης με `IngestState != Ingested`, ταξινομημένα κατά `SortOrder`.
- Αρχείο που γράφτηκε σε **άλλον storage provider** από τον ενεργό αποτυγχάνει μόνο του. Αν διαβαζόταν η ίδια διαδρομή από τον νέο provider, μπορεί να επέστρεφε άλλο αρχείο.
- Αν το item δεν έχει ακόμη `ExternalItemId`, όλη η γραμμή αποτυγχάνει και ξαναδοκιμάζει μετά το `Publish`.

### 2. Τρόπος μεταφοράς

Τον επιλέγει το DocPro, όχι το Omeka, ανάλογα με τις δυνατότητες του storage (`StorageCapabilities`) και τις ρυθμίσεις:

| Σειρά | Τρόπος | Πότε | Πώς παίρνει το Omeka τα bytes |
|---|---|---|---|
| 1 | **SignedUrl** | Ο provider υποστηρίζει `CanSignUrl` | Το Omeka κατεβάζει μόνο του από προσωρινό URL (SAS, 15 λεπτά) |
| 2 | **Sideload** | `CanSideload` **και** `Omeka:SideloadEnabled = true` | Το Omeka διαβάζει από κοινό filesystem (module **FileSideload**) |
| 3 | **Multipart** | Σε κάθε άλλη περίπτωση | storage → DocPro → Omeka μέσω HTTP upload |

Δυνατότητες των σημερινών providers:

| Provider | CanSignUrl | CanSideload | Τρόπος στην πράξη |
|---|---|---|---|
| FileSystem | ✗ | ✓ | Sideload αν είναι ενεργοποιημένο, αλλιώς Multipart |
| FTPS | ✗ | ✗ | Multipart |
| SFTP | ✗ | ✗ | Multipart |

> Σήμερα **κανένας provider δεν υποστηρίζει SignedUrl**. Ο τρόπος υπάρχει για μελλοντικό blob/S3 storage. Το Sideload δεν ενεργοποιείται αυτόματα: το `CanSideload` λέει μόνο ότι *μπορεί* να υπάρχει κοινό filesystem. Αν είναι πράγματι mounted στον server του Omeka το ξέρει μόνο ο διαχειριστής, γι' αυτό χρειάζεται ρητά `SideloadEnabled`.

### 3. Το request

**Ένα αρχείο ανά request**, πάντα `POST api/media` πάνω σε item που υπάρχει. Ποτέ μέσω `PUT` του item. Κοινό body (`OmekaMediaPayload`):

```json
{
  "o:ingester": "upload | sideload | url",
  "o:item": { "o:id": 123 },
  "o:source": "page-001.tif"
}
```

Το `o:source` είναι πάντα το αρχικό όνομα αρχείου. Στο SignedUrl αυτό κρατά το SAS token **έξω** από τη βάση του Omeka.

**Multipart** (`OmekaMultipartMediaIngester`): `multipart/form-data` με πεδίο `data` που περιέχει το JSON και `"file_index": "0"`, και πεδίο `file[0]` με τα bytes.

```
POST api/media?key_identity=...&key_credential=...
Content-Type: multipart/form-data; boundary=...

--boundary
Content-Disposition: form-data; name="data"

{"o:ingester":"upload","o:item":{"o:id":123},"o:source":"page-001.tif","file_index":"0"}
--boundary
Content-Disposition: form-data; name="file[0]"; filename="page-001.tif"
Content-Type: image/tiff

<bytes>
--boundary--
```

- Τα bytes διαβάζονται από το storage τη στιγμή του upload. Σε FTPS/SFTP το αρχείο φορτώνεται ολόκληρο στη μνήμη (buffer).
- **Έλεγχος signature:** πριν σταλεί, ελέγχεται ότι τα πρώτα bytes ταιριάζουν με το MIME type (`ScanFileFormats`). Αρχείο που δεν είναι αυτό που δηλώνει αποτυγχάνει μόνο του, χωρίς να σταματήσει το batch.

**Sideload** (`OmekaSideloadMediaIngester`): JSON body με `"ingest_filename": "<SideloadPathPrefix>/<RelativePath>"`. Η διαδρομή είναι σχετική με το `sideload_dir` που έχει ρυθμιστεί στο Omeka.

**SignedUrl** (`OmekaSignedUrlMediaIngester`): JSON body με `"ingest_url": "<SAS URL>"`. Το URL εκδίδεται **ανά αρχείο τη στιγμή της αποστολής**, όχι για όλο το batch από την αρχή. Σε βιβλίο 300 σελίδων τα τελευταία URLs θα είχαν λήξει πριν έρθει η σειρά τους.

### 4. Αποτελέσματα

| Αποτέλεσμα | Τι γίνεται |
|---|---|
| 2xx + `o:id` | `DocumentFile.IngestState = Ingested`, `ExternalMediaId = o:id` |
| Απόρριψη αρχείου (μη 2xx, λάθος signature, λείπει διαδρομή) | `IngestState = Failed` και **συνέχεια** με το επόμενο αρχείο |
| Network exception / timeout | **Διακοπή** του batch (`FatalError`). Οι επιτυχίες μέχρι εκεί κρατούνται. |

Σε retry ξαναστέλνονται **μόνο** όσα αρχεία δεν έχουν γίνει `Ingested`. Μια κατεστραμμένη σελίδα σε βιβλίο 300 σελίδων δεν ξαναστέλνει τις άλλες 299.

Η ingest **δεν αλλάζει** το `SyncState` της καταχώρησης. Το metadata μπορεί να είναι `Synced` ενώ κάποια αρχεία είναι `Failed`. Η σελίδα `/p/{slug}/admin/sync` δείχνει σύνοψη ανά `IngestState`.

### Εφεδρική ανάγνωση αρχείων από το Omeka

Όταν το DocPro πρέπει να σερβίρει ένα scan (π.χ. στην οθόνη καταχώρησης) και ο storage provider δεν μπορεί να το δώσει (εκτός λειτουργίας, άλλος provider), το `DocumentFileContentReader` το κατεβάζει από το Omeka, εφόσον έχει `ExternalMediaId`:

1. `GET api/media/{id}` → `o:original_url`
2. `GET <o:original_url>` (χωρίς API key) → bytes

## Συγχρονισμός (reconciliation)

Ο `ReconciliationWorker` τρέχει μία φορά τη νύχτα (01:00–04:00 UTC) και ελέγχει με `GET api/items/{id}` αν υπάρχουν ακόμη τα items που έχουμε δημοσιεύσει. Το αποτέλεσμα έχει τρεις καταστάσεις:

| Απάντηση | Ερμηνεία |
|---|---|
| `200` | `Exists` |
| `404` | `Missing`: ασφαλές να ενεργήσουμε |
| οτιδήποτε άλλο / network error | `Unknown`: **δεν αλλάζουμε τίποτα** |

Το `Unknown` υπάρχει επίτηδες. Ένα 401 μετά από αλλαγή key ή ένα 500 δεν πρέπει ποτέ να ερμηνευτεί ως «διαγράφηκε», γιατί τότε θα ξαναδημοσιευόταν όλος ο κατάλογος.

## Απαιτήσεις στην πλευρά του Omeka

| Απαίτηση | Γιατί |
|---|---|
| Omeka S με ενεργό REST API, προσβάσιμο από τον server του DocPro μέσω HTTPS | Όλη η επικοινωνία |
| API key χρήστη με δικαίωμα create/update/delete σε items και media | Δημοσίευση, ενημέρωση, απόσυρση, ingest |
| Vocabulary **Dublin Core** (`dcterms`) | Το `dcterms:title` είναι υποχρεωτικό |
| Resource templates και item sets στημένα στο Omeka | Από εκεί προκύπτει το τοπικό σχήμα |
| Module **Custom Vocab** (προαιρετικό) | Για πεδία επιλογής με ελεγχόμενους όρους |
| Module **FileSideload** + `sideload_dir` (προαιρετικό) | Μόνο για Sideload με κοινό filesystem |
| Όριο upload PHP/web server (`upload_max_filesize`, `post_max_size`, `client_max_body_size`) μεγαλύτερο από το μεγαλύτερο scan | Για Multipart |

## Troubleshooting

| Σύμπτωμα | Πιθανή αιτία |
|---|---|
| «Δεν ήταν δυνατή η επίλυση του property dcterms:title» | Το Dublin Core vocabulary λείπει ή το key δεν βλέπει τα properties |
| Η εισαγωγή σχήματος αποτυγχάνει με «Αποτυχία ανάγνωσης των resource templates» | Αποτυχία σε κάποια σελίδα properties/templates, ή περισσότερες από 50 σελίδες |
| Πεδία επιλογής εισάγονται ως ελεύθερο κείμενο | Το custom vocab δεν έχει όρους κειμένου (είναι URI/items) ή δεν επιλέχθηκε |
| «Αποτυχία ενημέρωσης» ή η ενημέρωση αναβλήθηκε «ώστε να μη χαθούν τα συνημμένα αρχεία» | Το `GET api/items/{id}` απέτυχε. Θα ξαναδοκιμάσει μόνο του. |
| Αρχεία `Failed` με «Αποτυχία ανεβάσματος αρχείου (413)» | Το αρχείο ξεπερνά το όριο upload του web server/PHP στο Omeka |
| Αρχεία `Failed` με «τα περιεχόμενά του δεν αντιστοιχούν σε …» | Το αρχείο δεν είναι αυτό που δηλώνει η επέκταση/MIME type |
| Αρχεία `Failed` με «αποθηκευμένο στον provider …» | Άλλαξε ο storage provider μετά την επισύναψη |
| Sideload αποτυγχάνει για όλα τα αρχεία | Λάθος `SideloadPathPrefix` ή το storage δεν είναι mounted στο `sideload_dir` του Omeka |

## Βασικά αρχεία

| Αρχείο | Περιεχόμενο |
|---|---|
| `src/DocPro.Publishing/IPublishingTarget.cs` | Η αφαίρεση |
| `src/DocPro.Publishing.OmekaS/OmekaSPublishingTarget.cs` | Όλες οι κλήσεις στο Omeka: σχήμα, payload, CRUD, ingest |
| `src/DocPro.Publishing.OmekaS/OmekaApiClient.cs` | HTTP, API key, multipart |
| `src/DocPro.Publishing.OmekaS/OmekaResilience.cs` | Retries και timeouts |
| `src/DocPro.Publishing.OmekaS/Omeka*MediaIngester.cs` | Οι τρεις τρόποι μεταφοράς αρχείων |
| `src/DocPro.Data/Publishing/PublishingTargetResolver.cs` | Ρυθμίσεις → `OmekaSPublishingTarget` |
| `src/DocPro.Data/Publishing/PublishingSchemaImportService.cs`, `SchemaImporter.cs` | Εισαγωγή σχήματος |
| `src/DocPro.Data/Publishing/PublishingSnapshotBuilder.cs` | Καταχώρηση → snapshot |
| `src/DocPro.Data/Publishing/MediaIngestSnapshotBuilder.cs` | Αρχεία → snapshots και επιλογή τρόπου μεταφοράς |
| `src/DocPro.Data/Publishing/PublishingOutboxWorker.cs` | Ο μόνος που καλεί publish, update, unpublish και ingest |
