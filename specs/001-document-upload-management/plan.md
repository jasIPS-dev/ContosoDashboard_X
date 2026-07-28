# Implementation Plan: Document Upload and Management

**Branch**: `001-document-upload-management` | **Date**: 2026-07-28 | **Spec**: [spec.md](spec.md)
**Input**: Feature specification from `/specs/001-document-upload-management/spec.md`

## Summary

Add secure, offline document management to the existing ContosoDashboard Blazor Server application: bounded multi-file upload with metadata, local Defender scanning, GUID-based storage outside `wwwroot`, permission-filtered browse/search, authorized download and preview, sharing and notifications, task/dashboard integration, and immutable audit reporting. The design extends the existing Models → Data → Services → Pages layering, introduces storage and malware-scanning interfaces through dependency injection, and exposes only authenticated controller endpoints for binary content.

## Technical Context

**Language/Version**: C# 14 on .NET 10 (`net10.0`)  
**Primary Dependencies**: ASP.NET Core 10 Blazor Server/Razor Pages/MVC, Entity Framework Core 10 SQL Server provider, Bootstrap 5.3, local Windows Defender `MpCmdRun.exe`  
**Storage**: SQL Server LocalDB for metadata; local filesystem under configurable `AppData/uploads` and `AppData/upload-staging` directories outside `wwwroot`  
**Testing**: xUnit on .NET 10; focused service/unit tests with fakes and temporary directories; SQL Server LocalDB integration tests for EF authorization/search behavior; ASP.NET Core integration tests for authenticated content endpoints  
**Target Platform**: Windows desktop training environment with .NET 10, SQL Server LocalDB, and Windows Defender installed  
**Project Type**: Single ASP.NET Core web application plus one test project  
**Performance Goals**: Upload files up to 25 MB within 30 seconds on a typical local/training network; list and authorized search responses under 2 seconds for 500 documents; PDF/image preview response begins within 3 seconds  
**Constraints**: Fully offline; fail-closed local malware scan before permanent storage; 25 MB hard limit per file; supported extension/MIME/signature allowlist; user-isolated and role-aware queries; GUID storage names outside `wwwroot`; integer `DocumentId`; text category values; hard-delete live document/file while retaining audit records indefinitely; no major architecture rewrite  
**Scale/Scope**: Four existing roles, department and project sharing scopes, up to 500 documents in list/search validation, six user journeys spanning upload through administrator reporting

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-checked after Phase 1 design.*

### Pre-Research Gate

| Gate | Status | Evidence |
|------|--------|----------|
| Security-first, defense in depth | PASS | Protected pages and content endpoints require authentication; `IDocumentService` applies operation-specific authorization and filters queries before materialization; files remain outside `wwwroot`. |
| Offline-first, cloud migration path | PASS | Local filesystem and Windows Defender have no cloud dependency; `IFileStorageService` and `IMalwareScanService` are DI abstractions. |
| Layered architecture | PASS | Entities remain in `Models`, EF configuration in `Data`, business/security rules in `Services`, UI in `Pages`, and binary HTTP delivery in `Controllers`. |
| Spec-driven workflow | PASS | Specification and clarification are complete; this plan creates Phase 0/1 artifacts before task generation or implementation. |
| Simplicity for training clarity | PASS | Uses built-in Blazor/ASP.NET Core/EF capabilities and local OS scanning; no queue, external search engine, cloud SDK, or resumable-upload framework. |
| Platform constraints | PASS | Targets .NET 10, EF Core SQL Server LocalDB, existing mock claims/cookies, Bootstrap 5.3, and required local path pattern. |
| Quality gates | PASS | Plan includes executable build/tests and explicit authentication, user-isolation, IDOR, role, upload compensation, scan-failure, and audit-retention scenarios. |

### Post-Design Re-check

