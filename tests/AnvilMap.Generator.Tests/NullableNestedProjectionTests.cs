namespace AnvilMap.Generator.Tests;

public class NullableNestedProjectionTests
{
    private const string Source = @"
using System.Linq;
using AnvilMap;

namespace Sample;

[MapTo(typeof(AddressDto))]
public sealed class Address { public string City { get; set; } = """"; }
public sealed class AddressDto { public string City { get; set; } = """"; }

[MapTo(typeof(CustomerDto))]
public sealed class Customer
{
    public Address Home { get; set; } = new();
    public Address? Mailing { get; set; }
}

public sealed class CustomerDto
{
    public AddressDto Home { get; set; } = new();
    public AddressDto? Mailing { get; set; }
}

public static class Scenario
{
    public static string Run()
    {
        var customers = new[]
        {
            new Customer { Home = new Address { City = ""a"" }, Mailing = new Address { City = ""b"" } },
            new Customer { Home = new Address { City = ""c"" }, Mailing = null },
        };

        return string.Join("","", customers.AsQueryable().ProjectToCustomerDto().ToList()
            .Select(c => $""{c.Home.City}/{c.Mailing?.City ?? ""null""}""));
    }
}
";

    [Fact]
    public void NullableNestedSource_ProjectsToNull_LikeTheImperativeMapper()
    {
        var result = GeneratorTestHelper.Run(Source);

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);
        Assert.Equal("a/b,c/null", (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod("Run")!.Invoke(null, null)!);
    }

    [Fact]
    public void OnlyTheNullableNestedSource_GetsANullCheck()
    {
        var result = GeneratorTestHelper.Run(Source);

        Assert.Contains("Mailing = (source.Mailing == null ? default(global::Sample.AddressDto)! : new global::Sample.AddressDto { City = source.Mailing.City })", result.GeneratedSource);
        Assert.Contains("Home = new global::Sample.AddressDto { City = source.Home.City }", result.GeneratedSource);
        Assert.Empty(result.CompilationDiagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Warning));
    }
}
