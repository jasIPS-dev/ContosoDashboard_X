using Microsoft.Extensions.Options;

namespace ContosoDashboard.Services;

public sealed class DocumentStorageOptions
{
    public const string SectionName = "DocumentStorage";

    public string RootPath { get; set; } = "AppData/uploads";
    public string StagingPath { get; set; } = "AppData/upload-staging";
    public string DeletionStagingPath { get; set; } = "AppData/deletion-staging";
    public long MaximumFileSizeBytes { get; set; } = 25 * 1024 * 1024;
}

public sealed record StagedUpload(string Token, string FullPath);
public sealed record StagedDeletion(string OriginalStorageKey, string FullPath);

public interface IFileStorageService
{
    Task<StagedUpload> StageAsync(Stream content, CancellationToken cancellationToken = default);
    Task<string> PromoteAsync(StagedUpload stagedUpload, int userId, int? projectId, string extension, CancellationToken cancellationToken = default);
    Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default);
    Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default);
    Task<StagedDeletion?> MoveForDeletionAsync(string storageKey, CancellationToken cancellationToken = default);
    Task RestoreAsync(StagedDeletion stagedDeletion, CancellationToken cancellationToken = default);
    Task CleanupAsync(StagedUpload stagedUpload);
    Task CleanupAsync(StagedDeletion stagedDeletion);
}

public sealed class FileStorageService : IFileStorageService
{
    private readonly string _rootPath;
    private readonly string _stagingPath;
    private readonly string _deletionStagingPath;
    private readonly long _maximumFileSizeBytes;

    public FileStorageService(IOptions<DocumentStorageOptions> options, IHostEnvironment environment)
    {
        var settings = options.Value;
        _rootPath = ResolveConfiguredPath(environment.ContentRootPath, settings.RootPath);
        _stagingPath = ResolveConfiguredPath(environment.ContentRootPath, settings.StagingPath);
        _deletionStagingPath = ResolveConfiguredPath(environment.ContentRootPath, settings.DeletionStagingPath);
        _maximumFileSizeBytes = settings.MaximumFileSizeBytes;

        if (_maximumFileSizeBytes <= 0)
        {
            throw new InvalidOperationException("DocumentStorage:MaximumFileSizeBytes must be positive.");
        }

        Directory.CreateDirectory(_rootPath);
        Directory.CreateDirectory(_stagingPath);
        Directory.CreateDirectory(_deletionStagingPath);
    }

    public async Task<StagedUpload> StageAsync(Stream content, CancellationToken cancellationToken = default)
    {
        var token = $"{Guid.NewGuid():N}.upload";
        var fullPath = Path.Combine(_stagingPath, token);

        try
        {
            await using var destination = new FileStream(
                fullPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            var buffer = new byte[81920];
            long totalBytes = 0;
            int bytesRead;
            while ((bytesRead = await content.ReadAsync(buffer, cancellationToken)) > 0)
            {
                totalBytes += bytesRead;
                if (totalBytes > _maximumFileSizeBytes)
                {
                    throw new InvalidDataException("The file exceeds the configured maximum size.");
                }

                await destination.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
            }

            await destination.FlushAsync(cancellationToken);
            return new StagedUpload(token, fullPath);
        }
        catch
        {
            DeleteIfExists(fullPath);
            throw;
        }
    }

    public Task<string> PromoteAsync(
        StagedUpload stagedUpload,
        int userId,
        int? projectId,
        string extension,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (userId <= 0 || !IsSafeExtension(extension))
        {
            throw new ArgumentException("Invalid permanent storage parameters.");
        }

        var scope = projectId is > 0 ? projectId.Value.ToString() : "personal";
        var storageKey = $"{userId}/{scope}/{Guid.NewGuid():N}{extension.ToLowerInvariant()}";
        var destinationPath = ResolveStorageKey(storageKey);
        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
        File.Move(stagedUpload.FullPath, destinationPath);
        return Task.FromResult(storageKey);
    }

    public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var fullPath = ResolveStorageKey(storageKey);
        Stream? stream = File.Exists(fullPath)
            ? new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan)
            : null;
        return Task.FromResult(stream);
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DeleteIfExists(ResolveStorageKey(storageKey));
        return Task.CompletedTask;
    }

    public Task<StagedDeletion?> MoveForDeletionAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sourcePath = ResolveStorageKey(storageKey);
        if (!File.Exists(sourcePath))
        {
            return Task.FromResult<StagedDeletion?>(null);
        }

        var stagedPath = Path.Combine(_deletionStagingPath, $"{Guid.NewGuid():N}.delete");
        File.Move(sourcePath, stagedPath);
        return Task.FromResult<StagedDeletion?>(new(storageKey, stagedPath));
    }

    public Task RestoreAsync(StagedDeletion stagedDeletion, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var destinationPath = ResolveStorageKey(stagedDeletion.OriginalStorageKey);
        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
        File.Move(stagedDeletion.FullPath, destinationPath);
        return Task.CompletedTask;
    }

    public Task CleanupAsync(StagedUpload stagedUpload)
    {
        DeleteIfExists(stagedUpload.FullPath);
        return Task.CompletedTask;
    }

    public Task CleanupAsync(StagedDeletion stagedDeletion)
    {
        DeleteIfExists(stagedDeletion.FullPath);
        return Task.CompletedTask;
    }

    private string ResolveStorageKey(string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey) || Path.IsPathRooted(storageKey))
        {
            throw new ArgumentException("A relative storage key is required.", nameof(storageKey));
        }

        var candidate = Path.GetFullPath(Path.Combine(
            _rootPath,
            storageKey.Replace('/', Path.DirectorySeparatorChar)));
        EnsureContained(_rootPath, candidate);
        return candidate;
    }

    private static string ResolveConfiguredPath(string contentRootPath, string configuredPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            throw new InvalidOperationException("Document storage paths must be configured.");
        }

        var fullPath = Path.GetFullPath(Path.Combine(contentRootPath, configuredPath));
        EnsureContained(contentRootPath, fullPath);
        return fullPath;
    }

    private static void EnsureContained(string rootPath, string candidatePath)
    {
        var normalizedRoot = Path.GetFullPath(rootPath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!candidatePath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The configured document path escapes its trusted root.");
        }
    }

    private static bool IsSafeExtension(string extension) =>
        extension.Length is >= 2 and <= 10 &&
        extension[0] == '.' &&
        extension[1..].All(char.IsAsciiLetterOrDigit);

    private static void DeleteIfExists(string fullPath)
    {
        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
        }
    }
}