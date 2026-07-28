# UI Contracts: Document Management

All document pages are authenticated Blazor Server routes and use the existing layout, Bootstrap 5.3 controls, notification patterns, and claims identity. UI checks improve usability but never replace service authorization.

## `/documents` — My Documents and Search

### Inputs

- View tab: `My Documents`, `Project Documents`, `Shared with Me`.
- Search text: title, description, tag, uploader name, or project name.
- Filters: category, project, inclusive UTC/local-converted date range.
- Sort: title, upload date, category, file size; ascending/descending.

### Outputs and states

- Table columns: title, category, upload date, formatted file size, associated project, uploader where relevant, actions.
- Result set contains only authorized documents; default order is newest upload first.
- Loading, empty, results, and error states occupy stable table space.
- Actions shown according to capability: preview/download, edit metadata, replace, delete, share.
- Delete requires explicit confirmation naming the document and stating that deletion is permanent.
- Search/filter changes complete within the SC-007/SC-008 two-second target for 500 documents.

## `/documents/upload` — Batch Upload

### Selection and metadata

- `InputFile` accepts multiple files and advertises the supported extension allowlist.
- Each selected file shows original name, size, independently editable title defaulted from file name, and validation status.
- Shared batch fields: category (required), description, project, and tags.
- Project options include only projects the current user may upload to.
- Submit remains disabled while required metadata is invalid or an upload is active.

### Processing and result behavior

- Files process sequentially with per-file progress/status: queued, copying, validating, scanning, saving, succeeded, failed.
- One file failure does not roll back successful siblings; final summary reports each result.
- Unsupported, oversized, signature-mismatched, infected, unscannable, or timed-out files show a clear non-sensitive error.
- Successful files clear their browser-file references; the input uses a changed `@key` to reset after the batch.
- No client-visible message includes a storage path, scanner command, or exception trace.

## `/documents/shared` — Shared with Me

- Lists direct user shares and department shares matching the current Department claim.
- Removing a user from a department immediately changes access on the next server query/circuit refresh.
- Recipients can view/download/preview but cannot edit, replace, delete, or re-share unless another authorization path grants that capability.

## `/documents/reports` — Administrator Reports

- Route and page require the Administrator policy; service repeats the role check.
- Reports: most uploaded content types, most active uploaders, and document access patterns over a selected date range.
- Results include retained activities for hard-deleted documents using title/type/uploader snapshots.
- Non-Administrators receive access denied and no report data.

## Project Details Integration

- Project detail shows a Documents section for authorized project members.
- Project Managers can invoke upload with the project preselected.
- All project members can view/download project documents.
- New project uploads generate in-app notifications for project members except the actor.

## Task Integration

- Task detail shows attached documents only when the user is authorized for both the task and document.
- Attach existing document action searches only documents the user can access and attach.
- Upload from task preselects and locks the task's project association.
- Duplicate document/task attachment is prevented with a clear message.

## Dashboard Integration

- Existing dashboard adds a stable Recent Documents section containing the current user's five most recent uploads.
- Existing summary data adds the count of documents uploaded by the current user.
- An empty recent list shows a compact empty state without changing surrounding dashboard dimensions.

## Notifications

- Direct share: notify the recipient once.
- Department share: notify each current department member once, excluding the actor.
- Project upload: notify each project member once, excluding the actor.
- Notification links resolve by `DocumentId`; if the document was deleted, the destination displays a not-found/unavailable state without leaking prior metadata.
