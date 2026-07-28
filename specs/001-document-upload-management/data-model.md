# Data Model: Document Upload and Management

**Feature**: [spec.md](spec.md)  
**Database**: SQL Server LocalDB via Entity Framework Core 10

## Entity Relationship Summary

```text
User 1 ── * Document (uploader)
Project 0..1 ── * Document
Document 1 ── * DocumentTag
Document 1 ── * DocumentShare
Document 1 ── * DocumentTask * ── 1 TaskItem
User 1 ── * DocumentShare (direct recipient, optional)
User 1 ── * DocumentShare (shared by)
User 1 ── * DocumentActivity (actor)
DocumentActivity -- historical DocumentId only; no FK to live Document
```

## Document

Represents live metadata for one permanently stored file.

| Field | Type | Required | Rules |
|------|------|----------|-------|
| `DocumentId` | int | Yes | Identity primary key; never a GUID. |
| `Title` | string | Yes | Trimmed; 1–255 characters. Batch default derives from original file name without extension and remains editable. |
| `Description` | string? | No | Maximum 2,000 characters. |
| `Category` | string | Yes | Maximum 50 characters; one of: `Project Documents`, `Team Resources`, `Personal Files`, `Reports`, `Presentations`, `Other`. Stored as text. |
| `OriginalFileName` | string | Yes | Display/download name only; maximum 255 characters; never used to form a path. |
| `StorageKey` | string | Yes | Relative key only; maximum 500 characters; pattern `{userId}/{projectId|personal}/{guid}.{ext}`; unique. Never returned to clients. |
| `FileSizeBytes` | long | Yes | `1..26,214,400` (25 MiB maximum). |
| `ContentType` | string | Yes | Maximum 255 characters; must match approved extension/signature mapping. |
| `FileExtension` | string | Yes | Canonical lowercase allowlisted extension; maximum 10 characters. |
| `UploadedAtUtc` | DateTime | Yes | Set by server in UTC. |
| `UpdatedAtUtc` | DateTime | Yes | Set by server; initially equals upload time. |
| `UploadedByUserId` | int | Yes | FK to `User`; restrict delete. |
| `ProjectId` | int? | No | FK to `Project`; user must be project member/manager when assigned. Restrict delete. |

**Relationships**:
- One uploader (`User`) to many documents.
- Optional project to many documents.
- Owns many tags, shares, and task links; these cascade when live metadata is hard-deleted.
- Has no navigation to retained activities because activities must survive deletion.

**Indexes**:
- Unique: `StorageKey`.
- `(UploadedByUserId, UploadedAtUtc)` for My Documents/recent documents.
- `(ProjectId, UploadedAtUtc)` for project documents.
- `(Category, UploadedAtUtc)` for filters.
- `Title` for ordered lists; text search still uses bounded SQL matching at current scale.

**Validation**:
- Supported canonical extensions: `.pdf`, `.doc`, `.docx`, `.xls`, `.xlsx`, `.ppt`, `.pptx`, `.txt`, `.jpg`, `.jpeg`, `.png`.
- Extension, declared content type, and file signature must be mutually consistent.
- Document row is created only after clean Defender verdict and promotion to permanent storage.

## DocumentTag

One normalized search tag assigned to a document.

| Field | Type | Required | Rules |
|------|------|----------|-------|
| `DocumentTagId` | int | Yes | Identity primary key. |
| `DocumentId` | int | Yes | FK to `Document`; cascade on document hard delete. |
| `Value` | string | Yes | Trimmed; 1–50 characters; comparison uses normalized case. |
| `NormalizedValue` | string | Yes | Upper-invariant normalized value; 1–50 characters. |

**Constraints and indexes**:
- Unique `(DocumentId, NormalizedValue)` prevents duplicate tags on one document.
- Index `NormalizedValue` supports tag search.
- Maximum 20 tags per document; duplicates and empty values are rejected.

## DocumentShare

Grants document access to exactly one direct user or one department.

| Field | Type | Required | Rules |
|------|------|----------|-------|
| `DocumentShareId` | int | Yes | Identity primary key. |
| `DocumentId` | int | Yes | FK to `Document`; cascade on document hard delete. |
| `RecipientUserId` | int? | Conditional | FK to `User`; set only for direct share. |
| `RecipientDepartment` | string? | Conditional | Maximum 100 characters; set only for department share. |
| `SharedByUserId` | int | Yes | FK to owner who performed share; restrict delete. |
| `SharedAtUtc` | DateTime | Yes | Server UTC timestamp. |

**Constraints and indexes**:
- Check constraint: exactly one of `RecipientUserId` or `RecipientDepartment` is non-null.
- Unique filtered target constraints prevent duplicate direct/department shares for a document.
- Index `(RecipientUserId, DocumentId)` for Shared with Me.
- Index `(RecipientDepartment, DocumentId)` for Department-claim access.

**Authorization semantics**:
- Only the document owner may create shares.
- Department access follows the recipient's current `Department` claim; it is not expanded into per-user rows.
- Deleting a live document deletes its share grants.

