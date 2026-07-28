# Phase 0 Research: Document Upload and Management

**Date**: 2026-07-28  
**Feature**: [spec.md](spec.md)

All Technical Context fields are resolved. The decisions below reconcile stakeholder implementation constraints, the clarified specification, the project constitution, and existing code conventions.

## 1. Blazor Multi-File Handoff

**Decision**: Use Blazor Server `InputFile` with `multiple`; for each selected `IBrowserFile`, capture name/size/content type, copy `OpenReadStream(25 MB)` immediately into a bounded `MemoryStream`, clear the browser-file reference, and process batch items sequentially.

**Rationale**: This is the stakeholder-mandated lifetime pattern and avoids retaining disposed browser-file streams across asynchronous UI/service boundaries. Sequential processing bounds peak managed payload memory to one file (25 MB) plus overhead while allowing per-file results.

**Alternatives considered**:
- Stream directly from `IBrowserFile` into storage: lower memory, but conflicts with the explicit stakeholder requirement to detach browser-file lifetime via `MemoryStream`.
- JavaScript/resumable upload protocol: unnecessary for a 25 MB ceiling and adds runtime/deployment complexity.
- Hold all selected files in memory: rejected because batch size is not bounded independently of per-file size.

## 2. Validation and Malware Scanning Pipeline

**Decision**: Use an `IMalwareScanService` abstraction with a Windows implementation that invokes the locally installed Defender `MpCmdRun.exe`. Write each upload to a private staging file, validate extension/MIME/signature/size, await a custom Defender scan, and fail closed on threat, unavailable scanner, timeout, cancellation, or inconclusive/error exit. Only clean files may be promoted to permanent storage.

**Rationale**: FR-007 and clarification require local Defender, scanning before permanent storage, and rejection when scanning cannot complete. Staging allows Defender to scan a file path without exposing untrusted content or creating live metadata.

**Alternatives considered**:
- Fire-and-forget scan after persistence: rejected because a malicious file would become accessible before verdict and contradicts the fail-closed spec.
- Validation only: rejected by clarification.
- Bundled antivirus or cloud scanning: rejected due to offline-first and simplicity constraints.

## 3. Filesystem Storage and Compensation

**Decision**: Define `IFileStorageService` around relative storage keys and staging/promote/open/delete operations. Use configurable roots outside `wwwroot`: `AppData/upload-staging` and `AppData/uploads`. Permanent keys follow `{userId}/{projectId|personal}/{guid}.{ext}`. Orchestration order is stage → validate → scan → promote → save metadata/activity; if persistence fails, delete the promoted file. Always remove staging files in `finally`.

For hard delete, move the permanent file to a private deletion-staging location, atomically save the deletion activity and remove live database metadata, then permanently delete the staged file. On database failure, restore the file.

**Rationale**: GUID names prevent path traversal/collision; relative keys support future blob storage; explicit compensation satisfies the no-orphans requirement across non-transactional filesystem and database resources.

**Alternatives considered**:
- Save metadata before the file: rejected because file failures create orphaned records.
- Store under `wwwroot`: rejected because it bypasses authorization.
- Distributed transaction over filesystem and SQL Server: unavailable and excessive for this training application.

## 4. Authorized Download and Preview

**Decision**: Add MVC controller actions under `/api/documents/{documentId}/download` and `/api/documents/{documentId}/preview`, protected by `[Authorize]`. Register `AddControllers`/`MapControllers`. The controller extracts `NameIdentifier`, delegates permission checks/opening/activity logging to `IDocumentService`, and returns streamed `FileResult` responses. Preview is limited to PDF, JPEG, and PNG and uses inline content disposition; download uses attachment disposition and the sanitized original display name.

**Rationale**: Binary HTTP responses are an external browser contract and fit controllers better than Blazor circuit transfer. Service-owned authorization matches the constitution and existing IDOR-protection convention. No client sees or supplies a storage key.

**Alternatives considered**:
- Static-file middleware: rejected because it cannot enforce per-document access.
- Minimal APIs: valid but less aligned with the project's layered, discoverable teaching style.
- Transfer binary content over the Blazor circuit: avoidable memory/circuit pressure and poor browser download semantics.

## 5. Data Model and Search

**Decision**: Add normalized `Document`, `DocumentTag`, `DocumentShare`, `DocumentTask`, and immutable `DocumentActivity` entities. `DocumentId` and other keys are integers; category remains constrained text. `DocumentShare` represents exactly one target: user or department. `DocumentActivity.DocumentId` is a retained scalar identifier without a cascading FK to live `Document`.

