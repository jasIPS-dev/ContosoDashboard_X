# Tasks: Document Upload and Management

**Input**: Design documents from `/specs/001-document-upload-management/`  
**Prerequisites**: `plan.md`, `spec.md`, `research.md`, `data-model.md`, `contracts/`, `quickstart.md`

**Tests**: Focused automated tests are included because the project constitution requires practical automation for security-relevant authorization, IDOR, filesystem compensation, malware-scan failure, and audit-retention behavior.

**Organization**: Tasks are grouped by user story so each story can be implemented and validated as an independent increment after the shared foundation.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel because it touches different files and does not depend on an incomplete task in the same phase.
- **[Story]**: Maps the task to a user story from `spec.md`.
- Every task names the exact file or directory it changes.

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: Establish test and configuration surfaces without changing document behavior.

- [ ] T001 Create the .NET 10 xUnit test project with a reference to the web project and required test packages in `ContosoDashboard.Tests/ContosoDashboard.Tests.csproj`
- [ ] T002 [P] Add local upload, staging, deletion-staging, maximum-size, and Defender timeout settings in `ContosoDashboard/appsettings.json`
- [ ] T003 [P] Add matching development overrides for document storage and scanning in `ContosoDashboard/appsettings.Development.json`
- [ ] T004 [P] Exclude runtime document storage directories and test artifacts in `.gitignore`

**Checkpoint**: The test project restores and document infrastructure can be configured without hard-coded environment paths.

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: Add the data, storage, scanning, authorization context, and dependency-injection foundation required by every user story.

**CRITICAL**: No user story implementation begins until this phase is complete.

- [ ] T005 [P] Create the live document entity, category constants, file metadata constraints, and uploader/project navigations in `ContosoDashboard/Models/Document.cs`
- [ ] T006 [P] Create normalized document tag entity and validation limits in `ContosoDashboard/Models/DocumentTag.cs`
- [ ] T007 [P] Create direct-user/department document share entity with exclusive-target validation in `ContosoDashboard/Models/DocumentShare.cs`
- [ ] T008 [P] Create task attachment join entity and uniqueness fields in `ContosoDashboard/Models/DocumentTask.cs`
- [ ] T009 [P] Create immutable retained activity entity and action constants in `ContosoDashboard/Models/DocumentActivity.cs`
- [ ] T010 Add document DbSets, relationships, delete behaviors, check constraints, unique constraints, and query/report indexes in `ContosoDashboard/Data/ApplicationDbContext.cs`
- [ ] T011 [P] Implement configurable relative-key staging, promotion, open, move-for-delete, restore, and cleanup operations behind `IFileStorageService` in `ContosoDashboard/Services/FileStorageService.cs`
- [ ] T012 [P] Implement `IMalwareScanService` and injectable process execution for fail-closed Windows Defender scanning, timeout, cancellation, and exit mapping in `ContosoDashboard/Services/MalwareScanService.cs`
- [ ] T013 [P] Add document request/result/filter/sort DTOs that exclude storage keys and physical paths in `ContosoDashboard/Models/DocumentContracts.cs`
- [ ] T014 Ensure mock login emits valid NameIdentifier, Name, Email, Role, and Department claims in `ContosoDashboard/Pages/Login.cshtml.cs`
- [ ] T015 Register MVC controllers, document services, storage options, storage implementation, Defender scanner, and controller routes in `ContosoDashboard/Program.cs`
- [ ] T016 Add reusable authenticated-user parsing for user ID, role, and department claims in `ContosoDashboard/Services/CurrentUserContext.cs`
- [ ] T017 Create LocalDB-backed integration fixture helpers and isolated test data builders in `ContosoDashboard.Tests/Integration/DocumentDatabaseFixture.cs`

**Checkpoint**: A clean LocalDB can create the document schema, services resolve through DI, storage/scanning contracts are usable, and no document content is publicly served.

---

## Phase 3: User Story 1 - Upload a Document with Metadata (Priority: P1) MVP

**Goal**: Authenticated users can securely upload one or more supported files with shared batch metadata and independently editable titles; only clean, authorized uploads become live documents.

**Independent Test**: Login as an Employee, upload a valid PDF and PNG with category/project/tags, and verify each appears with captured metadata; repeat with oversized, unsupported, signature-mismatched, infected, unscannable, and mixed-result batches and verify no orphaned file/record is created.