## DocumentTask

Associates existing or newly uploaded documents with tasks.

| Field | Type | Required | Rules |
|------|------|----------|-------|
| `DocumentTaskId` | int | Yes | Identity primary key. |
| `DocumentId` | int | Yes | FK to `Document`; cascade on document hard delete. |
| `TaskId` | int | Yes | FK to `TaskItem`; cascade/restrict follows existing task lifecycle decision. |
| `AttachedByUserId` | int | Yes | FK to `User`; restrict delete. |
| `AttachedAtUtc` | DateTime | Yes | Server UTC timestamp. |

**Constraints and indexes**:
- Unique `(DocumentId, TaskId)` prevents duplicate attachment.
- Index `TaskId` supports task detail queries.
- A document attached/uploaded from a task must have `ProjectId` equal to the task's project.

## DocumentActivity

Immutable audit event retained indefinitely, including after live document deletion.

| Field | Type | Required | Rules |
|------|------|----------|-------|
| `DocumentActivityId` | long | Yes | Identity primary key. |
| `DocumentId` | int | Yes | Historical identifier only; deliberately no FK to `Document`. |
| `DocumentTitleSnapshot` | string | Yes | Maximum 255 characters; title at event time. |
| `OriginalFileNameSnapshot` | string? | No | Maximum 255 characters; retained where useful for reports. |
| `ContentTypeSnapshot` | string? | No | Maximum 255 characters; supports type reports after deletion. |
| `UploaderUserIdSnapshot` | int | Yes | Historical uploader identifier; scalar snapshot. |
| `ActorUserId` | int | Yes | FK to current `User`; restrict delete. |
| `Action` | string | Yes | Maximum 20 characters; `Upload`, `Download`, `Delete`, or `Share`. |
| `OccurredAtUtc` | DateTime | Yes | Server UTC timestamp. |
| `Details` | string? | No | Maximum 1,000 characters; structured, non-secret context such as share target type/name. Never stores paths or file content. |

**Indexes and immutability**:
- `(DocumentId, OccurredAtUtc)` for history.
- `(Action, OccurredAtUtc)` for access-pattern reports.
- `(UploaderUserIdSnapshot, OccurredAtUtc)` for active-uploader reports.
- `(ContentTypeSnapshot, OccurredAtUtc)` for uploaded-type reports.
- Application exposes insert/query only. Activities never cascade from `Document` and have no update/delete workflow.

## Existing Entity Changes

### User

Add navigation collections only if useful for EF configuration:
- `UploadedDocuments`
- `ReceivedDocumentShares`
- `CreatedDocumentShares`
- `DocumentActivities`

Existing `Department` and `Role` remain the authority for department sharing and role checks.

### Project

Add `Documents`. Existing `ProjectManagerId` and `ProjectMembers` determine project document authorization.

### TaskItem

Add `DocumentTasks` for task detail attachments.

### Notification

Extend `NotificationType` with document-specific values:
- `DocumentShared`
- `ProjectDocumentAdded`

Notifications reference document IDs through existing optional/general reference fields if available; otherwise add a nullable, non-cascading `RelatedDocumentId` scalar rather than a required live FK.

## State Transitions

### Upload

```text
Selected
  → CopiedToBoundedMemory
  → Staged
  → ContentValidated
  → DefenderScanning
  → Clean
  → PromotedToPermanentStorage
  → MetadataAndUploadActivityCommitted
  → Available
```

Failure from any state before `Available` yields `Rejected` and removes staging/permanent artifacts created by that attempt. Batch files transition independently.

### File Replacement

```text
Available
  → ReplacementStaged
  → ContentValidated
  → DefenderScanning
  → Clean
  → ReplacementPromoted
  → DocumentStorageKey/metadata swapped
  → PreviousFileDeleted
  → Available
```

If database swap fails, delete the replacement and keep the previous file/key. No prior-version record is retained.

### Hard Delete

```text
Available
  → DeleteConfirmed
  → FileMovedToDeletionStaging
  → DeleteActivityInserted + LiveMetadataDeleted (single DB transaction)
  → StagedFilePermanentlyDeleted
  → Deleted
```

On database failure, restore the staged file. `DocumentActivity` rows remain indefinitely.

## Authorization Matrix

| Capability | Owner | Project member | Direct/department recipient | Team Lead (uploader's dept.) | Project Manager | Administrator |
|-----------|-------|----------------|-----------------------------|-------------------------------|-----------------|---------------|
| List/search/view | Yes | If project doc | Yes | Yes | For managed project | All |
| Download/preview | Yes | If project doc | Yes | Yes | For managed project | All |
| Edit metadata | Yes | No | No | Yes | For managed project | All |
| Replace file | Yes | No | No | No | For managed project | All |
| Delete | Yes | No | No | No | For managed project | All |
| Share | Yes | No | No | No | Only if also owner | All |
| Reports | No | No | No | No | No | All |

Every query and command receives authenticated user ID, role, and department from trusted server-side claims/context; caller-supplied identity values are never authoritative.