Use `AsNoTracking`, projection DTOs, bounded result sets, and a single database authorization predicate covering Administrator, owner, project manager/member, direct share, department share, and Team Lead department scope where the operation permits it. Index uploader/date, project/date, category/date, share targets, tags, task links, and activity report dimensions. Use escaped `LIKE`/`Contains` matching for the 500-document target; do not add full-text search infrastructure unless measured tests miss the two-second target.

**Rationale**: Normalized relationships avoid delimiter parsing and support permission-aware joins. SQL-side authorization prevents data leakage and N+1 filtering. The stated scale does not justify Elasticsearch or additional services.

**Alternatives considered**:
- Comma-separated tags: simpler schema but ambiguous matching and poor indexing.
- Soft-delete live documents: rejected because the clarified requirement explicitly hard-deletes live metadata.
- External search engine: rejected as offline infrastructure and disproportionate to 500 documents.

## 6. Role and Sharing Authorization

**Decision**: Centralize reusable authorization predicates/helpers in `DocumentService`, while each public operation states its required capability. Access paths are owner, Administrator, associated-project membership/manager, direct user share, and current Department-claim share. Team Leads may view/download and edit metadata for documents uploaded by users in the same department, but cannot replace/delete unless independently authorized as uploader or project manager. Sharing is owner-only.

**Rationale**: This exactly applies the clarification answers and preserves defense in depth. Fetch-by-ID methods return no document content or storage details until authorization succeeds.

**Alternatives considered**:
- Page-only authorization: rejected by constitution.
- Load then filter in memory: rejected due to IDOR and search-result leakage risk.
- Persist department membership snapshots per recipient: rejected because access must follow the user's current Department claim.

## 7. Audit Retention and Reporting

**Decision**: Insert immutable `DocumentActivity` rows for upload, download, delete, and share with document ID, title snapshot, actor, action, timestamp, and reportable snapshots (file type/uploader where needed). Do not configure a live `Document` FK. Hard deletion removes shares/tags/task links/document row and file but retains activities indefinitely. Application code exposes append/query operations only; no update/delete operation.

**Rationale**: Reports must survive hard deletion and must not depend on missing live metadata. Denormalized snapshots are intentional compliance data, not a soft-delete substitute.

**Alternatives considered**:
- Nullable FK with `SetNull`: loses the required historical document ID or complicates delete behavior.
- Cascade delete: violates retention.
- Separate archive database/table: unnecessary complexity for current scale.

## 8. Testing Strategy

**Decision**: Add `ContosoDashboard.Tests` targeting .NET 10 with xUnit. Use temporary directories and fakes for storage/scanner unit tests; SQL Server LocalDB for integration tests that depend on relational joins, delete behavior, and authorization; ASP.NET Core integration tests for authenticated download/preview responses. Test Defender command construction and result mapping behind a process-runner abstraction rather than requiring malware samples in routine tests. Retain documented manual checks for the real Defender executable and Blazor browser workflow.

**Rationale**: Security-relevant behavior is practical to automate and mandated by the constitution. LocalDB tests match production query/delete semantics more closely than EF InMemory.

**Alternatives considered**:
- EF InMemory for authorization integration tests: rejected because it does not reproduce relational translation/constraints.
- Browser-only manual testing: insufficient for IDOR and compensation regression coverage.
- Full Selenium suite: deferred; too costly for all scenarios, though a future critical happy-path smoke test may be added.

## 9. Existing Integration Conventions

**Decision**: Extend existing interfaces and pages rather than introducing new application layers. Register scoped `IDocumentService`, singleton/configured local storage and malware scanning services as appropriate, extend `NotificationType`, and add document summary/recent methods to `IDashboardService`. Attachments integrate through a `DocumentTask` join and existing task authorization. Navigation uses the existing `NavMenu.razor` pattern.

**Rationale**: The repository already uses constructor injection, service interfaces co-located with implementations, EF Core in services, explicit requesting-user IDs, and Blazor `[Authorize]` pages. Following those conventions minimizes training overhead.

**Alternatives considered**:
- Separate repository/domain projects: no current boundary justifies a multi-project rewrite.
- Generic repository/unit-of-work abstraction: duplicates EF Core and obscures teaching value.
