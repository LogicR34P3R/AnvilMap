using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AnvilMap.ProjectionTranslationTests;

public sealed class EntryProjectionTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<TestDbContext> _options;

    public EntryProjectionTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(_connection).Options;

        using var db = new TestDbContext(_options);
        db.Database.EnsureCreated();
        db.Entries.AddRange(
            new Entry { Kind = EntryKind.Note, Name = "m", Text = "p" },
            new Entry { Kind = EntryKind.Link, Name = "t", Url = "x" },
            new Entry { Kind = EntryKind.Link, Name = "empty" },
            new Entry { Kind = EntryKind.Plain, Name = "n" });
        db.SaveChanges();
    }

    public void Dispose() => _connection.Dispose();

    internal static string Describe(EntryDto dto) => dto switch
    {
        NoteEntryDto note => $"Note:{note.Name}:{note.Text}",
        LinkEntryDto link => $"Link:{link.Name}:{link.Url}",
        _ => $"Entry:{dto.Name}",
    };

    [Fact]
    public void MapIncludeWhen_PredicatesAreTranslated_AndMatchTheImperativeMapper()
    {
        using var db = new TestDbContext(_options);

        var query = db.Entries.OrderBy(s => s.Id).ProjectToEntryDto();
        var projected = query.ToList().Select(Describe).ToList();
        var expected = db.Entries.AsNoTracking().OrderBy(s => s.Id).ToList().Select(s => Describe(s.ToEntryDto())).ToList();

        Assert.Equal(expected, projected);
        Assert.Equal(new[] { "Note:m:p", "Link:t:x", "Entry:empty", "Entry:n" }, projected);
        Assert.Contains("\"e\".\"Kind\" = 1", query.ToQueryString());
    }
}
