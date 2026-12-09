# Μοντέλο δεδομένων

Τι υπάρχει στη βάση, τι υπάρχει στον κώδικα, και πού τα δύο δεν συμπίπτουν.

Πηγή αλήθειας είναι ο κώδικας: οι οντότητες (`DocPro.Data/Cataloguing`, `DocPro.Data/Settings`,
`DocPro.DynamicForms`) και τα `IEntityTypeConfiguration<T>` στο `DocPro.Data/Configurations`, που
φορτώνονται αυτόματα με `ApplyConfigurationsFromAssembly` από τον `DocProDbContext`.

---

## 1. Σχήμα βάσης (ER)

Συνεχής γραμμή = πραγματικό foreign key. **Διακεκομμένη = λογική σχέση χωρίς FK** — τη
συντηρεί ο κώδικας, όχι η βάση.

```mermaid
erDiagram
    Projects ||--o{ ProjectMembers : "cascade"
    AspNetUsers ||--o{ ProjectMembers : "cascade"
    Projects ||--o{ ProjectSettings : "restrict"
    Projects ||--o{ Categories : "restrict"
    Projects ||--o{ Documents : "restrict"
    Categories ||--o{ SubCategories : "cascade"
    Categories ||--o{ Documents : "restrict"
    SubCategories ||--o{ Documents : "restrict, optional"
    DocumentTypes ||--o{ Documents : "restrict"
    Documents ||--o{ DocumentFiles : "cascade"
    Documents ||--o{ SyncOutboxes : "cascade"
    FormTemplates ||--o{ FieldDefinitions : "cascade"
    DocumentTypes |o--o{ FormTemplates : "restrict"
    Vocabularies ||--o{ VocabularyTerms : "cascade"
    Vocabularies ||--o{ FieldDefinitions : "restrict, optional"
    FormTemplates }o..o{ Documents : "TemplateVersionId - χωρίς FK"
    FieldDefinitions }o..o| PublishingMappings : "Key = SourceKey - χωρίς FK"
    Documents }o..o| AspNetUsers : "CreatedBy/ModifiedBy = UserName - χωρίς FK"

    Projects {
        int Id PK
        nvarchar_200 Name
        nvarchar_100 Slug UK "αμετάβλητο - /p/{slug}"
        bit IsActive
        datetimeoffset CreatedAt
        nvarchar_200 CreatedBy "nullable"
    }

    ProjectMembers {
        int ProjectId PK
        nvarchar_450 UserId PK
    }

    ProjectSettings {
        int ProjectId PK
        nvarchar_100 Section PK
        nvarchar_100 Key PK
        nvarchar_max Value "κρυπτογραφημένο όταν IsSecret"
        bit IsSecret
    }

    Categories {
        int Id PK
        int ProjectId FK "shadow"
        nvarchar_200 Name
        nvarchar_100 ExternalItemSetId "Omeka item set"
        bit IsRetired "PLAN.md 6.5"
    }

    SubCategories {
        int Id PK
        int ProjectId FK "shadow"
        int CategoryId FK
        nvarchar_200 Name
        nvarchar_100 ExternalItemSetId
        bit IsRetired
    }

    DocumentTypes {
        int Id PK
        int ProjectId FK "shadow"
        nvarchar_200 Name
        nvarchar_100 ExternalTemplateId "Omeka resource template"
        bit IsRetired
    }

    Documents {
        int Id PK
        int ProjectId FK "shadow"
        nvarchar_500 Title
        int CategoryId FK
        int SubCategoryId FK "nullable"
        int DocumentTypeId FK
        int TemplateVersionId "λογικό FK -> FormTemplates"
        date DocumentationDate "nullable"
        date ScanningDate "nullable"
        nvarchar_20 Language "nullable"
        int Status "enum DocumentStatus"
        nvarchar_max CustomData "JSON - τιμές δυναμικών πεδίων"
        nvarchar_100 ExternalItemId "nullable"
        int SyncState "enum SyncState"
        nvarchar_64 LastSyncedPayloadHash "SHA-256 hex"
        datetimeoffset LastSyncedAt "nullable"
        bit IsDeleted "soft delete - global query filter"
        rowversion RowVersion "optimistic concurrency"
        datetimeoffset CreatedAt
        nvarchar_200 CreatedBy
        datetimeoffset ModifiedAt
        nvarchar_200 ModifiedBy
    }

    DocumentFiles {
        int Id PK
        int ProjectId FK "shadow"
        int DocumentId FK
        int SortOrder
        nvarchar_50 StorageProvider
        nvarchar_1000 RelativePath "η σάρωση εκεί που ήδη βρίσκεται"
        nvarchar_260 FileName
        nvarchar_100 MimeType
        bigint SizeBytes
        nvarchar_100 Checksum "nullable"
        nvarchar_100 ExternalMediaId "nullable"
        int IngestState "enum IngestState"
    }

    FormTemplates {
        int Id PK
        int ProjectId FK "shadow"
        int DocumentTypeId FK "nullable - null = κοινή φόρμα"
        nvarchar_200 Name
        int Version "ανά DocumentTypeId"
        int State "enum FormTemplateState"
        datetimeoffset PublishedAt "nullable"
        nvarchar_100 SourceTemplateExternalId "nullable - null = τοπικό, δεν δημοσιεύεται"
    }

    FieldDefinitions {
        int Id PK
        int ProjectId FK "shadow"
        int TemplateId FK
        nvarchar_100 Key "index - όχι unique"
        nvarchar_200 LabelEl
        nvarchar_200 LabelEn "nullable"
        int FieldType "enum FieldType"
        bit IsRequired
        bit IsSearchable
        bit IsDeprecated
        int DisplayOrder
        int ColumnSpan "default 2 - CHECK 1..4"
        nvarchar_100 GroupName "nullable"
        nvarchar_max ValidationJson "nullable"
        nvarchar_max DefaultValue "nullable"
        int VocabularyId FK "nullable"
    }

    Vocabularies {
        int Id PK
        int ProjectId FK "shadow"
        nvarchar_200 Name
        nvarchar_100 ExternalId "nullable"
    }

    VocabularyTerms {
        int Id PK
        int ProjectId FK "shadow"
        int VocabularyId FK
        nvarchar_500 Value
        int SortOrder
        bit IsActive
        nvarchar_100 ExternalId "nullable"
    }

    PublishingMappings {
        int Id PK
        int ProjectId FK "shadow"
        nvarchar_100 SourceKey UK "μοναδικό ανά έργο"
        nvarchar_200 TargetTerm
        nvarchar_50 TargetPropertyId
        int ValueType "enum PublishingValueType"
        nvarchar_50 CustomVocabId "nullable"
        nvarchar_10 Language "nullable"
        int MultiValueStrategy "enum MultiValueStrategy"
    }

    SyncOutboxes {
        int Id PK
        int ProjectId FK "shadow"
        int DocumentId FK
        int Operation "enum SyncOperation"
        nvarchar_100 PayloadHash "nullable"
        int Attempts
        datetimeoffset NextAttemptAt
        int State "enum SyncOutboxState"
        nvarchar_2000 LastError "nullable"
        datetimeoffset CreatedAt
    }

    ReconciliationRuns {
        int Id PK
        int ProjectId FK "shadow"
        datetimeoffset StartedAt "index"
        datetimeoffset CompletedAt "nullable"
        nvarchar_200 TriggeredBy "nullable"
        int CheckedCount
        int MissingCount
        int UnknownCount
        int LastCheckedDocumentId "cursor - όχι FK"
        nvarchar_8000 Findings "nullable"
    }

    InstanceSettings {
        nvarchar_100 Section PK
        nvarchar_100 Key PK
        nvarchar_max Value "κρυπτογραφημένο όταν IsSecret"
        bit IsSecret
    }

    AspNetUsers {
        nvarchar_450 Id PK
        nvarchar_256 UserName
        nvarchar_max DisplayName "επέκταση ApplicationUser"
        int LastProjectId "nullable, χωρίς FK"
    }

    DataProtectionKeys {
        int Id PK
        nvarchar_max FriendlyName
        nvarchar_max Xml
    }
```