### Tests for User Story 1

- [ ] T018 [P] [US1] Add red tests for extension, MIME, signature, 25 MB, required metadata, category, and tag validation in `ContosoDashboard.Tests/Unit/Services/DocumentValidationServiceTests.cs`
- [ ] T019 [P] [US1] Add red tests for clean/threat/error/timeout Defender result mapping and fail-closed behavior in `ContosoDashboard.Tests/Unit/Services/MalwareScanServiceTests.cs`
- [ ] T020 [P] [US1] Add red tests for stage-scan-promote-persist ordering, project authorization, mixed batch outcomes, and file/database compensation in `ContosoDashboard.Tests/Integration/Services/DocumentUploadServiceTests.cs`

### Implementation for User Story 1

- [ ] T021 [US1] Implement supported extension/MIME/signature validation, metadata validation, and safe title/tag normalization in `ContosoDashboard/Services/DocumentValidationService.cs`
- [ ] T022 [US1] Implement `IDocumentService` upload orchestration with project membership checks, sequential per-file processing, Defender gating, compensation, and Upload activity insertion in `ContosoDashboard/Services/DocumentService.cs`
- [ ] T023 [US1] Build the authenticated multi-file upload page with bounded MemoryStream handoff, per-file editable titles, shared metadata, progress/results, `@key` reset, and browser-file cleanup in `ContosoDashboard/Pages/DocumentUpload.razor`
- [ ] T024 [US1] Add the Documents navigation entry and upload command in `ContosoDashboard/Shared/NavMenu.razor`
- [ ] T025 [US1] Run the US1 tests and verify the secure upload scenarios from `specs/001-document-upload-management/quickstart.md`

**Checkpoint**: User Story 1 is a deployable MVP: secure personal/project uploads work independently and failed files leave no live metadata or storage artifacts.

---

## Phase 4: User Story 2 - Browse, Filter, and Search Documents (Priority: P2)

**Goal**: Users can find authorized personal, project, and shared documents by browsing, sorting, filtering, and searching within the performance target.

**Independent Test**: Seed mixed owner/project/share/department documents, query as each role, and verify My Documents, project views, filters, sorts, and searches return only authorized records within two seconds for 500 documents.

### Tests for User Story 2

- [ ] T026 [P] [US2] Add red LocalDB tests for owner, project, direct-share, department-share, Team Lead, Project Manager, and Administrator list/search isolation in `ContosoDashboard.Tests/Integration/Authorization/DocumentQueryAuthorizationTests.cs`
- [ ] T027 [P] [US2] Add red tests for title/description/tag/uploader/project search, category/project/date filters, sort directions, result bounds, and 500-document timing in `ContosoDashboard.Tests/Integration/Services/DocumentSearchTests.cs`

### Implementation for User Story 2

- [ ] T028 [US2] Implement no-tracking projected My Documents, project, shared, filtered, sorted, and escaped search queries with SQL-side authorization in `ContosoDashboard/Services/DocumentService.cs`
- [ ] T029 [US2] Build the authenticated documents page with My/Project/Shared tabs, search, filters, sort controls, stable loading/empty/error states, and capability-aware actions in `ContosoDashboard/Pages/Documents.razor`
- [ ] T030 [US2] Add the authorized project documents section and project-manager upload entry point in `ContosoDashboard/Pages/ProjectDetails.razor`
- [ ] T031 [US2] Run the US2 tests and verify list/search isolation and performance scenarios from `specs/001-document-upload-management/quickstart.md`

**Checkpoint**: User Story 2 independently delivers permission-safe document discovery without requiring edit/delete/share/report workflows.

---

## Phase 5: User Story 3 - Download, Preview, and Manage Own Documents (Priority: P3)

**Goal**: Authorized users can download and preview content, while owners and authorized managers can edit metadata, replace scanned files, and permanently delete live documents without deleting audit history.

**Independent Test**: Use an existing document to verify authorized PDF/image preview and download, metadata update, clean replacement, confirmed hard deletion, IDOR denial, unsupported preview response, and retained activities after deletion.

### Tests for User Story 3

