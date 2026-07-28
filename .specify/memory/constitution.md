<!--
Sync Impact Report
==================
Version change: [template, unversioned] → 1.0.0 (initial ratification)
Modified principles: n/a — initial adoption; all template placeholders replaced
Added sections:
  - Core Principles (I–V)
  - Technology & Platform Constraints
  - Development Workflow & Quality Gates
  - Governance
Removed sections: none (template placeholder slots consumed)
Templates requiring updates:
  - ✅ .specify/templates/plan-template.md — "Constitution Check" gate derives gates from this
       file at plan time; generic wording remains valid. No edits required.
  - ✅ .specify/templates/spec-template.md — mandatory sections unaffected by this constitution.
       No edits required.
  - ✅ .specify/templates/tasks-template.md — "Tests are OPTIONAL" stance is compatible with
       Principle I and the Quality Gates (documented manual verification scenarios permitted).
       No edits required.
  - ✅ .github/prompts/speckit.*.prompt.md and .github/agents/speckit.*.agent.md — no outdated
       agent-specific references found.
  - ✅ README.md — stack references updated from .NET 8 to .NET 10 to match Technology &
       Platform Constraints.
Follow-up TODOs: none
-->

# ContosoDashboard Constitution

## Core Principles

### I. Security-First, Defense in Depth (NON-NEGOTIABLE)

Every layer MUST independently enforce security; the UI layer is never trusted.

- All protected pages MUST require authentication (`[Authorize]` attribute or equivalent
  middleware enforcement) with redirect to `/login` for anonymous users.
- Services MUST perform their own authorization checks on every data operation. Entity access
  by ID MUST verify the current user's permission (IDOR protection); queries MUST filter to
  the authenticated user's authorized scope (user isolation).
- Role-based access control (Administrator, Project Manager, Team Lead, Employee) MUST be
  enforced at both page and service level.
- Input MUST be validated at system boundaries. User-supplied file names MUST never be used
  directly in file paths; stored files use GUID-based names outside `wwwroot` and are served
  only through authorized endpoints.
- Existing security headers (CSP, X-Frame-Options, etc.) and cookie security settings MUST be
  preserved.

Rationale: this training application exists to teach secure patterns; any security regression
defeats its core purpose.

### II. Offline-First with Cloud Migration Path

The application MUST run fully offline with no external service dependencies.

- No runtime calls to cloud services, external APIs, or paid dependencies. Training MUST work
  without an Azure subscription or network access.
- Every infrastructure concern (database, file storage, identity) MUST sit behind an interface
  abstraction registered via dependency injection (e.g., `IFileStorageService` with a local
  implementation now and an Azure implementation later).
- Business logic MUST NOT change when an infrastructure implementation is swapped; migration to
  Azure is achieved via configuration and DI registration only.

Rationale: offline operation maximizes training availability while teaching industry-standard
abstraction and DI patterns.

### III. Layered Architecture & Separation of Concerns

Code MUST respect the established layering: Models → Data → Services → Pages.

- Business rules live in the `Services` layer. Blazor pages and components MUST NOT contain
  business logic or access `ApplicationDbContext` directly.
- Every service MUST expose an interface and be registered through dependency injection.
- EF Core data access is confined to `Data` and `Services`; entities live in `Models`.
- Authentication endpoints remain Razor Pages (proper HTTP request handling); interactive UI
  remains Blazor Server components.

Rationale: consistent layering keeps the codebase teachable and mirrors production-grade
separation of concerns.

### IV. Spec-Driven Development Workflow

All feature work MUST follow the GitHub Spec Kit workflow.

- Features flow through `/speckit.specify` → `/speckit.plan` → `/speckit.tasks` →
  `/speckit.implement`, with `/speckit.clarify` and `/speckit.analyze` used when ambiguity or
  inconsistency exists.
- No implementation begins before a spec and plan exist under `specs/<###-feature>/`.
- Every plan MUST pass the Constitution Check gate before Phase 0 research and re-pass it after
  Phase 1 design; violations MUST be justified in Complexity Tracking or removed.

Rationale: this repository teaches Spec-Driven Development; the process is part of the product.

### V. Simplicity for Training Clarity

Prefer the simplest implementation that correctly demonstrates the practice being taught.

- YAGNI applies: no speculative features, configuration, or premature optimization.
- Known limitations are documented (README) rather than over-engineered away; mock
  authentication remains in scope and MUST NOT be replaced with a real identity provider.
- Deviations that add complexity MUST be justified in the plan's Complexity Tracking table.

Rationale: learners must be able to read, run, and reason about the code without production
noise.

## Technology & Platform Constraints

- **Framework**: .NET 10 (`net10.0`), ASP.NET Core with Blazor Server; nullable reference
  types and implicit usings remain enabled.
- **Data**: Entity Framework Core with SQL Server LocalDB; automatic database creation and
  seed data on first run MUST keep working (mock users, projects, tasks, announcements).
- **Authentication**: cookie-based mock authentication (8-hour sliding expiration) with
  claims-based identity; no external identity providers in the training scope.
- **UI**: Bootstrap 5.3 with Bootstrap Icons.
- **File storage** (when applicable): local filesystem outside `wwwroot` (e.g.,
  `AppData/uploads`), path pattern `{userId}/{projectId|personal}/{guid}.{ext}`; generate the
  unique path before database insertion and save the file to disk before saving metadata.
- **Dependencies**: new NuGet packages MUST have no known security advisories at the time of
  addition and MUST NOT require network access at runtime.

## Development Workflow & Quality Gates

- `dotnet build` MUST succeed with zero errors before any change is considered complete; new
  warnings SHOULD NOT be introduced.
- Changes touching authentication, authorization, or data access MUST re-verify the four
  documented security scenarios (authentication required, user isolation, IDOR protection,
  role-based features) from the README.
- Security-relevant behavior in new features MUST include verification scenarios: automated
  tests where practical, otherwise documented manual test scenarios following the README
  pattern. Other automated tests are included when the feature specification requests them.
- Seed data and the mock login flow MUST remain functional after every change.
- Spec Kit artifacts (spec.md, plan.md, tasks.md) MUST stay consistent with implemented work;
  use `/speckit.analyze` to detect drift.

## Governance

This constitution supersedes all other development practices in this repository. Where the
README and this document conflict, this document wins and the README MUST be updated.

- **Amendments**: proposed via pull request that states the change, rationale, and version
  bump; the Sync Impact Report comment at the top of this file MUST be refreshed, and
  dependent artifacts (`.specify/templates/*.md`, `.github/prompts/speckit.*.prompt.md`,
  `.github/agents/speckit.*.agent.md`, README.md) MUST be re-checked for alignment.
- **Versioning policy** (semantic): MAJOR for backward-incompatible principle removals or
  redefinitions; MINOR for new principles/sections or materially expanded guidance; PATCH for
  clarifications and non-semantic refinements.
- **Compliance review**: every plan runs the Constitution Check gate; every review verifies
  principle compliance; complexity MUST be justified in Complexity Tracking. README.md serves
  as the runtime developer guidance document.

**Version**: 1.0.0 | **Ratified**: 2026-07-28 | **Last Amended**: 2026-07-28
