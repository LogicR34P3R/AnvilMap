using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AnvilMap.ProjectionTranslationTests;

public sealed class StepProjectionTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<TestDbContext> _options;

    public StepProjectionTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(_connection).Options;

        using var db = new TestDbContext(_options);
        db.Database.EnsureCreated();
        db.Steps.AddRange(
            new Step { Kind = StepKind.Menu, Name = "m", Prompt = "p" },
            new Step { Kind = StepKind.Transfer, Name = "t", Target = "x" },
            new Step { Kind = StepKind.Transfer, Name = "empty" },
            new Step { Kind = StepKind.Plain, Name = "n" });
        db.SaveChanges();
    }

    public void Dispose() => _connection.Dispose();

    internal static string Describe(StepDto dto) => dto switch
    {
        MenuStepDto menu => $"Menu:{menu.Name}:{menu.Prompt}",
        TransferStepDto transfer => $"Transfer:{transfer.Name}:{transfer.Target}",
        _ => $"Step:{dto.Name}",
    };

    [Fact]
    public void MapIncludeWhen_PredicatesAreTranslated_AndMatchTheImperativeMapper()
    {
        using var db = new TestDbContext(_options);

        var query = db.Steps.OrderBy(s => s.Id).ProjectToStepDto();
        var projected = query.ToList().Select(Describe).ToList();
        var expected = db.Steps.AsNoTracking().OrderBy(s => s.Id).ToList().Select(s => Describe(s.ToStepDto())).ToList();

        Assert.Equal(expected, projected);
        Assert.Equal(new[] { "Menu:m:p", "Transfer:t:x", "Step:empty", "Step:n" }, projected);
        Assert.Contains("\"s\".\"Kind\" = 1", query.ToQueryString());
    }
}