- [ ] T032 [P] [US3] Add red authenticated endpoint tests for download/preview MIME and disposition headers, `415` fallback, anonymous challenge, and indistinguishable missing/unauthorized `404` responses in `ContosoDashboard.Tests/Integration/Controllers/DocumentsControllerTests.cs`
- [ ] T033 [P] [US3] Add red tests for owner/Team Lead/Project Manager/Administrator edit-replace-delete permissions, replacement compensation, delete rollback, and retained activities in `ContosoDashboard.Tests/Integration/Services/DocumentLifecycleTests.cs`

### Implementation for User Story 3

- [ ] T034 [US3] Implement authorized content-open, metadata edit, scanned replacement swap, and compensating hard-delete workflows in `ContosoDashboard/Services/DocumentService.cs`
- [ ] T035 [US3] Implement authenticated download and PDF/JPEG/PNG preview endpoints with no path disclosure, private no-store headers, safe filenames, and successful Download activity insertion in `ContosoDashboard/Controllers/DocumentsController.cs`
- [ ] T036 [US3] Add metadata edit, file replacement, preview/download, and permanent-delete confirmation workflows to `ContosoDashboard/Pages/Documents.razor`
- [ ] T037 [US3] Run the US3 tests and verify endpoint IDOR, preview/download, replacement, delete rollback, and audit-retention scenarios from `specs/001-document-upload-management/quickstart.md`

**Checkpoint**: User Story 3 independently completes the secure live document lifecycle while preserving immutable historical activity.

---

## Phase 6: User Story 4 - Share Documents and Receive Notifications (Priority: P4)

**Goal**: Owners can share with users or departments, recipients receive notifications and access through Shared with Me, and project members are notified of new project documents.

**Independent Test**: Share documents directly and with Engineering, log in as recipients, and verify one notification, current-claim-based access, Shared with Me visibility, duplicate prevention, mutation denial, and project-upload notifications.

### Tests for User Story 4

- [ ] T038 [P] [US4] Add red tests for owner-only sharing, exclusive user/department targets, duplicate prevention, current Department-claim access, recipient mutation denial, and share activity insertion in `ContosoDashboard.Tests/Integration/Services/DocumentSharingTests.cs`
- [ ] T039 [P] [US4] Add red tests for direct, department, and project-document notification recipient selection, actor exclusion, and deduplication in `ContosoDashboard.Tests/Unit/Services/DocumentNotificationTests.cs`

### Implementation for User Story 4

- [ ] T040 [US4] Implement owner-only direct-user and department sharing, shared queries, Share activity insertion, and current-claim authorization in `ContosoDashboard/Services/DocumentService.cs`
- [ ] T041 [US4] Add `DocumentShared` and `ProjectDocumentAdded` notification types and safe document reference fields in `ContosoDashboard/Models/Notification.cs`
- [ ] T042 [US4] Implement deduplicated direct, department, and project-member document notifications with actor exclusion in `ContosoDashboard/Services/NotificationService.cs`
- [ ] T043 [US4] Build owner share controls and recipient feedback in `ContosoDashboard/Pages/Documents.razor`
- [ ] T044 [US4] Build the authenticated Shared with Me view with direct/department source labels and read-only recipient actions in `ContosoDashboard/Pages/SharedDocuments.razor`
- [ ] T045 [US4] Add the Shared with Me navigation entry in `ContosoDashboard/Shared/NavMenu.razor`
- [ ] T046 [US4] Run the US4 tests and verify direct, department, project-notification, and revoked-department-access scenarios from `specs/001-document-upload-management/quickstart.md`

**Checkpoint**: User Story 4 independently adds controlled collaboration without broadening recipient mutation rights.

---

## Phase 7: User Story 5 - Task and Dashboard Integration (Priority: P5)

**Goal**: Users can view/attach/upload documents from tasks, and the dashboard shows the current user's five recent uploads and live document count.

**Independent Test**: Attach or upload from an authorized task, verify automatic project association and duplicate prevention, then upload six documents and verify the dashboard count and newest-five ordering.

### Tests for User Story 5

- [ ] T047 [P] [US5] Add red tests for task/document dual authorization, project consistency, upload-from-task association, and duplicate attachment prevention in `ContosoDashboard.Tests/Integration/Services/DocumentTaskIntegrationTests.cs`
- [ ] T048 [P] [US5] Add red tests for current-user document count and five-item recent ordering/isolation in `ContosoDashboard.Tests/Integration/Services/DocumentDashboardIntegrationTests.cs`

