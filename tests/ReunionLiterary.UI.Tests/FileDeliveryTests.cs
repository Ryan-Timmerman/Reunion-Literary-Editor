using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>How the local apps hand over a file (F-17, F-46, F-81) and the names they give it.</summary>
public sealed class FileDeliveryTests : IDisposable
{
    private readonly string _folder = LocalApp.NewFolder();

    public void Dispose() => LocalApp.DeleteFolder(_folder);

    [Fact]
    public async Task A_file_is_written_to_the_downloads_folder_and_the_path_is_reported()
    {
        var saver = new DownloadsFolderFileSaver(() => Path.Combine(_folder, "Downloads"));

        var message = await saver.SaveAsync("Saga.docx", "application/octet-stream", [1, 2, 3]);

        var path = Path.Combine(_folder, "Downloads", "Saga.docx");
        Assert.Equal($"Saved to {path}.", message);
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task An_export_never_replaces_a_file_that_is_already_there()
    {
        var saver = new DownloadsFolderFileSaver(() => _folder);

        await saver.SaveAsync("Saga.docx", "x", [1]);
        await saver.SaveAsync("Saga.docx", "x", [2]);
        var third = await saver.SaveAsync("Saga.docx", "x", [3]);

        Assert.Equal([1], await File.ReadAllBytesAsync(Path.Combine(_folder, "Saga.docx")));
        Assert.Equal([2], await File.ReadAllBytesAsync(Path.Combine(_folder, "Saga (2).docx")));
        Assert.Contains("Saga (3).docx", third);
    }

    [Fact]
    public async Task A_name_with_folders_in_it_stays_in_the_downloads_folder()
    {
        var saver = new DownloadsFolderFileSaver(() => _folder);

        await saver.SaveAsync(Path.Combine("..", "..", "escape.txt"), "x", [1]);

        Assert.True(File.Exists(Path.Combine(_folder, "escape.txt")));
    }

    [Theory]
    [InlineData("Way of Kings", ".docx", "Way of Kings.docx")]
    [InlineData("Part 1: The \"End\"?", ".txt", "Part 1 The End.txt")]
    [InlineData("a/b\\c", ".csv", "a b c.csv")]
    [InlineData("  ...  ", ".txt", "export.txt")]
    [InlineData("", ".docx", "export.docx")]
    public void File_names_lose_the_characters_a_system_refuses(string title, string extension, string expected) =>
        Assert.Equal(expected, ExportFileNames.For(title, extension));

    [Fact]
    public void A_very_long_title_is_cut()
    {
        var name = ExportFileNames.For(new string('x', 300), ".docx");

        Assert.Equal(100 + ".docx".Length, name.Length);
    }
}