Εκτός διαγράμματος: οι υπόλοιποι πίνακες του ASP.NET Identity (`AspNetRoles`,
`AspNetUserRoles`, `AspNetUserClaims`, `AspNetUserLogins`, `AspNetUserTokens`,
`AspNetRoleClaims`) με το προκαθορισμένο τους σχήμα.

### Ό,τι δεν φαίνεται σε ER

| | |
|---|---|
| `Documents` temporal | `ToTable(tb => tb.IsTemporal())` — η SQL Server κρατά πίνακα ιστορικού με κάθε έκδοση της γραμμής, μαζί με τη στιγμή της (soft) διαγραφής |
| Soft delete | `HasQueryFilter(d => !d.IsDeleted)` **μόνο στο `Document`**. Το `DocumentFile` δεν έχει δικό του φίλτρο — όποιο ερώτημα ξεκινά από `DocumentFiles` πρέπει να κάνει join στο `Documents` για να το πιάσει |
| Έργα | `ProjectId` είναι shadow property (δεν υπάρχει στις κλάσεις — οι μισές οντότητες ζουν στο `DocPro.DynamicForms`). Μπαίνει με `IsProjectScoped()` στο configuration κάθε πίνακα |
| Φίλτρο έργου | Named query filter `"Project"` σε κάθε πίνακα έργου: `ProjectId == DocProDbContext.CurrentProjectId`. Χωρίς τρέχον έργο δεν φαίνεται τίποτα. Το soft delete είναι πλέον το named filter `"SoftDelete"` — `IgnoreQueryFilters()` χωρίς όρισμα απαγορεύεται |
| Σύνθετα FK | Κάθε αναφορά μεταξύ πινάκων έργου είναι `(XId, ProjectId) → (Id, ProjectId)`: η ίδια η βάση αρνείται εγγραφή με κατηγορία, τύπο, πρότυπο ή λεξιλόγιο άλλου έργου |
| Σφράγιση | Το `DocProDbContext.SaveChanges` γράφει το `ProjectId` σε κάθε νέα γραμμή έργου και αρνείται αποθήκευση χωρίς τρέχον έργο ή σε ξένο έργο |
| Σύνθετα indexes | `SyncOutboxes(ProjectId, State, NextAttemptAt)`· `ReconciliationRuns(ProjectId, StartedAt)`· `FieldDefinitions(ProjectId, Key)` μη-unique· `PublishingMappings(ProjectId, SourceKey)` unique |
| CHECK constraint | `CK_FieldDefinitions_ColumnSpan`: `ColumnSpan BETWEEN 1 AND 4` |
| Concurrency | `Document.RowVersion` (`IsRowVersion`), ελέγχεται ρητά στο `DocumentService` |
| `CustomData` | ένα `nvarchar(max)` με JSON, με `ValueComparer` που συγκρίνει σειριοποιημένα· στον κώδικα είναι `CustomFieldValues`, όχι λεξικό |
| `Document.Files` | read-only στο aggregate, οπότε το EF γράφει την από κάτω λίστα: `Navigation(d => d.Files).UsePropertyAccessMode(PropertyAccessMode.Field)` |
| Διάταξη βασικών πεδίων | **δεν είναι πίνακας**: μία γραμμή JSON στο `ProjectSettings` ανά έργο, την οποία διαβάζει/γράφει το `BasicFieldLayoutService` πάνω στο σταθερό `BasicFieldCatalog` του κώδικα |