### Implementation for User Story 5

- [ ] T049 [US5] Add task document list, attach-existing, and upload-from-task service methods with task authorization and project consistency checks in `ContosoDashboard/Services/TaskService.cs`
- [ ] T050 [US5] Add related-document display, attach selection, and project-locked upload entry point to `ContosoDashboard/Pages/Tasks.razor`
- [ ] T051 [US5] Add current-user document count and five most recent uploads to the dashboard result contract and queries in `ContosoDashboard/Services/DashboardService.cs`
- [ ] T052 [US5] Add stable document summary and Recent Documents sections with empty state to `ContosoDashboard/Pages/Index.razor`
- [ ] T053 [US5] Run the US5 tests and verify task attachment and dashboard scenarios from `specs/001-document-upload-management/quickstart.md`

**Checkpoint**: User Story 5 independently embeds document access in existing task and dashboard workflows.

---

## Phase 8: User Story 6 - Activity Tracking and Administrator Reports (Priority: P6)

**Goal**: Every required document action is represented by immutable retained activity, and Administrators can report on types, uploaders, and access patterns while other roles receive no data.

**Independent Test**: Perform uploads, downloads, shares, and deletion, then verify all events and deleted-document snapshots in Administrator reports; verify every non-Administrator is denied.

### Tests for User Story 6

- [ ] T054 [P] [US6] Add red tests for one immutable activity per upload/download/share/delete, snapshot completeness, and survival after hard deletion in `ContosoDashboard.Tests/Integration/Services/DocumentActivityTests.cs`
- [ ] T055 [P] [US6] Add red tests for report aggregation, date filtering, deleted-document inclusion, and Administrator-only authorization in `ContosoDashboard.Tests/Integration/Services/DocumentReportingTests.cs`

### Implementation for User Story 6

- [ ] T056 [US6] Centralize append-only activity creation and Administrator-only type/uploader/access report queries in `ContosoDashboard/Services/DocumentService.cs`
- [ ] T057 [US6] Build the Administrator-policy reports page with date filters, uploaded-type, active-uploader, and access-pattern views in `ContosoDashboard/Pages/DocumentReports.razor`
- [ ] T058 [US6] Add an Administrator-only reports navigation entry in `ContosoDashboard/Shared/NavMenu.razor`
- [ ] T059 [US6] Run the US6 tests and verify retained deleted-document reports and non-Administrator denial from `specs/001-document-upload-management/quickstart.md`

**Checkpoint**: User Story 6 independently provides durable, access-controlled audit reporting across the completed document lifecycle.

---

## Phase 9: Polish & Cross-Cutting Concerns

**Purpose**: Validate the integrated feature, harden operational behavior, and align developer guidance.

- [ ] T060 [P] Document .NET 10 document-storage configuration, Defender prerequisite, supported formats, and clean-database setup in `README.md`
- [ ] T061 [P] Add accessible upload progress, validation summaries, modal focus handling, and responsive document table styles in `ContosoDashboard/wwwroot/css/site.css`
- [ ] T062 Add structured non-sensitive logging for scan, compensation, authorization denial, storage inconsistency, and report failures across `ContosoDashboard/Services/DocumentService.cs`, `ContosoDashboard/Services/FileStorageService.cs`, and `ContosoDashboard/Services/MalwareScanService.cs`
- [ ] T063 Verify generated SQL query plans and tune document/share/tag/activity indexes for 500-document list, search, and report targets in `ContosoDashboard/Data/ApplicationDbContext.cs`
- [ ] T064 Run `dotnet build` and `dotnet test`, eliminate new warnings, and record any unrelated pre-existing warnings in `specs/001-document-upload-management/quickstart.md`
- [ ] T065 Execute all nine quickstart scenarios, including real local Defender availability, the four README security checks, cleanup verification, and performance measurements in `specs/001-document-upload-management/quickstart.md`

---

## Dependencies & Execution Order

### Phase Dependencies

