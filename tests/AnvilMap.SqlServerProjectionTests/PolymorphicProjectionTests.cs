using AnvilMap.ProjectionTranslationTests;
using Microsoft.EntityFrameworkCore;

namespace AnvilMap.SqlServerProjectionTests;

[Collection(SqlServerCollection.Name)]
public sealed class PolymorphicProjectionTests(SqlServerFixture fixture)
{
    private static string Describe(AnimalDto dto) => dto switch
    {
        PuppyDto puppy => $"Puppy:{puppy.Name}:{puppy.Breed}:{puppy.AgeWeeks}",
        DogDto dog => $"Dog:{dog.Name}:{dog.Breed}",
        CatDto cat => $"Cat:{cat.Name}:{cat.IsIndoor}",
        _ => $"Animal:{dto.Name}",
    };

    private static string Describe(VehicleDto dto) => dto switch
    {
        CarDto car => $"Car:{car.Plate}:{car.Seats}",
        TruckDto truck => FormattableString.Invariant($"Truck:{truck.Plate}:{truck.PayloadTons}"),
        _ => $"Vehicle:{dto.Plate}",
    };

    private static string Describe(OwnerDto dto)
        => $"{dto.Name}|favorite={Describe(dto.Favorite)}|pets={Joined(dto.Pets.Select(Describe))}";

    private static string Describe(ArticleDto dto) => $"{dto.Body ?? "null"}:{dto.Summary}";

    private static string Joined(IEnumerable<string> descriptions) => string.Join(",", descriptions.Order(StringComparer.Ordinal));

    [SqlServerFact]
    public void Tph_TopLevel()
    {
        using var db = new TestDbContext(fixture.Polymorphic);

        var query = db.Animals.ProjectToAnimalDto();
        var expected = db.Animals.AsNoTracking().ToList().Select(a => a.ToAnimalDto());

        Assert.Equal(Joined(expected.Select(Describe)), Joined(query.ToList().Select(Describe)));
        Assert.Equal("Animal:generic,Cat:tom:True,Dog:rex:lab,Puppy:bit:pug:6", Joined(query.ToList().Select(Describe)));
        SqlSnapshot.Match(query.ToQueryString());
    }

    [SqlServerFact]
    public void Tph_NestedReferenceAndCollection()
    {
        using var db = new TestDbContext(fixture.Polymorphic);

        var query = db.Owners.ProjectToOwnerDto();
        var expected = db.Owners.AsNoTracking().Include(o => o.Favorite).Include(o => o.Pets).ToList().Select(o => o.ToOwnerDto());

        Assert.Equal(Joined(expected.Select(Describe)), Joined(query.ToList().Select(Describe)));
        SqlSnapshot.Match(query.ToQueryString());
    }

    [SqlServerFact]
    public void Tph_ProjectingFromAnIntermediateType()
    {
        using var db = new TestDbContext(fixture.Polymorphic);

        var query = db.Animals.OfType<Dog>().ProjectToDogDto();

        Assert.Equal("Dog:rex:lab,Puppy:bit:pug:6", Joined(query.ToList().Select(Describe)));
        SqlSnapshot.Match(query.ToQueryString());
    }

    [SqlServerFact]
    public void Tpt_TopLevelAndInsideACollection()
    {
        using var db = new TestDbContext(fixture.Polymorphic);

        var vehicles = db.Vehicles.ProjectToVehicleDto();
        var garage = db.Garages.ProjectToGarageDto().Single();
        var expected = db.Vehicles.AsNoTracking().ToList().Select(v => v.ToVehicleDto());

        Assert.Equal(Joined(expected.Select(Describe)), Joined(vehicles.ToList().Select(Describe)));
        Assert.Equal("Car:C-1:4,Truck:T-1:7.5,Vehicle:V-1", Joined(garage.Vehicles.Select(Describe)));
        SqlSnapshot.Match(vehicles.ToQueryString());
    }

    [SqlServerFact]
    public void InlinedCondition_MatchesTheImperativeMapper_ExceptTheDocumentedFalseBranch()
    {
        using var db = new TestDbContext(fixture.Polymorphic);

        var query = db.Articles.OrderBy(a => a.Id).ProjectToArticleDto();
        var projected = query.ToList();
        var mapped = db.Articles.AsNoTracking().OrderBy(a => a.Id).ToList().Select(a => a.ToArticleDto()).ToList();

        Assert.Equal(mapped.Select(a => a.Body), projected.Select(a => a.Body));
        Assert.Equal("s||", string.Join("|", mapped.Select(a => a.Summary)));
        Assert.Equal("s|(draft)|(draft)", string.Join("|", projected.Select(a => a.Summary)));
        Assert.Contains("CASE", query.ToQueryString());
        SqlSnapshot.Match(query.ToQueryString());
    }

    [SqlServerFact]
    public void ProjectedTo_TranslatesToTheSameSqlAsTheTypedProjection()
    {
        using var db = new TestDbContext(fixture.Polymorphic);

        Assert.Equal(db.Animals.ProjectToAnimalDto().ToQueryString(), db.Animals.ProjectedTo<AnimalDto>().ToQueryString());
        Assert.Equal(db.Owners.ProjectToOwnerDto().ToQueryString(), db.Owners.ProjectedTo<OwnerDto>().ToQueryString());
    }
}