---

## 2. Οντότητες και enums (class diagram)

```mermaid
classDiagram
    direction LR

    class Document {
        <<Data.Cataloguing, aggregate>>
        +int Id
        +string Title
        +int CategoryId
        +int? SubCategoryId
        +int DocumentTypeId
        +DocumentClassification Classification
        +int TemplateVersionId
        +DateOnly? DocumentationDate
        +DateOnly? ScanningDate
        +string? Language
        +DocumentStatus Status
        +CustomFieldValues CustomData
        +string? ExternalItemId
        +SyncState SyncState
        +string? LastSyncedPayloadHash
        +DateTimeOffset? LastSyncedAt
        +bool IsDeleted
        +byte[] RowVersion
        +IReadOnlyList~DocumentFile~ Files
        +CreateDraft() Document
        +Rename() void
        +Reclassify() void
        +SetFieldValue() void
        +Validate() IReadOnlyList~FieldViolation~
        +Publish() void
        +CopyEditableStateFrom() void
        +AcceptSaved() void
        +ReplaceScans() void
    }

    class DocumentClassification {
        <<Data.Cataloguing, value object>>
        +int CategoryId
        +int? SubCategoryId
        +int DocumentTypeId
    }

    class ClassificationCatalog {
        <<Data.Cataloguing>>
        +bool IsEmpty
        +SubCategoriesOf() IReadOnlyList~SubCategory~
        +Create() DocumentClassification
        +Default() DocumentClassification
    }

    class CustomFieldValues {
        <<Data.Cataloguing, value object>>
        +int Count
        +HasValue() bool
        +GetValue() object?
        +Set() void
        +ToFormValues() IReadOnlyDictionary~string,object~
        +Clone() CustomFieldValues
    }

    class DocumentFile {
        <<Data.Cataloguing>>
        +int Id
        +int DocumentId
        +int SortOrder
        +string StorageProvider
        +string RelativePath
        +string FileName
        +string MimeType
        +long SizeBytes
        +string? Checksum
        +string? ExternalMediaId
        +IngestState IngestState
    }

    class Category {
        <<Data.Cataloguing>>
        +int Id
        +string Name
        +string? ExternalItemSetId
        +bool IsRetired
        +IList~SubCategory~ SubCategories
    }

    class SubCategory {
        <<Data.Cataloguing>>
        +int Id
        +int CategoryId
        +string Name
        +string? ExternalItemSetId
        +bool IsRetired
    }

    class DocumentType {
        <<Data.Cataloguing>>
        +int Id
        +string Name
        +string? ExternalTemplateId
        +bool IsRetired
    }

    class SyncOutbox {
        <<Data.Cataloguing>>
        +int Id
        +int DocumentId
        +SyncOperation Operation
        +string? PayloadHash
        +int Attempts
        +DateTimeOffset NextAttemptAt
        +SyncOutboxState State
        +string? LastError
    }

    class ReconciliationRun {
        <<Data.Cataloguing>>
        +int Id
        +DateTimeOffset StartedAt
        +DateTimeOffset? CompletedAt
        +int CheckedCount
        +int MissingCount
        +int UnknownCount
        +int LastCheckedDocumentId
        +string? Findings
    }

    class FormTemplate {
        <<DynamicForms>>
        +int Id
        +int? DocumentTypeId
        +string Name
        +int Version
        +FormTemplateState State
        +DateTimeOffset? PublishedAt
        +string? SourceTemplateExternalId
        +IList~FieldDefinition~ Fields
    }

    class FieldDefinition {
        <<DynamicForms>>
        +int Id
        +int TemplateId
        +string Key
        +string LabelEl
        +string? LabelEn
        +FieldType FieldType
        +bool IsRequired
        +bool IsSearchable
        +bool IsDeprecated
        +int DisplayOrder
        +int ColumnSpan
        +string? GroupName
        +string? ValidationJson
        +string? DefaultValue
        +int? VocabularyId
    }

    class Vocabulary {
        <<DynamicForms>>
        +int Id
        +string Name
        +string? ExternalId
        +IList~VocabularyTerm~ Terms
    }

    class VocabularyTerm {
        <<DynamicForms>>
        +int Id
        +int VocabularyId
        +string Value
        +int SortOrder
        +bool IsActive
        +string? ExternalId
    }

    class PublishingMapping {
        <<DynamicForms>>
        +int Id
        +string SourceKey
        +string TargetTerm
        +string TargetPropertyId
        +PublishingValueType ValueType
        +string? CustomVocabId
        +string? Language
        +MultiValueStrategy MultiValueStrategy
    }

    class InstanceSetting {
        <<Data.Settings>>
        +string Section
        +string Key
        +string Value
        +bool IsSecret
    }

    class ProjectSetting {
        <<Data.Projects, ProjectId shadow>>
        +string Section
        +string Key
        +string Value
        +bool IsSecret
    }

    class BasicFieldLayout {
        <<Data.Metadata>>
        +string Key
        +int DisplayOrder
        +int ColumnSpan
        +bool IsVisible
    }

    class ApplicationUser {
        <<Data.Identity>>
        +string? DisplayName
    }

    Document "1" *-- "0..*" DocumentFile : Files
    Document *-- CustomFieldValues : CustomData
    Document ..> DocumentClassification : Classification
    ClassificationCatalog ..> DocumentClassification : Create / Default
    Category "1" *-- "0..*" SubCategory : SubCategories
    FormTemplate "1" *-- "0..*" FieldDefinition : Fields
    Vocabulary "1" *-- "0..*" VocabularyTerm : Terms

    Document ..> Category : CategoryId
    Document ..> SubCategory : SubCategoryId
    Document ..> DocumentType : DocumentTypeId
    Document ..> FormTemplate : TemplateVersionId
    FieldDefinition ..> Vocabulary : VocabularyId
    SyncOutbox ..> Document : DocumentId
    PublishingMapping ..> FieldDefinition : SourceKey = Key
    ProjectSetting ..> BasicFieldLayout : JSON payload
    ApplicationUser --|> IdentityUser
```