- **Phase 1 (Setup)**: Starts immediately.
- **Phase 2 (Foundational)**: Depends on Phase 1 and blocks every user story.
- **Phase 3 (US1)**: Depends only on Phase 2 and is the MVP.
- **Phase 4 (US2)**: Depends on Phase 2 plus seeded/live document metadata; its implementation can proceed with fixtures while US1 is in progress, but integrated validation follows US1.
- **Phase 5 (US3)**: Depends on Phase 2 plus live documents; integrated validation follows US1.
- **Phase 6 (US4)**: Depends on Phase 2 plus live documents; project-upload notification integration follows US1.
- **Phase 7 (US5)**: Depends on Phase 2 plus live documents; integrated task-upload/dashboard validation follows US1.
- **Phase 8 (US6)**: Depends on Phase 2; report aggregation can use fixtures, while end-to-end lifecycle validation follows US1, US3, and US4.
- **Phase 9 (Polish)**: Depends on all stories selected for release.

### User Story Completion Order

```text
Setup → Foundation → US1 (MVP)
                    ├── US2 Browse/Search
                    ├── US3 Lifecycle/Content
                    ├── US4 Sharing/Notifications
                    ├── US5 Task/Dashboard
                    └── US6 Audit/Reports
```

US2–US6 are independently testable with their own fixtures after Foundation. For an integrated product increment, deliver in priority order: US1 → US2 → US3 → US4 → US5 → US6.

### Within Each User Story

1. Write the story's tests and confirm they fail for the expected missing behavior.
2. Implement service behavior and authorization before exposing UI/endpoints.
3. Add UI/controller integration after service tests pass.
4. Run the focused story test set and its quickstart scenario.
5. Stop at the checkpoint before expanding scope.

---

## Parallel Opportunities

### User Story 1

```text
Parallel: T018 validation tests | T019 scanner tests | T020 upload integration tests
Then: T021 validation → T022 upload service → T023 upload page
Parallel after T023: T024 navigation | T025 focused validation
```

### User Story 2

```text
Parallel: T026 authorization tests | T027 search/performance tests
Then: T028 queries
Parallel after T028: T029 documents page | T030 project documents integration
Then: T031 focused validation
```

### User Story 3

```text
Parallel: T032 endpoint tests | T033 lifecycle tests
Then: T034 lifecycle service → T035 content controller
Then: T036 page actions → T037 focused validation
```

### User Story 4

```text
Parallel: T038 sharing tests | T039 notification tests
Then: T040 sharing service
Parallel: T041 notification model → T042 notification service
Parallel after services: T043 share controls | T044 Shared with Me page
Then: T045 navigation → T046 focused validation
```

### User Story 5

```text
Parallel: T047 task integration tests | T048 dashboard tests
Parallel after tests: T049 task service | T051 dashboard service
Then: T050 task UI | T052 dashboard UI
Then: T053 focused validation
```

### User Story 6

```text
Parallel: T054 activity tests | T055 reporting tests
Then: T056 activity/report service → T057 reports page → T058 navigation
Then: T059 focused validation
```

---

## Implementation Strategy

### MVP First

1. Complete Setup (T001–T004).
2. Complete Foundation (T005–T017).
3. Complete User Story 1 (T018–T025).
4. Stop and validate secure upload independently.
5. Demo the MVP: authenticated personal/project upload with validation, Defender scanning, metadata, progress, and no-orphan guarantees.

### Incremental Delivery

1. **MVP**: Upload and metadata (US1).
2. **Discovery**: Browse/filter/search (US2).
3. **Lifecycle**: Download/preview/edit/replace/delete (US3).
4. **Collaboration**: Sharing and notifications (US4).
5. **Workflow integration**: Tasks and dashboard (US5).
6. **Governance**: Immutable audit and Administrator reports (US6).
7. Complete cross-cutting polish and full regression validation.

### Parallel Team Strategy

After Foundation, separate developers can implement US2–US6 against test fixtures while one developer completes US1. Shared-file coordination is required for `DocumentService.cs`, `NavMenu.razor`, and `ApplicationDbContext.cs`; serialize tasks touching those files to avoid conflicting edits.

## Notes

- `[P]` means different files and no dependency on an unfinished task in the same phase.
- Story labels map directly to priorities and acceptance scenarios in `spec.md`.
- Storage keys and physical paths never cross the service/controller boundary.
- All public document operations repeat authorization in the service layer.
- Commit after each task or coherent task group; do not combine unrelated refactors.
