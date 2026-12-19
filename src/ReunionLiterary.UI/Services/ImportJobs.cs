using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Importer;
using ReunionLiterary.Importer.Legacy;

namespace ReunionLiterary.UI.Services;

/// <summary>Limits for importing from the app (W-07.8).</summary>
public sealed class ImportOptions
{
    /// <summary>The largest file the app accepts. TRWEdit3 files with years of history are tens of megabytes.</summary>
    public long MaxFileBytes { get; set; } = 512L * 1024 * 1024;

    /// <summary>
    /// SQLite has one writer, and an import writes everything in one transaction, so any other write would wait
    /// for it (and then fail). With this set, the UI doesn't try: it says changes are paused until the import ends.
    /// Set for every SQLite database; PostgreSQL writes don't block each other.
    /// </summary>
    public bool PauseWritesDuringImports { get; set; }
}

/// <summary>Where an import is.</summary>
public enum ImportState
{
    Running,
    Succeeded,
    Failed,
}

/// <summary>One import started from the dashboard. Its report names keys and legacy IDs, never content (W-07.7).</summary>
public sealed class ImportJob
{
    internal ImportJob(Guid userId, string fileName, string universeName)
    {
        UserId = userId;
        FileName = fileName;
        UniverseName = universeName;
    }

    public Guid Id { get; } = Guid.NewGuid();
    public Guid UserId { get; }
    public string FileName { get; }
    public string UniverseName { get; }

    /// <summary>Set once, by the job's thread, after <see cref="Report"/> or <see cref="Error"/>.</summary>
    public ImportState State
    {
        get => (ImportState)Volatile.Read(ref _state);
        internal set => Volatile.Write(ref _state, (int)value);
    }

    public ImportReport? Report { get; internal set; }

    /// <summary>What went wrong, for the user: the importer's message (file, password, version), never content.</summary>
    public string? Error { get; internal set; }

    private int _state;
}

/// <summary>
/// Runs <c>.trw3</c> imports in the background (W-07.8), so leaving the page doesn't stop one. Each runs
/// in its own service scope as the user who started it (A.11), on a private copy of the uploaded file,
/// which is deleted afterwards. The password is used once and never kept.
/// </summary>
public sealed class ImportJobs(IServiceScopeFactory scopes, ImportOptions options)
{
    /// <summary>The name every upload folder starts with, in the temp folder.</summary>
    public const string UploadFolderPrefix = "reunion-upload-";

    private readonly List<ImportJob> _jobs = [];
    private readonly Lock _lock = new();

    /// <summary>Raised on any thread when a job starts or finishes.</summary>
    public event Action? Changed;

    /// <summary>The user's jobs, newest first.</summary>
    public IReadOnlyList<ImportJob> For(Guid userId)
    {
        lock (_lock)
        {
            return [.. _jobs.Where(j => j.UserId == userId).Reverse()];
        }
    }

    /// <summary>
    /// Whether writes must wait: an import is running on a single-writer database (<see cref="ImportOptions.PauseWritesDuringImports"/>).
    /// </summary>
    public bool WritesPaused
    {
        get
        {
            if (!options.PauseWritesDuringImports)
            {
                return false;
            }

            lock (_lock)
            {
                return _jobs.Any(j => j.State == ImportState.Running);
            }
        }
    }

    /// <summary>Forgets a finished job.</summary>
    public void Dismiss(ImportJob job)
    {
        lock (_lock)
        {
            _jobs.Remove(job);
        }

        Changed?.Invoke();
    }

    /// <summary>
    /// Starts importing <paramref name="uploadedPath"/>, a file in an upload folder (<see cref="NewUploadFolder"/>)
    /// that this job now owns and deletes when done.
    /// </summary>
    /// <exception cref="ArgumentException">The file isn't in an upload folder, which the job would delete.</exception>
    /// <exception cref="Core.Access.UniverseAccessDeniedException">The user isn't a server administrator (importing is an admin feature, W-07).</exception>
    public ImportJob Start(ICurrentUser user, string uploadedPath, string fileName, string universeName, string? password)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(uploadedPath);
        if (!user.IsServerAdmin || user.AgentTokenId is not null)
        {
            // Refused before anything is started; the caller still owns (and deletes) the upload. An agent never has its user's
            // administrator rights (W-14.4).
            throw new Core.Access.UniverseAccessDeniedException("Only a server administrator can import a file.");
        }