Τα enums, όλα αποθηκευμένα ως `int`:

| Enum | Τιμές |
|---|---|
| `DocumentStatus` | Draft, Published |
| `SyncState` | NotSynced, Pending, Synced, Failed |
| `SyncOperation` | Publish, Unpublish, Update, IngestMedia |
| `SyncOutboxState` | Pending, Completed, Failed |
| `IngestState` | NotIngested, Ingested, Failed |
| `FormTemplateState` | Draft, Published |
| `FieldType` | βλ. `DocPro.DynamicForms/FieldType.cs` |
| `PublishingValueType` | βλ. `DocPro.DynamicForms/PublishingValueType.cs` |
| `MultiValueStrategy` | βλ. `DocPro.DynamicForms/MultiValueStrategy.cs` |

### Το `Document` ως aggregate

Το `Document` δεν είναι γραμμή με setters: είναι το aggregate πάνω στο οποίο στηρίζεται όλη η
καταχώρηση, και ταυτόχρονα η κλάση που χαρτογραφεί το EF. Δεν υπάρχει ξεχωριστή «οντότητα» από
κάτω — άρα δεν υπάρχει και τίποτα να αποκλίνει.

Κάθε setter είναι `private` και κάθε αλλαγή περνά από μέθοδο που λέει *τι* αλλάζει
(`Rename`, `Reclassify`, `SetDocumentationDate`, `SetFieldValue`, `Publish`, `SoftDelete`). Ο λόγος
δεν είναι τελετουργικός: η οθόνη καταχώρησης κρατούσε επτά σκιώδη αντίγραφα αυτών των στηλών, τα
απεικόνιζε σε lambda στην αποθήκευση και τα ξαναδιάβαζε στη φόρτωση — τρεις χάρτες, καθένας
ικανός να ξεχάσει ένα πεδίο μόνος του. Σήμερα η οθόνη επεξεργάζεται το ίδιο το aggregate.