| Gate | Status | Design confirmation |
|------|--------|---------------------|
| Security-first, defense in depth | PASS | Data model and contracts make authorization inputs explicit; download/preview never expose storage paths; audit records preserve security events. |
| Offline-first, cloud migration path | PASS | Storage and scanner contracts isolate infrastructure; relative storage keys remain portable to future blob names. |
| Layered architecture | PASS | Contracts preserve service ownership of authorization and orchestration; controllers only translate authorized streams to HTTP responses. |
| Spec-driven workflow | PASS | `research.md`, `data-model.md`, `contracts/`, and `quickstart.md` trace directly to FR-001–FR-028 and SC-001–SC-010. |
| Simplicity for training clarity | PASS | Normalized entities are limited to relationships required by search, sharing, tasks, and immutable audit; no speculative versioning or soft-delete model. |
| Platform and quality constraints | PASS | Validation guide covers .NET 10 build, LocalDB, Defender availability, security scenarios, performance limits, and cleanup behavior. |

No constitution violations require justification.

## Project Structure

### Documentation (this feature)

```text
specs/001-document-upload-management/
├── plan.md
├── research.md
├── data-model.md
├── quickstart.md
├── contracts/
│   ├── document-http-api.md
│   └── ui-contracts.md
└── tasks.md                 # Created later by /speckit.tasks
```

### Source Code (repository root)

```text
ContosoDashboard/
├── Controllers/
│   └── DocumentsController.cs
├── Data/
│   └── ApplicationDbContext.cs
├── Models/
│   ├── Document.cs
│   ├── DocumentActivity.cs
│   ├── DocumentShare.cs
│   ├── DocumentTag.cs
│   └── DocumentTask.cs
├── Pages/
│   ├── Documents.razor
│   ├── DocumentUpload.razor
│   ├── SharedDocuments.razor
│   ├── DocumentReports.razor
│   ├── Index.razor
│   ├── ProjectDetails.razor
│   └── Tasks.razor
├── Services/
│   ├── DocumentService.cs
│   ├── FileStorageService.cs
│   ├── MalwareScanService.cs
│   ├── DashboardService.cs
│   ├── NotificationService.cs
│   └── TaskService.cs
├── Shared/
│   └── NavMenu.razor
├── AppData/                 # Runtime-created; ignored by git
├── Program.cs
├── appsettings.json
└── ContosoDashboard.csproj

ContosoDashboard.Tests/
├── Unit/
│   └── Services/
├── Integration/
│   ├── Authorization/
│   ├── Controllers/
│   └── Services/
└── ContosoDashboard.Tests.csproj
```

**Structure Decision**: Extend the existing single ASP.NET Core project in place so Models, Data, Services, and Pages retain their established ownership. Add one test project because security-relevant authorization, filesystem compensation, scan failure, and retained-audit behavior are practical to automate and are constitution quality gates.

## Design Notes

- Stage each file under `AppData/upload-staging`, validate extension/MIME/signature, await Defender scan, then promote it to `AppData/uploads/{userId}/{projectId|personal}/{guid}.{ext}`. Persist metadata only after promotion; delete the promoted file if database persistence fails.
- Process a selected batch sequentially. Each `IBrowserFile` is copied immediately to a bounded `MemoryStream`, then the browser-file reference is released before service orchestration; this follows the stakeholder-required Blazor lifetime pattern while limiting peak memory to one 25 MB file plus processing overhead.
- Authorized binary delivery uses `[Authorize]` MVC controller actions. The controller obtains the authenticated user ID from claims, delegates authorization and activity logging to `IDocumentService`, and streams content with safe headers; storage paths are never accepted from or returned to clients.
- `DocumentActivity.DocumentId` is a scalar historical identifier rather than an enforced foreign key to `Document`, allowing live metadata to be hard-deleted while immutable activity snapshots remain.
- Search remains a single EF query with `AsNoTracking`, authorization predicates (owner, project membership/manager, direct share, department share, Administrator, Team Lead metadata scope as applicable), bounded results, and indexes. No external search infrastructure is justified for 500 documents.

## Complexity Tracking

No constitution violations or exceptional complexity are introduced.
