using Microsoft.EntityFrameworkCore;

namespace AnvilMap.ProjectionTranslationTests;

public sealed class TestDbContext(DbContextOptions<TestDbContext> options) : DbContext(options)
{
    public DbSet<Animal> Animals => Set<Animal>();
    public DbSet<Owner> Owners => Set<Owner>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<Garage> Garages => Set<Garage>();
    public DbSet<Article> Articles => Set<Article>();
    public DbSet<Entry> Entries => Set<Entry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Dog>();
        modelBuilder.Entity<Puppy>();
        modelBuilder.Entity<Cat>();

        modelBuilder.Entity<Owner>().HasOne(o => o.Favorite).WithMany().HasForeignKey(o => o.FavoriteId);
        modelBuilder.Entity<Owner>().HasMany(o => o.Pets).WithOne().HasForeignKey(a => a.OwnerId);

        modelBuilder.Entity<Vehicle>().UseTptMappingStrategy();
        modelBuilder.Entity<Car>().ToTable("Cars");
        modelBuilder.Entity<Truck>().ToTable("Trucks");
        modelBuilder.Entity<Garage>().HasMany(g => g.Vehicles).WithOne().HasForeignKey(v => v.GarageId);
    }
}
