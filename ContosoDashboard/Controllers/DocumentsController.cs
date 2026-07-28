using ContosoDashboard.Models;
using ContosoDashboard.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace ContosoDashboard.Controllers;

/// <summary>
/// Authenticated binary content delivery for documents. Authorization, activity logging, and
/// storage resolution are owned by <see cref="IDocumentService"/>; storage keys and physical
/// paths are never accepted from or returned to clients.
/// </summary>
[ApiController]
[Authorize]
[Route("api/documents")]
public sealed class DocumentsController : ControllerBase
{
    private readonly IDocumentService _documentService;
    private readonly ILogger<DocumentsController> _logger;

    public DocumentsController(IDocumentService documentService, ILogger<DocumentsController> logger)
    {
        _documentService = documentService;
        _logger = logger;
    }

    [HttpGet("{documentId}/download")]
    public Task<IActionResult> DownloadAsync(int documentId, CancellationToken cancellationToken) =>
        GetContentAsync(documentId, DocumentContentMode.Download, cancellationToken);

    [HttpGet("{documentId}/preview")]
    public Task<IActionResult> PreviewAsync(int documentId, CancellationToken cancellationToken) =>
        GetContentAsync(documentId, DocumentContentMode.Preview, cancellationToken);

    private async Task<IActionResult> GetContentAsync(
        int documentId,
        DocumentContentMode mode,
        CancellationToken cancellationToken)
    {
        if (documentId <= 0)
        {
            return BadRequest();
        }

        // A missing or invalid NameIdentifier claim is treated as unauthenticated.
        if (CurrentUserContext.Parse(User) is null)
        {
            return Challenge();
        }

        DocumentContentResult result;
        try
        {
            result = await _documentService.GetContentAsync(documentId, mode, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Document content request failed for document {DocumentId}.", documentId);
            return StatusCode(StatusCodes.Status500InternalServerError);
        }

        switch (result.Status)
        {
            case DocumentContentStatus.UnsupportedPreviewType:
                return StatusCode(StatusCodes.Status415UnsupportedMediaType);
            case DocumentContentStatus.NotFound:
                // Missing and unauthorized documents are deliberately indistinguishable.
                return NotFound();
        }

        Response.Headers.CacheControl = "private, no-store";

        var disposition = new ContentDispositionHeaderValue(
            mode == DocumentContentMode.Download ? "attachment" : "inline");
        disposition.SetHttpFileName(result.FileName);
        Response.Headers.ContentDisposition = disposition.ToString();

        return File(result.Content!, result.ContentType!);
    }
}
