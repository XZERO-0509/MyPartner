using System.IO;
using Microsoft.Data.Sqlite;
using MyPartner.Core.Repositories;
using MyPartner.Core.Storage;
using Xunit;

namespace MyPartner.Core.Tests.Repositories;

public sealed class NotebookRepositoryTests
{
    [Fact]
    public async Task NotebooksAndSources_RoundTripDpapiNotesFilesLinksAndCascadeDelete()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"mp-nb-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            AppStoragePaths paths = AppStoragePaths.Resolve(tempDir);
            await using SqliteConnection conn = await MyPartnerDatabase.InitializeAsync(paths.DbPath);
            var repo = new NotebookRepository(conn);

            NotebookSummary created = await repo.CreateNotebookAsync("DATABASE(SEM2)", "📘");
            Assert.Equal("DATABASE(SEM2)", created.Title);
            Assert.Equal("📘", created.Emoji);
            Assert.Equal(0, created.SourceCount);

            string sampleFile = Path.Combine(tempDir, "erd-notes.md");
            await File.WriteAllTextAsync(sampleFile, "# ERD Schema");

            NotebookSourceRecord fileSrc = await repo.AddFileSourceAsync(created.Id, sampleFile, "erd-notes.md", 12, ".md");
            NotebookSourceRecord noteSrc = await repo.AddNoteSourceAsync(created.Id, "Normalisasi 3NF", "Setiap atribut non-kunci bergantung penuh pada primary key.");
            NotebookSourceRecord linkSrc = await repo.AddLinkSourceAsync(created.Id, "PostgreSQL Docs", "https://www.postgresql.org/docs/");

            Assert.Equal("file", fileSrc.Kind);
            Assert.Equal("MD", fileSrc.FileExt);
            Assert.Equal("note", noteSrc.Kind);
            Assert.Equal("link", linkSrc.Kind);

            IReadOnlyList<NotebookSummary> list = await repo.ListNotebooksAsync();
            Assert.Single(list);
            Assert.Equal(3, list[0].SourceCount);

            NotebookDetail? detail = await repo.GetNotebookDetailAsync(created.Id);
            Assert.NotNull(detail);
            Assert.Equal(3, detail!.Sources.Count);
            Assert.Contains(detail.Sources, s => s.Id == noteSrc.Id && s.NoteContent!.Contains("primary key"));

            NotebookSourceRecord? updatedNote = await repo.UpdateNoteSourceAsync(noteSrc.Id, "Normalisasi BCNF", "Updated BCNF summary.");
            Assert.NotNull(updatedNote);
            Assert.Equal("Normalisasi BCNF", updatedNote!.Title);
            Assert.Equal("Updated BCNF summary.", updatedNote.NoteContent);

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.AddLinkSourceAsync(created.Id, "Bad", "javascript:alert(1)"));

            Assert.True(await repo.DeleteSourceAsync(linkSrc.Id));
            Assert.Equal(2, (await repo.GetNotebookSummaryAsync(created.Id))!.SourceCount);

            Assert.True(await repo.DeleteNotebookAsync(created.Id));
            Assert.Null(await repo.GetNotebookDetailAsync(created.Id));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
