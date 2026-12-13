namespace ReunionLiterary.Cli;

/// <summary>Parses <c>reunion</c>'s arguments. Small on purpose: one command, a few options.</summary>
internal static class CommandLine
{
    /// <summary>An environment variable that can hold the password of an encrypted file, for scripts and tests.</summary>
    public const string PasswordVariable = "REUNION_IMPORT_PASSWORD";

    public const string Usage = """
        reunion import <file.trw3|file.trwedit> [options]

          Converts a TRWEdit3 universe into a new universe in a SQLite database, with its full
          history, and writes an import report next to the database.

          --out <path>        The database to write. Default: <file name>.reunion.db next to the file.
          --report <path>     The report to write. Default: the database's path with .import-report.md.
          --name <name>       The universe's name. Default: the file's name.
          --user <name>       The display name of the user who owns the import. Default: Local user.
          --password          Ask for the password of an encrypted file. The REUNION_IMPORT_PASSWORD
                              environment variable can hold it instead. Never pass it as an argument.
          --overwrite         Replace the database if it exists.
          --append            Add the universe to the database if it exists.

        Exit codes: 0 imported and checked, 1 error (nothing written), 2 imported but a check failed.
        """;

    /// <summary>Help text to print, as an answer (<c>--help</c>) or an error.</summary>
    public sealed record Help(string Text, bool IsError);

    public static object Parse(IReadOnlyList<string> args, string? passwordFromEnvironment)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Count == 0 || args[0] is "-h" or "--help" or "help")
        {
            return new Help(Usage, IsError: args.Count == 0);
        }

        if (args[0] != "import")
        {
            return new Help($"Unknown command '{args[0]}'.\n\n{Usage}", IsError: true);
        }

        string? source = null, output = null, report = null, name = null, user = null;
        bool overwrite = false, append = false;
        for (var i = 1; i < args.Count; i++)
        {
            string Value() => i + 1 < args.Count ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");
            switch (args[i])
            {
                case "--out": output = Value(); break;
                case "--report": report = Value(); break;
                case "--name": name = Value(); break;
                case "--user": user = Value(); break;
                case "--password": break; // prompts; see WantsPasswordPrompt
                case "--overwrite": overwrite = true; break;
                case "--append": append = true; break;
                case "-h" or "--help": return new Help(Usage, IsError: false);
                case var option when option.StartsWith('-'):
                    return new Help($"Unknown option '{option}'.\n\n{Usage}", IsError: true);
                case var file when source is null: source = file; break;
                default: return new Help($"Only one file can be imported at a time.\n\n{Usage}", IsError: true);
            }
        }

        if (source is null)
        {
            return new Help($"Name the file to import.\n\n{Usage}", IsError: true);
        }

        if (overwrite && append)
        {
            return new Help("Use --overwrite or --append, not both.", IsError: true);
        }

        source = Path.GetFullPath(source);
        output = Path.GetFullPath(output ?? Path.Combine(Path.GetDirectoryName(source)!, Path.GetFileNameWithoutExtension(source) + ".reunion.db"));
        report = Path.GetFullPath(report ?? Path.ChangeExtension(output, ".import-report.md"));
        return new ImportOptions(
            source,
            output,
            report,
            name,
            string.IsNullOrWhiteSpace(user) ? "Local user" : user.Trim(),
            string.IsNullOrEmpty(passwordFromEnvironment) ? null : passwordFromEnvironment,
            overwrite,
            append);
    }

    public static bool WantsPasswordPrompt(IReadOnlyList<string> args) => args.Contains("--password");
}