Οι αναλλοίωτες ιδιότητες που κρατά:

| Αναλλοίωτη | Πού επιβάλλεται |
|---|---|
| Μια εγγραφή έχει πάντα ταξινόμηση και έκδοση προτύπου | `CreateDraft` — ο `private` constructor υπάρχει μόνο για το EF |
| Οι τρεις στήλες ταξινόμησης αλλάζουν μαζί | `Reclassify(DocumentClassification)` — δεν υπάρχει setter ανά id |
| Μια υποκατηγορία ανήκει στην κατηγορία της | `ClassificationCatalog.Create`, που παράγει τον συνδυασμό |
| Δημοσίευση μόνο με συμπληρωμένα τα υποχρεωτικά πεδία **και** τιμές εντός των κανόνων τους | `Publish` → `FormSchema.Validate` → `DocumentValidationException` |
| Η οθόνη δεν γράφει ποτέ πάνω σε στήλες της βάσης | `CopyEditableStateFrom` (τι κατέχει η οθόνη) / `AcceptSaved` (τι κατέχει η βάση) |
| Οι σαρώσεις είναι πάντα σε σειρά σελίδας | `ReplaceScans`, με `Files` read-only προς τα έξω |

**Το `DocumentClassification` είναι φακός, όχι στήλη.** Οι τρεις τιμές είναι σωστές μόνο μαζί,
οπότε ταξιδεύουν μαζί — αλλά *δεν* χαρτογραφείται ως complex property: παραμένει ανάγνωση των
τριών στηλών που η εγγραφή είχε πάντα, άρα δεν κόστισε migration.