        if (!IsUploadFolder(Path.GetDirectoryName(Path.GetFullPath(uploadedPath))))
        {
            throw new ArgumentException("Only a file in an upload folder can be imported here: the job deletes that folder.", nameof(uploadedPath));
        }

        var job = Track(user.UserId, fileName, universeName);
        _ = Task.Run(() => RunAsync(job, user, uploadedPath, password));
        return job;
    }

    /// <summary>Adds a running job to the list (tests use it to hold one open).</summary>
    internal ImportJob Track(Guid userId, string fileName, string universeName)
    {
        var job = new ImportJob(userId, fileName, universeName);
        lock (_lock)
        {
            _jobs.Add(job);
        }

        Changed?.Invoke();
        return job;
    }

    /// <summary>Ends a job (tests use it with <see cref="Track"/>).</summary>
    internal void Finish(ImportJob job, ImportState state)
    {
        job.State = state;
        Changed?.Invoke();
    }

    private async Task RunAsync(ImportJob job, ICurrentUser user, string path, string? password)
    {
        var state = ImportState.Failed;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<JobUser>().User = user;
            var importer = scope.ServiceProvider.GetRequiredService<Trw3Importer>();
            job.Report = await importer.ImportAsync(path, password, job.UniverseName).ConfigureAwait(false);
            state = ImportState.Succeeded;
        }
        catch (ImportException ex)
        {
            job.Error = ex.Message;
        }
        catch (Data.DataException ex)
        {
            // Data errors never contain content (A.13 rule 8).
            job.Error = $"The file couldn't be imported: {ex.Message}";
        }
#pragma warning disable CA1031 // A background job reports any failure to the user instead of crashing the app.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            job.Error = $"The import failed unexpectedly ({ex.GetType().Name}).";
        }
        finally
        {
            DeleteFolder(Path.GetDirectoryName(path));
            Finish(job, state);
        }
    }

    /// <summary>A new, empty folder for one upload, in the temp folder.</summary>
    public static string NewUploadFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), UploadFolderPrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>Whether <paramref name="folder"/> is an upload folder: directly in the temp folder, named with the prefix.</summary>
    public static bool IsUploadFolder(string? folder)
    {
        if (string.IsNullOrEmpty(folder))
        {
            return false;
        }

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var temp = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(Path.GetDirectoryName(full), temp, comparison)
            && Path.GetFileName(full).StartsWith(UploadFolderPrefix, StringComparison.Ordinal);
    }

    /// <summary>Deletes an upload folder, ignoring a file that is still locked. Anything that isn't an upload folder is left alone.</summary>
    public static void DeleteFolder(string? folder)
    {
        if (!IsUploadFolder(folder) || !Directory.Exists(folder))
        {
            return;
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Deletes upload folders older than <paramref name="olderThan"/>, left behind by an app that was closed or
    /// crashed mid-upload or mid-import. Old enough that no running app (web or local, sharing the temp folder)
    /// still uses them. Returns how many were deleted.
    /// </summary>
    public static int SweepStaleUploads(TimeSpan olderThan, DateTime utcNow)
    {
        var deleted = 0;
        foreach (var folder in Directory.EnumerateDirectories(Path.GetTempPath(), UploadFolderPrefix + "*"))
        {
            if (utcNow - Directory.GetLastWriteTimeUtc(folder) > olderThan)
            {
                DeleteFolder(folder);
                deleted += Directory.Exists(folder) ? 0 : 1;
            }
        }

        return deleted;
    }
}

/// <summary>
/// The user a background job runs as. <c>AddReunionUi</c> makes the scoped <see cref="ICurrentUser"/> come
/// from here inside a job's scope, and from the host's own user everywhere else.
/// </summary>
public sealed class JobUser
{
    public ICurrentUser? User { get; set; }
}
