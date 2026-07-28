# Quickstart Validation: Document Upload and Management

This guide defines runnable validation scenarios for the implemented feature. It does not replace implementation tasks or source-level test coverage.

## Prerequisites

- Windows with .NET 10 SDK.
- SQL Server LocalDB.
- Microsoft Defender Antivirus enabled with `MpCmdRun.exe` available locally.
- Repository checked out on feature branch `001-document-upload-management`.
- No production or valuable data in the configured training database.

From repository root, verify tools:

```powershell
& "C:\Program Files\dotnet\dotnet.exe" --info
sqllocaldb info mssqllocaldb
Get-MpComputerStatus | Select-Object AntivirusEnabled, RealTimeProtectionEnabled
```

Expected: .NET 10 SDK is listed, LocalDB exists, and Defender antivirus is enabled.

## Configuration

Confirm development configuration points document storage outside `wwwroot`, for example:

```json
{
  "DocumentStorage": {
    "RootPath": "AppData/uploads",
    "StagingPath": "AppData/upload-staging",
    "DeletionStagingPath": "AppData/deletion-staging",
    "MaximumFileSizeBytes": 26214400
  }
}
```

All paths are resolved under a trusted application content root; clients never provide them. Runtime storage directories must be excluded from git.

## Build and Automated Tests

From repository root:

```powershell
& "C:\Program Files\dotnet\dotnet.exe" restore
& "C:\Program Files\dotnet\dotnet.exe" build
& "C:\Program Files\dotnet\dotnet.exe" test
```

Expected:
- Restore and build finish with zero errors and no new warnings.
- Tests cover upload compensation, validation/signature mismatch, Defender result mapping, permission-filtered queries, IDOR responses, delete/audit retention, and report authorization.

## Database Setup

For a clean training database only:

```powershell
& "C:\Program Files\dotnet\dotnet.exe" ef database drop --force --project ContosoDashboard/ContosoDashboard.csproj
& "C:\Program Files\dotnet\dotnet.exe" run --project ContosoDashboard/ContosoDashboard.csproj
```

Expected: the database is recreated and existing mock users, projects, tasks, announcements, and login flow still work.

Use the URL printed by `dotnet run`. Login users are listed in the repository README.

## Scenario 1: Secure Single and Batch Upload

1. Login as Ni Kang (`Employee`).
2. Open Documents → Upload.
3. Select a valid PDF and PNG under 25 MB.
4. Verify titles default from each file name and can be edited independently.
5. Set one category/project/description/tag set for the batch and upload.
6. Observe per-file progress through validation and scan.

Expected:
- Both successful files appear in My Documents with correct metadata.
- Files exist only under GUID-based relative paths below `AppData/uploads/4/...`; original names are not path segments.
- No files remain under staging.
- Upload activities exist once per successful document.
- Project association is rejected for projects where the user is not a member/manager.

Repeat with one valid and one unsupported/oversized/signature-mismatched file. Expected: valid item succeeds, invalid item fails clearly, and no record/file exists for the failed item.

## Scenario 2: Defender Fail-Closed Behavior

1. Run the scanner integration test/fake scenarios for clean, threat, timeout, unavailable executable, and non-zero inconclusive exits.
2. For an environment-approved manual antivirus test, use the organization's sanctioned harmless test artifact/procedure; do not use real malware.

Expected:
- Only a clean verdict permits promotion and metadata creation.
- Threat, timeout, cancellation, unavailable scanner, and scanner error reject the upload.
- Rejected content leaves no staging file, permanent file, or document record.
- User messages do not expose command lines or filesystem paths.

## Scenario 3: Authentication, Isolation, and IDOR

1. In a signed-out/incognito browser, request `/documents` and a known `/api/documents/{id}/download` URL.
2. Login as Ni Kang and record a personal document ID.
3. Login as Floris Kregel (`TeamLead`, same department) and verify read/download plus metadata edit, but no replace/delete unless another rule grants it.
4. Test with a user outside all owner/project/share/department paths (seed one if needed).
5. Manually change `documentId` in download and preview URLs.

Expected:
- Anonymous page access redirects to login; content endpoint challenges.
- Authorized Team Lead behavior matches the matrix in [data-model.md](data-model.md).
- Unauthorized/missing IDs both return `404`, reveal no metadata/path, and do not create download activity.
- Search and lists never include unauthorized documents.

## Scenario 4: Project and Role Authorization

1. As Ni Kang, upload to the seeded project where they are a member.
2. Verify Floris (project member) can view/download it.
3. Verify Camille (`ProjectManager`) can edit, replace, and delete documents in the managed project.
4. Verify a project upload notifies project members except the uploader.
5. Verify Administrator can access all documents and reports.

Expected: role/project permissions match the authorization matrix; page controls and service outcomes agree.

## Scenario 5: Sharing

1. As an owner, share a personal document directly with Camille.
2. Verify Camille receives one notification and sees it in Shared with Me.
3. Share another document with Engineering.
4. Verify current Engineering users receive one notification each (except actor) and gain access.
5. Change a test user's department and query again.

Expected:
- Access follows the current Department claim, not a copied recipient list.
- Recipients can read/download/preview but cannot mutate or re-share without another permission path.
- Duplicate share creation is rejected or remains idempotent.

## Scenario 6: Preview and Download

Request the endpoints defined in [contracts/document-http-api.md](contracts/document-http-api.md).

Expected:
- PDF/JPEG/PNG preview returns inline content with validated MIME type and private/no-store caching.
- Office/text preview returns `415`; download remains available.
- Download returns attachment disposition with safe original display name.
- Each successful endpoint access appends exactly one Download activity.

## Scenario 7: Task and Dashboard Integration

1. Open an authorized seeded task and upload/attach a document.
2. Verify task upload automatically uses the task's project.
3. Attempt duplicate attachment.
4. Return to dashboard after at least six uploads.

Expected:
- Task lists only authorized attachments; duplicate link is prevented.
- Recent Documents shows exactly the user's five newest uploads in order.
- Document summary count matches the user's live uploaded documents.

## Scenario 8: Hard Delete and Audit Retention

1. Record a document's ID, title, type, uploader, and activity count.
2. Delete it as owner or managed-project Project Manager and confirm.
3. Verify file, live document row, tags, shares, and task links are gone.
4. Open Administrator reports/history for the recorded ID.

Expected:
- Delete activity and all earlier activities remain indefinitely with ID/title/type/uploader snapshots.
- The deleted document is unavailable from lists/search/content endpoints.
- A forced database failure during deletion restores the staged file and preserves live metadata; successful deletion leaves no deletion-staging file.

## Scenario 9: Performance

Seed 500 mixed-access documents and representative tags/shares/projects, then execute each operation repeatedly after one warm-up:

- My Documents list.
- Project Documents list.
- Category/project/date filters and sorting.
- Search by title, description, tag, uploader, and project.
- PDF/image preview response start.
- 25 MB clean upload on the typical training network/machine.

Expected:
- Lists/search complete within 2 seconds.
- Preview begins within 3 seconds.
- Upload completes within 30 seconds.
- Every returned row is authorized for the requester.

## Final Regression

Re-run the README security scenarios:

1. Authentication required.
2. User isolation.
3. IDOR protection.
4. Role-based features.

Also confirm mock login, existing tasks/projects/notifications, database seed, CSP/security headers, and dashboard behavior remain functional.
