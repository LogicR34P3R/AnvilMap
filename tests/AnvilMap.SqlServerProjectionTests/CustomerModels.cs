using Microsoft.EntityFrameworkCore;

namespace AnvilMap.SqlServerProjectionTests;

public enum Tier
{
    Basic,
    Gold,
}

[MapTo(typeof(CustomerDto))]
[MapProperty(typeof(CustomerDto), nameof(Customer.Tier), nameof(CustomerDto.TierLevel))]
[MapProperty(typeof(CustomerDto), nameof(Customer.Orders), nameof(CustomerDto.OrderArray))]
[MapUsing(typeof(CustomerDto), nameof(CustomerDto.DisplayName), nameof(ToDisplayName), InlineInProjection = true)]
public class Customer
{
    public int Id { get; set; }
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public Tier Tier { get; set; }
    public DateTime JoinedOn { get; set; }

    [Precision(18, 2)]
    public decimal Balance { get; set; }

    public int? Score { get; set; }
    public int AddressId { get; set; }
    public Address Address { get; set; } = null!;
    public int? MailingAddressId { get; set; }
    public Address? MailingAddress { get; set; }
    public List<Order> Orders { get; set; } = new();

    public static string ToDisplayName(Customer source) => source.FirstName + " " + source.LastName;
}

[MapTo(typeof(AddressDto))]
public class Address
{
    public int Id { get; set; }
    public string City { get; set; } = "";
    public string Street { get; set; } = "";
}

[MapTo(typeof(OrderDto))]
public class Order
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public int Number { get; set; }

    [Precision(18, 2)]
    public decimal Total { get; set; }
}

public class CustomerDto
{
    public int Id { get; set; }
    public string DisplayName { get; set; } = "";
    public string Tier { get; set; } = "";
    public int TierLevel { get; set; }
    public DateTime JoinedOn { get; set; }
    public decimal Balance { get; set; }
    public int? Score { get; set; }
    public string AddressCity { get; set; } = "";
    public string? MailingAddressCity { get; set; }
    public AddressDto Address { get; set; } = null!;
    public AddressDto? MailingAddress { get; set; }
    public List<OrderDto> Orders { get; set; } = new();
    public OrderDto[] OrderArray { get; set; } = Array.Empty<OrderDto>();
}

public class AddressDto
{
    public string City { get; set; } = "";
    public string Street { get; set; } = "";
}

public class OrderDto
{
    public int Number { get; set; }
    public decimal Total { get; set; }
}

public sealed class CustomerDbContext(DbContextOptions<CustomerDbContext> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Customer>().HasOne(c => c.Address).WithMany().HasForeignKey(c => c.AddressId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<Customer>().HasOne(c => c.MailingAddress).WithMany().HasForeignKey(c => c.MailingAddressId).OnDelete(DeleteBehavior.NoAction);
        modelBuilder.Entity<Customer>().HasMany(c => c.Orders).WithOne().HasForeignKey(o => o.CustomerId);
    }
}
