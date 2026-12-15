using System.Diagnostics;
using Microsoft.Data.Sqlite;

namespace ReunionLiterary.UI.Services;

/// <summary>Lets the user pick a database file in the host's own file dialog (the Windows app). Optional: without one the path is typed.</summary>
public interface IDatabaseFilePicker
{
    /// <summary>The path the user chose, or null if they cancelled.</summary>
    Task<string?> PickAsync();
}

/// <summary>Starts the app again, so it opens the database that was just chosen.</summary>
public interface IAppRestarter
{
    void Restart();
}

/// <summary>Starts the same program again with the same arguments, then ends this one.</summary>
internal sealed class ProcessAppRestarter : IAppRestarter
{
    public void Restart()
    {
        if (OperatingSystem.IsBrowser())
        {
            throw new PlatformNotSupportedException("A browser can't restart the app.");
        }

        var path = Environment.ProcessPath ?? throw new InvalidOperationException("The program's own path isn't known.");
        var start = new ProcessStartInfo(path) { UseShellExecute = false };
        var commandLine = Environment.GetCommandLineArgs();
        // Run from `dotnet app.dll`: the first argument is the dll, which has to be passed again.
        foreach (var argument in string.Equals(Path.GetFileNameWithoutExtension(path), "dotnet", StringComparison.OrdinalIgnoreCase) ? commandLine : commandLine.Skip(1))
        {
            start.ArgumentList.Add(argument);
        }

        Process.Start(start);
        Environment.Exit(0);
    }
}

/// <summary>
/// Which SQLite file a local app opens (F-111.7). It's chosen at start-up, in this order: <c>--db &lt;path&gt;</c> on the
/// command line, the <c>REUNION_DB</c> environment variable, the file remembered in <c>database-path.txt</c> next to the
/// default database, then the default. Changing it saves the choice and restarts the app, because every service is built
/// on one connection string.
/// </summary>
public static class DatabaseChoice
{
    public const string PointerFileName = "database-path.txt";

    public const string EnvironmentVariable = "REUNION_DB";

    /// <summary>The database file this run should open.</summary>
    public static string Resolve(string defaultPath, IReadOnlyList<string>? args = null)
    {
        if (args is not null)
        {
            for (var i = 0; i < args.Count - 1; i++)
            {
                if (args[i] == "--db" && args[i + 1].Trim() is { Length: > 0 } fromArgs)
                {
                    return Path.GetFullPath(fromArgs);
                }
            }
        }

        if (Environment.GetEnvironmentVariable(EnvironmentVariable)?.Trim() is { Length: > 0 } fromEnvironment)
        {
            return Path.GetFullPath(fromEnvironment);
        }

        try
        {
            if (File.Exists(PointerPath(defaultPath)) && File.ReadAllText(PointerPath(defaultPath)).Trim() is { Length: > 0 } remembered)
            {
                return Path.GetFullPath(remembered);
            }
        }
        catch (IOException)
        {
            // An unreadable pointer is the same as none: the default opens.
        }

        return defaultPath;
    }

    internal static string PointerPath(string defaultPath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(defaultPath))!, PointerFileName);

    internal static void Remember(string defaultPath, string? path)
    {
        var pointer = PointerPath(defaultPath);
        if (path is null)
        {
            File.Delete(pointer);
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(pointer)!);
        File.WriteAllText(pointer, path);
    }
}

/// <summary>The local app's database file and the means to change it (dashboard, "Change…").</summary>
public sealed class LocalDatabase(string defaultPath, string currentPath, IAppRestarter restarter, IDatabaseFilePicker? picker)
{
    public string DefaultPath { get; } = Path.GetFullPath(defaultPath);

    public string CurrentPath { get; } = Path.GetFullPath(currentPath);

    public bool IsDefault => string.Equals(DefaultPath, CurrentPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>False on Android, where an app can't open files outside its own folder.</summary>
    public static bool CanChange => !OperatingSystem.IsAndroid();

    public bool CanBrowse => picker is not null;

    public Task<string?> BrowseAsync() => picker?.PickAsync() ?? Task.FromResult<string?>(null);

    /// <summary>Remembers an existing Reunion database to open at the next start. Returns a message when it can't be used, else null.</summary>
    public string? Open(string input)
    {
        var path = Normalize(input, out var problem);
        if (path is null)
        {
            return problem;
        }

        if (string.Equals(path, CurrentPath, StringComparison.OrdinalIgnoreCase))
        {
            return "That file is already open.";
        }

        if (!File.Exists(path))
        {
            return $"There is no file at {path}.";
        }

        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name = 'Universes'";
            if (Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) == 0)
            {
                return "That is a SQLite file, but not a Reunion Literary Editor database.";
            }
        }
        catch (SqliteException)
        {
            return "That file isn't a SQLite database this app can read (it may be encrypted or damaged).";
        }

        Remember(path);
        return null;
    }

    /// <summary>Remembers a new, empty database to create at the next start. Returns a message when it can't be used, else null.</summary>
    public string? CreateNew(string input)
    {
        var path = Normalize(input, out var problem);
        if (path is null)
        {
            return problem;
        }

        if (File.Exists(path))
        {
            return "A file is already there. Use Open to open it.";
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"The folder can't be created: {e.Message}";
        }

        Remember(path);
        return null;
    }

    /// <summary>Goes back to the default database at the next start.</summary>
    public void UseDefault() => DatabaseChoice.Remember(DefaultPath, null);

    /// <summary>Starts the app again so the choice takes effect.</summary>
    public void Restart() => restarter.Restart();

    private void Remember(string path)
    {
        try
        {
            DatabaseChoice.Remember(DefaultPath, string.Equals(path, DefaultPath, StringComparison.OrdinalIgnoreCase) ? null : path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"The choice couldn't be saved: {e.Message}", e);
        }
    }

    private static string? Normalize(string input, out string? problem)
    {
        problem = null;
        var text = input.Trim().Trim('"');
        if (text.Length == 0)
        {
            problem = "Enter the path of a SQLite file.";
            return null;
        }

        try
        {
            return Path.GetFullPath(text);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            problem = "That isn't a valid file path.";
            return null;
        }
    }
}
