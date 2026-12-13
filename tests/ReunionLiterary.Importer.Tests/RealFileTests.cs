using ReunionLiterary.Importer.Tests.Infrastructure;

namespace ReunionLiterary.Importer.Tests;

/// <summary>
/// Milestone 1 on a real universe: the file named by <c>REUNION_TEST_TRW3</c> imports with matching word
/// counts. Opt-in, because real documents are never committed: without the variable the test is skipped.
/// An encrypted file's password goes in <c>REUNION_TEST_TRW3_PASSWORD</c>.
/// </summary>
public sealed class RealFileTests(ITestOutputHelper output)
{
    public const string FileVariable = "REUNION_TEST_TRW3";
    public const string PasswordVariable = "REUNION_TEST_TRW3_PASSWORD";

    [Fact]
    public async Task A_real_file_imports_with_matching_word_counts_Milestone1()
    {
        var path = Environment.GetEnvironmentVariable(FileVariable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(path), $"Set {FileVariable} to a .trw3 or .trwedit file to run this test.");

        await using var h = await ImportHarness.CreateAsync();
        var report = await h.Importer.ImportAsync(path!, Environment.GetEnvironmentVariable(PasswordVariable));

        output.WriteLine(report.ToText());
        Assert.Empty(report.Mismatches);
        Assert.Empty(report.VerificationErrors);
        Assert.Equal(report.StoryWords.Before, report.StoryWords.After);
        Assert.True(report.Passed);
    }
}