**Ο έλεγχος είναι ένας.** Το `FormSchema.Validate` περνά μία φορά πάνω στα ενσωματωμένα και στα
πεδία του διαχειριστή μαζί· το `Document` του δίνει έναν `IFieldValueSource` που διαβάζει από τις
στήλες του για τα πρώτα και από το `CustomData` για τα δεύτερα. Πριν από αυτό ο κανόνας ήταν
γραμμένος τρεις φορές και τα αντίγραφα είχαν ήδη αποκλίνει: η οθόνη ζητούσε τίτλο, η πύλη
δημοσίευσης όχι.

### Δύο σχεδιαστικές επιλογές που εξηγούν το σχήμα

**Οι οντότητες δεν έχουν navigation properties προς τα πάνω.** `Document.CategoryId` είναι ένα
`int`, δεν υπάρχει `Document.Category`. Οι σχέσεις δηλώνονται στο configuration με
`HasOne<Category>().WithMany()` χωρίς navigation. Ό,τι χρειάζεται όνομα συλλογής το φορτώνει ο
service και το συνθέτει (`DocumentSummary`). Κόστος: κάθε ερώτημα που θέλει το όνομα κάνει join
με το χέρι. Όφελος: καμία οντότητα δεν σέρνει μαζί της μισό γράφο.

**Το `FieldDefinition.Key` επαναλαμβάνεται μεταξύ εκδόσεων προτύπου.** Ένα Draft κλωνοποιεί τα
πεδία του τελευταίου Published, οπότε το ίδιο `Key` υπάρχει σε πολλές γραμμές — γι' αυτό το index
δεν είναι unique και γι' αυτό το `PublishingMappings.SourceKey` (που είναι unique) δένει με το
*κλειδί* και όχι με το `FieldDefinition.Id`. Η μοναδικότητα «σε όλη την ιστορία» επιβάλλεται στο
`FormTemplateService`, που βλέπει `IsDeprecated` και ιστορικό — η βάση δεν μπορεί.

---

## 3. Επίπεδο υπηρεσιών

Κάθε περιοχή έχει ένα interface και μία υλοποίηση· όλες παίρνουν
`IDbContextFactory<DocProDbContext>` (Blazor Server: ένα context ανά λειτουργία, όχι ανά request)
και `TimeProvider`.

```mermaid
classDiagram
    direction TB

    class IDocumentService {
        <<interface>>
        GetAsync / SearchAsync
        GetMostRecentByUserAsync
        AddAsync / SaveAsync / DeleteAsync
        PublishAsync
        AddFileAsync / RemoveFileAsync / ReorderFilesAsync
        FindDocumentIdsByFilePathsAsync
        FindPossibleDuplicatesAsync
    }
    class IFormTemplateService {
        <<interface>>
        CreateOrOpenDraftAsync / PublishAsync
        AddFieldAsync / UpdateFieldAsync
        SwapFieldDisplayOrderAsync
        SetFieldDeprecatedAsync
    }
    class IBasicFieldLayoutService {
        <<interface>>
        GetAsync / SaveAsync
    }
    class IVocabularyService
    class ICategoryService
    class IDocumentTypeService
    class IInstanceSettingsService
    class IProjectSettingsService
    class IFieldMappingService
    class IPublishingSnapshotBuilder
    class IMediaIngestSnapshotBuilder
    class IPublishingTargetResolver
    class IReconciliationService
    class ISyncAdministrationService
    class IDryRunService
    class IDocumentStorageResolver

    class DocProDbContext {
        <<EF Core>>
        IdentityDbContext
        IDataProtectionKeyContext
    }

    class PublishingOutboxWorker {
        <<BackgroundService>>
    }
    class ReconciliationWorker {
        <<BackgroundService>>
    }
    class IPublishingTarget {
        <<interface, DocPro.Publishing>>
    }
    class IDocumentStorage {
        <<interface, DocPro.Storage>>
    }

    IDocumentService ..> DocProDbContext
    IFormTemplateService ..> DocProDbContext
    IBasicFieldLayoutService ..> IProjectSettingsService
    PublishingOutboxWorker ..> IPublishingTarget
    PublishingOutboxWorker ..> IPublishingSnapshotBuilder
    PublishingOutboxWorker ..> IMediaIngestSnapshotBuilder
    ReconciliationWorker ..> IReconciliationService
    IPublishingTargetResolver ..> IPublishingTarget
    IDocumentStorageResolver ..> IDocumentStorage
```

