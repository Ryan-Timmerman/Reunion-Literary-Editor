using System.Text;
using ReunionLiterary.Cli;
using ReunionLiterary.Data;
using ReunionLiterary.Importer.Legacy;

// reunion: the command-line tool. Exit codes: 0 success, 1 error, 2 imported but a check failed.
Console.OutputEncoding = Encoding.UTF8;
try
{
    var command = CommandLine.Parse(args, Environment.GetEnvironmentVariable(CommandLine.PasswordVariable));
    switch (command)
    {
        case CommandLine.Help help:
            Console.WriteLine(help.Text);
            return help.IsError ? 1 : 0;

        case ImportOptions options:
            if (options.Password is null && CommandLine.WantsPasswordPrompt(args))
            {
                options = options with { Password = ReadPassword() };
            }

            return await ImportCommand.RunAsync(options, Console.Out);

        default:
            throw new InvalidOperationException("Unknown command.");
    }
}
catch (ImportException ex)
{
    Console.Error.WriteLine($"Import failed: {ex.Message}");
    return 1;
}
catch (DataException ex)
{
    Console.Error.WriteLine($"Import failed, nothing was written: {ex.Message} ({ex.Code})");
    return 1;
}

static string ReadPassword()
{
    Console.Write("Password: ");
    var password = new StringBuilder();
    if (Console.IsInputRedirected)
    {
        return Console.ReadLine() ?? "";
    }

    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter)
        {
            Console.WriteLine();
            return password.ToString();
        }

        if (key.Key == ConsoleKey.Backspace)
        {
            if (password.Length > 0)
            {
                password.Length--;
            }
        }
        else if (!char.IsControl(key.KeyChar))
        {
            password.Append(key.KeyChar);
        }
    }
}
