namespace AnvilMap.Generator.Tests;

public class ProjectedToTests
{
    private const string Types = @"
using System;
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

public sealed class Ctx { }

[MapTo(typeof(UserDto))]
[MapTo(typeof(UserSummary), MethodName = ""ToSummaryView"")]
public sealed class User
{
    public int Id { get; set; }
    public string Name { get; set; } = """";
}

public sealed class UserDto { public int Id { get; set; } public string Name { get; set; } = """"; }
public sealed class UserSummary { public string Name { get; set; } = """"; }

[MapTo(typeof(OrderDto), Context = typeof(Ctx))]
public sealed class Order { public int Number { get; set; } }
public sealed class OrderDto { public int Number { get; set; } }

public sealed class Unmapped { public int Id { get; set; } }
";

    private static string Run(string scenario)
    {
        var result = GeneratorTestHelper.Run(Types + scenario);
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);

        return (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod("Run")!.Invoke(null, null)!;
    }

    [Fact]
    public void ProjectedTo_UsesTheGeneratedProjectionForTheElementType()
    {
        var output = Run(@"
public static class Scenario
{
    public static string Run()
    {
        var users = new[] { new User { Id = 1, Name = ""a"" }, new User { Id = 2, Name = ""b"" } }.AsQueryable();
        var dtos = users.ProjectedTo<UserDto>().ToList();
        var summaries = users.ProjectedTo<UserSummary>().ToList();
        var orders = new[] { new Order { Number = 7 } }.AsQueryable().ProjectedTo<OrderDto>().ToList();
        var sameExpression = users.ProjectedTo<UserDto>().Expression.ToString() == users.ProjectToUserDto().Expression.ToString();
        return $""{string.Join("","", dtos.Select(d => d.Id + d.Name))}|{string.Join("","", summaries.Select(s => s.Name))}|{orders.Single().Number}|{sameExpression}"";
    }
}
");

        Assert.Equal("1a,2b|a,b|7|True", output);
    }

    [Fact]
    public void ProjectedTo_WorksFromGenericCodeAndThroughIMapper()
    {
        var output = Run(@"
public static class Scenario
{
    private static List<TViewModel> Query<TViewModel>(IQueryable source) => source.ProjectedTo<TViewModel>().ToList();

    public static string Run()
    {
        IQueryable users = new[] { new User { Id = 3, Name = ""c"" } }.AsQueryable();
        IMapper mapper = new AnvilMapService();
        return Query<UserDto>(users).Single().Name + mapper.ProjectedTo<UserSummary>(users).Single().Name;
    }
}
");

        Assert.Equal("cc", output);
    }

    [Fact]
    public void ProjectedTo_WithoutAProjectionForThePair_Throws()
    {
        var output = Run(@"
public static class Scenario
{
    public static string Run()
    {
        try
        {
            new[] { new Unmapped() }.AsQueryable().ProjectedTo<UserDto>();
            return ""no exception"";
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
    }
}
");

        Assert.Equal("No generated projection exists from Sample.Unmapped to Sample.UserDto. Either no mapping is declared for that pair, or its projection wasn't generated (see diagnostics AM002 and AM028).", output);
    }

    [Fact]
    public void ProjectedTo_ForAMappingWhoseProjectionWasSkipped_Throws()
    {
        var output = Run(@"
[MapTo(typeof(NodeDto))]
public sealed class Node { public Node? Parent { get; set; } }
public sealed class NodeDto { public NodeDto? Parent { get; set; } }

public static class Scenario
{
    public static string Run()
    {
        try
        {
            new[] { new Node() }.AsQueryable().ProjectedTo<NodeDto>();
            return ""no exception"";
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message.Substring(0, 33);
        }
    }
}
");

        Assert.Equal("No generated projection exists fr", output);
    }

    [Fact]
    public void ProjectedTo_NullSource_ThrowsArgumentNullException()
    {
        var output = Run(@"
public static class Scenario
{
    public static string Run()
    {
        try
        {
            ((IQueryable)null!).ProjectedTo<UserDto>();
            return ""no exception"";
        }
        catch (ArgumentNullException ex)
        {
            return ex.ParamName!;
        }
    }
}
");

        Assert.Equal("source", output);
    }
}
