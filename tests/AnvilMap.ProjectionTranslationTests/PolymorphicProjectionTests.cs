using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AnvilMap.ProjectionTranslationTests;

public sealed class PolymorphicProjectionTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<TestDbContext> _options;

    public PolymorphicProjectionTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(_connection).Options;

        using var db = new TestDbContext(_options);
        db.Database.EnsureCreated();

        var rex = new Dog { Name = "rex", Breed = "lab" };
        var pets = new List<Animal>
        {
            new Animal { Name = "generic" },
            rex,
            new Puppy { Name = "bit", Breed = "pug", AgeWeeks = 6 },
            new Cat { Name = "tom", IsIndoor = true },
        };

        // Animals first: Owner.Favorite and Animal.OwnerId point at each other.
        db.Animals.AddRange(pets);
        db.SaveChanges();

        db.Owners.Add(new Owner { Name = "ada", Favorite = rex, Pets = pets });
        db.Garages.Add(new Garage
        {
            Vehicles =
            {
                new Vehicle { Plate = "V-1" },
                new Car { Plate = "C-1", Seats = 4 },
                new Truck { Plate = "T-1", PayloadTons = 7.5 },
            },
        });
        db.SaveChanges();
    }

    public void Dispose() => _connection.Dispose();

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

    private const string ExpectedAnimals = "Animal:generic|Cat:tom:True|Dog:rex:lab|Puppy:bit:pug:6";
    private const string ExpectedVehicles = "Car:C-1:4|Truck:T-1:7.5|Vehicle:V-1";

    private static string Joined(IEnumerable<string> descriptions) => string.Join("|", descriptions.Order());

    [Fact]
    public void Tph_TopLevel()
    {
        using var db = new TestDbContext(_options);

        var query = db.Animals.ProjectToAnimalDto();

        Assert.Equal(ExpectedAnimals, Joined(query.ToList().Select(Describe)));
        Assert.Contains("Discriminator", query.ToQueryString());
    }

    [Fact]
    public void Tph_InsideACollection()
    {
        using var db = new TestDbContext(_options);

        var owner = db.Owners.ProjectToOwnerDto().Single();

        Assert.Equal(ExpectedAnimals, Joined(owner.Pets.Select(Describe)));
    }

    [Fact]
    public void Tph_NestedReference()
    {
        using var db = new TestDbContext(_options);

        var owner = db.Owners.ProjectToOwnerDto().Single();

        Assert.Equal("Dog:rex:lab", Describe(owner.Favorite));
    }

    [Fact]
    public void Tph_ProjectingFromAnIntermediateType()
    {
        using var db = new TestDbContext(_options);

        var results = db.Animals.OfType<Dog>().ProjectToDogDto().ToList();

        Assert.Equal("Dog:rex:lab|Puppy:bit:pug:6", Joined(results.Select(Describe)));
    }

    [Fact]
    public void Tpt_TopLevel()
    {
        using var db = new TestDbContext(_options);

        var results = db.Vehicles.ProjectToVehicleDto().ToList();

        Assert.Equal(ExpectedVehicles, Joined(results.Select(Describe)));
    }

    [Fact]
    public void Tpt_InsideACollection()
    {
        using var db = new TestDbContext(_options);

        var garage = db.Garages.ProjectToGarageDto().Single();

        Assert.Equal(ExpectedVehicles, Joined(garage.Vehicles.Select(Describe)));
    }
}
