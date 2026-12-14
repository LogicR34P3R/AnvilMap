using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator.Tests;

public class NullSafeFlatteningTests
{
    private const string Model = @"
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

public sealed class Address
{
    public string City { get; set; } = """";
    public int Zip { get; set; }
}

public sealed class Customer
{
    public string Name { get; set; } = """";
    public Address? Address { get; set; }
}

public sealed class Order
{
    public int Id { get; set; }
    public Customer? Customer { get; set; }
}

public static class Orders
{
    public static Order[] All() => new[]
    {
        new Order { Id = 1, Customer = new Customer { Name = ""ada"", Address = new Address { City = ""x"", Zip = 7 } } },
        new Order { Id = 2, Customer = new Customer { Name = ""bob"" } },
        new Order { Id = 3 },
    };
}
";

    private const string Flattened = Model + @"
public sealed class OrderDto
{
    public int Id { get; set; }
    public string? CustomerName { get; set; } = ""unset"";
    public string? CustomerAddressCity { get; set; } = ""unset"";
    public int CustomerAddressZip { get; set; } = -1;
}

public static class Maps
{
    [MapBetween(typeof(Order), typeof(OrderDto))]
    public static class OrderMap { }
}

public static class Scenario
{
    private static string Describe(OrderDto d) => $""{d.Id}:{d.CustomerName ?? ""null""}/{d.CustomerAddressCity ?? ""null""}/{d.CustomerAddressZip}"";

    public static string Mapped() => string.Join("","", Orders.All().Select(o => Describe(o.ToOrderDto())));

    public static string Projected() => string.Join("","", Orders.All().AsQueryable().ProjectToOrderDto().ToList().Select(Describe));
}
";

    private static GeneratorTestResult Run(string source)
    {
        var result = GeneratorTestHelper.Run(source);
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);
        Assert.Empty(result.CompilationDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning).Select(d => d.ToString()));
        return result;
    }

    private static string Invoke(GeneratorTestResult result, string method)
        => (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod(method)!.Invoke(null, null)!;

    [Fact]
    public void FlattensThroughNullableReferences_AndFallsBackToDefaultWhenOneIsNull()
    {
        var result = Run(Flattened);

        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id is "AM001" or "AM003");
        Assert.Equal("1:ada/x/7,2:bob/null/0,3:null/null/0", Invoke(result, "Mapped"));
        Assert.Contains("destination.CustomerAddressCity = (source.Customer == null || source.Customer.Address == null ? default(string)! : source.Customer.Address.City);", result.GeneratedSource);
    }

    [Fact]
    public void Projection_UsesAConditional_AndMatchesTheInMemoryMapper()
    {
        var result = Run(Flattened);

        Assert.Equal(Invoke(result, "Mapped"), Invoke(result, "Projected"));
        Assert.Contains("OrderToOrderDtoProjection = source => new global::Sample.OrderDto { Id = source.Id, CustomerName = (source.Customer == null ? default(string)! : source.Customer!.Name), CustomerAddressCity = (source.Customer == null || source.Customer.Address == null ? default(string)! : source.Customer!.Address!.City), CustomerAddressZip = (source.Customer == null || source.Customer.Address == null ? default(int)! : source.Customer!.Address!.Zip) };", result.GeneratedSource);
        Assert.DoesNotContain("?.", result.GeneratedSource![result.GeneratedSource!.IndexOf("OrderToOrderDtoProjection = ", System.StringComparison.Ordinal)..].Split('\n')[0]);
    }

    [Fact]
    public void MapDefault_IsTheFallbackForANullPath()
    {
        var result = Run(Flattened.Replace(
            "[MapBetween(typeof(Order), typeof(OrderDto))]",
            "[MapBetween(typeof(Order), typeof(OrderDto))]\n    [MapDefault(typeof(OrderDto), nameof(OrderDto.CustomerName), \"(none)\")]"));

        Assert.Equal("1:ada/x/7,2:bob/null/0,3:(none)/null/0", Invoke(result, "Mapped"));
        Assert.Equal(Invoke(result, "Mapped"), Invoke(result, "Projected"));
    }

    [Fact]
    public void SkipNullSourceValues_LeavesTheDestinationUnchanged()
    {
        var result = Run(Flattened.Replace(
            "[MapBetween(typeof(Order), typeof(OrderDto))]",
            "[MapBetween(typeof(Order), typeof(OrderDto), SkipNullSourceValues = true)]"));

        Assert.Equal("1:ada/x/7,2:bob/unset/-1,3:unset/unset/-1", Invoke(result, "Mapped"));
    }

    [Fact]
    public void ExplicitMapPropertyPath_ThroughANullableReference_IsNullChecked()
    {
        var result = Run(Model + @"
public sealed class OrderDto
{
    public int Id { get; set; }
    public string? Town { get; set; }
}

public static class Maps
{
    [MapBetween(typeof(Order), typeof(OrderDto))]
    [MapProperty(typeof(OrderDto), ""Customer.Address.City"", nameof(OrderDto.Town))]
    public static class OrderMap { }
}

public static class Scenario
{
    public static string Mapped() => string.Join("","", Orders.All().Select(o => o.ToOrderDto().Town ?? ""null""));

    public static string Projected() => string.Join("","", Orders.All().AsQueryable().ProjectToOrderDto().ToList().Select(d => d.Town ?? ""null""));
}
");

        Assert.Equal("x,null,null", Invoke(result, "Mapped"));
        Assert.Equal("x,null,null", Invoke(result, "Projected"));
    }

    [Fact]
    public void PositionalRecordConstructorArgument_IsNullChecked()
    {
        var result = Run(Model + @"
public sealed record OrderView(int Id, string? CustomerName);

public static class Maps
{
    [MapBetween(typeof(Order), typeof(OrderView))]
    public static class OrderMap { }
}

public static class Scenario
{
    public static string Mapped() => string.Join("","", Orders.All().Select(o => o.ToOrderView().CustomerName ?? ""null""));

    public static string Projected() => string.Join("","", Orders.All().AsQueryable().ProjectToOrderView().ToList().Select(d => d.CustomerName ?? ""null""));
}
");

        Assert.Equal("ada,bob,null", Invoke(result, "Mapped"));
        Assert.Equal("ada,bob,null", Invoke(result, "Projected"));
    }

    [Fact]
    public void NullableValueTypeInTheMiddle_IsStillNotFlattened()
    {
        var result = GeneratorTestHelper.Run(@"
using AnvilMap;

namespace Sample;

public struct Point { public int X { get; set; } }

[MapTo(typeof(ShapeDto))]
public sealed class Shape { public Point? Origin { get; set; } }

public sealed class ShapeDto { public int OriginX { get; set; } }
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM001" && d.GetMessage().Contains("OriginX"));
    }
}
