# HTTP Contract: Document Content

**Base path**: `/api/documents`  
**Authentication**: Existing ContosoDashboard cookie authentication is required for every endpoint.  
**Authorization owner**: `IDocumentService`; controller attributes alone are insufficient.

The UI uses Blazor service calls for metadata workflows. HTTP endpoints exist only where the browser needs a binary response. Storage keys and physical paths are never request or response fields.

## Common Security Behavior

- Missing/invalid authentication: redirect/challenge according to existing cookie configuration.
- Malformed or non-positive `documentId`: `400 Bad Request`.
- Missing document or unauthorized document: `404 Not Found` for both cases to avoid confirming identifier existence.
- Authorized request whose storage object is unexpectedly absent: `404 Not Found`, server-side error log, no path disclosure.
- Successful content access appends a `Download` activity exactly once.
- Responses include existing global security headers and `X-Content-Type-Options: nosniff`.

## Download Document

`GET /api/documents/{documentId}/download`

Returns an authorized document as a browser attachment.

### Path Parameters

| Name | Type | Rules |
|------|------|-------|
| `documentId` | integer | Required; greater than zero. |

### Success

**Status**: `200 OK`

**Headers**:
- `Content-Type`: persisted validated MIME type.
- `Content-Length`: persisted/verified file length when available.
- `Content-Disposition`: `attachment` with framework-encoded sanitized original filename.
- `Cache-Control`: `private, no-store`.

**Body**: Streamed document bytes.

### Failure Responses

| Status | Condition |
|-------|-----------|
| `400` | Invalid ID. |
| `401`/challenge | User is not authenticated. |
| `404` | Document missing, unauthorized, or storage content unavailable. |
| `500` | Unexpected open/stream failure; generic response only. |

## Preview Document

`GET /api/documents/{documentId}/preview`

Returns an authorized PDF, JPEG, or PNG for inline browser rendering.

### Success

**Status**: `200 OK`

**Headers**:
- `Content-Type`: one of `application/pdf`, `image/jpeg`, `image/png`.
- `Content-Disposition`: `inline` with encoded filename.
- `Cache-Control`: `private, no-store`.
- `Content-Security-Policy`: preserves the application's existing CSP.

**Body**: Streamed document bytes.

### Failure Responses

| Status | Condition |
|-------|-----------|
| `400` | Invalid ID. |
| `401`/challenge | User is not authenticated. |
| `404` | Document missing, unauthorized, or storage content unavailable. |
| `415 Unsupported Media Type` | Authorized document is not PDF/JPEG/PNG; UI must offer download instead. |
| `500` | Unexpected open/stream failure; generic response only. |

## Claims Contract

The controller requires these existing claims:

| Claim | Purpose |
|------|---------|
| `NameIdentifier` | Resolve requesting user ID. |
| `Role` | Administrator/Project Manager/Team Lead/Employee checks. |
| `Department` | Department-share and Team Lead scope checks. |

A missing or invalid `NameIdentifier` is treated as unauthenticated/unauthorized; query parameters cannot override claims.
