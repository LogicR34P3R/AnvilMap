using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace AnvilMap.SqlServerProjectionTests;

[Collection(SqlServerCollection.Name)]
public sealed class CustomerProjectionTests(SqlServerFixture fixture)
{
    private static string Describe(CustomerDto dto)
        => string.Join(";", new[]
        {
            $"Id={dto.Id}",
            $"DisplayName={dto.DisplayName}",
            $"Tier={dto.Tier}",
            $"TierLevel={dto.TierLevel}",
            $"JoinedOn={dto.JoinedOn:O}",
            $"Balance={dto.Balance.ToString(CultureInfo.InvariantCulture)}",
            $"Score={dto.Score?.ToString(CultureInfo.InvariantCulture) ?? "null"}",
            $"AddressCity={dto.AddressCity}",
            $"Address={dto.Address.City}/{dto.Address.Street}",
            $"MailingAddressCity={dto.MailingAddressCity ?? "null"}",
            $"MailingAddress={(dto.MailingAddress is null ? "null" : $"{dto.MailingAddress.City}/{dto.MailingAddress.Street}")}",
            $"Orders={Orders(dto.Orders)}",
            $"OrderArray={Orders(dto.OrderArray)}",
        });

    private static string Orders(IEnumerable<OrderDto> orders)
        => string.Join(",", orders.OrderBy(o => o.Number).Select(o => $"{o.Number}:{o.Total.ToString(CultureInfo.InvariantCulture)}"));

    [SqlServerFact]
    public void Projection_MatchesTheImperativeMapper_ForEveryProjectedProperty()
    {
        using var db = new CustomerDbContext(fixture.Customers);

        var query = db.Customers.OrderBy(c => c.Id).ProjectToCustomerDto();
        var projected = query.ToList();
        var expected = db.Customers.AsNoTracking()
            .Include(c => c.Address)
            .Include(c => c.MailingAddress)
            .Include(c => c.Orders)
            .OrderBy(c => c.Id)
            .ToList()
            .Select(c => c.ToCustomerDto())
            .ToList();

        Assert.Equal(
            string.Join("\n", expected.Select(d => Describe(d))),
            string.Join("\n", projected.Select(d => Describe(d))));
        Assert.Equal(2, projected.Count);
        Assert.Equal("Ada Lovelace", projected[0].DisplayName);
        Assert.Null(projected[1].MailingAddress);
        SqlSnapshot.Match(query.ToQueryString());
    }

    [SqlServerFact]
    public void EnumToString_IsTranslatedToACase_AndMatchesTheImperativeMapper()
    {
        using var db = new CustomerDbContext(fixture.Customers);

        var query = db.Customers.OrderBy(c => c.Id).ProjectToCustomerDto();
        var projected = query.ToList();
        var mapped = db.Customers.AsNoTracking().Include(c => c.Address).OrderBy(c => c.Id).ToList().Select(c => c.ToCustomerDto()).ToList();

        Assert.Equal(new[] { "Gold", "Basic" }, projected.Select(d => d.Tier));
        Assert.Equal(mapped.Select(d => d.Tier), projected.Select(d => d.Tier));
        Assert.Contains("CASE", query.ToQueryString());
    }

    [SqlServerFact]
    public void InlinedConverter_IsTranslatedNotCalled()
    {
        using var db = new CustomerDbContext(fixture.Customers);

        var sql = db.Customers.ProjectToCustomerDto().ToQueryString();

        Assert.Contains("[c].[FirstName] + N' ' + [c].[LastName]", sql);
    }
}
