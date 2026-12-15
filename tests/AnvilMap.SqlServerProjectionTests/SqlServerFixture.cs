using AnvilMap.ProjectionTranslationTests;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Testcontainers.MsSql;

namespace AnvilMap.SqlServerProjectionTests;

[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "SQL Server";
}

public sealed class SqlServerFixture : IAsyncLifetime
{
    private MsSqlContainer? _container;
    private string _serverConnectionString = "";

    public DbContextOptions<TestDbContext> Polymorphic { get; private set; } = null!;

    public DbContextOptions<CustomerDbContext> Customers { get; private set; } = null!;

    public DbContextOptions<TreeDbContext> Trees { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        if (SqlServerAvailability.SkipReason is not null)
        {
            return;
        }

        if (SqlServerAvailability.ExistingServerConnectionString is { } existing)
        {
            _serverConnectionString = existing;
        }
        else
        {
            _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
            await _container.StartAsync();
            _serverConnectionString = _container.GetConnectionString();
        }

        Polymorphic = new DbContextOptionsBuilder<TestDbContext>().UseSqlServer(Database("AnvilMapPolymorphic")).Options;
        Customers = new DbContextOptionsBuilder<CustomerDbContext>().UseSqlServer(Database("AnvilMapCustomers")).Options;
        Trees = new DbContextOptionsBuilder<TreeDbContext>().UseSqlServer(Database("AnvilMapTrees")).Options;

        await using (var db = new TestDbContext(Polymorphic))
        {
            await db.Database.EnsureDeletedAsync();
            await db.Database.EnsureCreatedAsync();
            SeedPolymorphic(db);
        }

        await using (var db = new CustomerDbContext(Customers))
        {
            await db.Database.EnsureDeletedAsync();
            await db.Database.EnsureCreatedAsync();
            SeedCustomers(db);
        }

        await using (var db = new TreeDbContext(Trees))
        {
            await db.Database.EnsureDeletedAsync();
            await db.Database.EnsureCreatedAsync();
        }
    }

    public async Task DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }

    private string Database(string name)
        => new SqlConnectionStringBuilder(_serverConnectionString) { InitialCatalog = name, TrustServerCertificate = true }.ConnectionString;

    private static void SeedPolymorphic(TestDbContext db)
    {
        var rex = new Dog { Name = "rex", Breed = "lab" };
        var pets = new List<Animal>
        {
            new Animal { Name = "generic" },
            rex,
            new Puppy { Name = "bit", Breed = "pug", AgeWeeks = 6 },
            new Cat { Name = "tom", IsIndoor = true },
        };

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
        db.Articles.AddRange(
            new Article { Body = "live", Summary = "s", Published = true },
            new Article { Body = "draft", Summary = "s", Published = false },
            new Article { Body = "", Summary = null, Published = true });
        db.SaveChanges();
    }

    private static void SeedCustomers(CustomerDbContext db)
    {
        db.Customers.AddRange(
            new Customer
            {
                FirstName = "Ada",
                LastName = "Lovelace",
                Tier = Tier.Gold,
                JoinedOn = new DateTime(2020, 1, 2, 3, 4, 5),
                Balance = 1234.56m,
                Score = 9,
                Address = new Address { City = "London", Street = "St James's Square" },
                MailingAddress = new Address { City = "Ockham", Street = "Park" },
                Orders = { new Order { Number = 1, Total = 10.50m }, new Order { Number = 2, Total = 0m } },
            },
            new Customer
            {
                FirstName = "Alan",
                LastName = "Turing",
                Tier = Tier.Basic,
                JoinedOn = new DateTime(2021, 6, 23),
                Balance = -5m,
                Score = null,
                Address = new Address { City = "Wilmslow", Street = "Adlington Road" },
                MailingAddress = null,
            });
        db.SaveChanges();
    }
}
