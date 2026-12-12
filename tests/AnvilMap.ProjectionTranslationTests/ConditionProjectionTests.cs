using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AnvilMap.ProjectionTranslationTests;

public sealed class ConditionProjectionTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<TestDbContext> _options;

    public ConditionProjectionTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(_connection).Options;

        using var db = new TestDbContext(_options);
        db.Database.EnsureCreated();
        db.Articles.AddRange(
            new Article { Body = "live", Summary = "s", Published = true },
            new Article { Body = "draft", Summary = "s", Published = false });
        db.SaveChanges();
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public void InlinedCondition_TranslatesToACaseExpression()
    {
        using var db = new TestDbContext(_options);

        var query = db.Articles.OrderBy(a => a.Id).ProjectToArticleDto();
        var results = query.ToList();

        Assert.Equal("live:s|null:(draft)", string.Join("|", results.Select(r => $"{r.Body ?? "null"}:{r.Summary}")));
        Assert.Contains("CASE", query.ToQueryString());
    }
}