Η δημοσίευση δεν γίνεται ποτέ μέσα στο request: το `DocumentService.PublishAsync` γράφει γραμμή
στο `SyncOutboxes` και ο `PublishingOutboxWorker` τη στέλνει. Το `IPublishingTarget` (Omeka S
σήμερα) και το `IDocumentStorage` είναι τα δύο σημεία όπου το σύστημα ακουμπά τον έξω κόσμο.

Το `IDocumentService` δέχεται και επιστρέφει το aggregate, δεν το χειρίζεται: `AddAsync` και
`SaveAsync` παίρνουν το `Document` που κρατά η οθόνη, και το στιγμιότυπο του καλούντος είναι
αυτό που μένει χρησιμοποιήσιμο μετά — `AcceptSaved` του δίνει το id και το row version που
διάβασε το EF, αντί η οθόνη να ξαναδιαβάζει την εγγραφή. Η παλιά επανανάγνωση προλάβαινε να
πέσει ενώ ο καταχωρητής πληκτρολογούσε και έσβηνε ό,τι είχε γράψει στο μεταξύ. Τι αποφασίζει
ποιος: ο service κρατά το ρολόι (`RecordCreation`/`RecordModification`), τη συγχρονιστική
ουρά και τον έλεγχο ταυτοχρονισμού· το aggregate κρατά τους κανόνες.

---

## 4. Σημεία που αξίζει να κοιταχτούν στον έλεγχο ποιότητας

Καταγράφονται εδώ επειδή προκύπτουν από το σχήμα, όχι από το στυλ του κώδικα:

1. **`Document.TemplateVersionId` χωρίς FK.** Κάθε εγγραφή καρφιτσώνεται σε έκδοση προτύπου, αλλά
   τίποτα στη βάση δεν εμποδίζει τη διαγραφή του προτύπου ή μια τιμή που δεν αντιστοιχεί σε
   γραμμή. Ο κώδικας το αντιμετωπίζει με `SingleOrDefaultAsync` + exception.
2. **`DocumentFiles.RelativePath` χωρίς unique index.** Ο κανόνας «καμία σάρωση σε δύο εγγραφές»
   επιβάλλεται μόνο στην εφαρμογή, με δύο ελέγχους (στον picker και στην επισύναψη). Δύο χρήστες
   ταυτόχρονα μπορούν ακόμη να περάσουν.
3. **Soft delete με μερική κάλυψη.** Το query filter υπάρχει μόνο στο `Document`. Ήδη μας κόστισε
   ένα bug (σαρώσεις διαγραμμένης εγγραφής έμεναν κλειδωμένες)· κάθε νέο ερώτημα που ξεκινά από
   `DocumentFiles` ή `SyncOutboxes` έχει το ίδιο ρίσκο.
4. **Cascade delete προς `DocumentFiles`/`SyncOutboxes` που ουσιαστικά δεν ενεργοποιείται ποτέ**,
   αφού η διαγραφή είναι soft. Είναι σωστό, αλλά σημαίνει ότι οι γραμμές συσσωρεύονται.
5. **Το `CustomData` δεν είναι queryable.** Η αναζήτηση σε `IsSearchable` πεδία (Phase 5) δεν
   γίνεται με το σημερινό σχήμα χωρίς computed columns ή `OPENJSON`.
6. **`ValidationJson` / `Findings` ως αδόμητο κείμενο.** Καμία επικύρωση σχήματος στη βάση. Οι
   κανόνες (`maxLength`, `minimum`, `maximum`, `pattern`) εφαρμόζονται από το `FormSchema`, αλλά
   ένας κανόνας που δεν διαβάζεται — κακό JSON, regex που δεν μεταγλωττίζεται, όριο σε λάθος
   τύπο πεδίου — σιωπά αντί να απορρίπτει: το αντίθετο θα άφηνε εγγραφές μόνιμα αδημοσίευτες.
   Δεν υπάρχει ακόμη τίποτα που να το λέει στον διαχειριστή τη στιγμή που το γράφει.
7. **Η διάταξη βασικών πεδίων σε `ProjectSettings` ανά έργο** γλιτώνει migration, αλλά σημαίνει ότι μια
   δομή που ο admin επεξεργάζεται καθημερινά δεν έχει ούτε τύπο ούτε constraint στη βάση.
