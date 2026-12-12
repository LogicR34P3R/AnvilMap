using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AnvilMap.Generator.Tests;

public class SkipNullSourceValuesTests
{
    private static string Run(string source)
    {
        var result = GeneratorTestHelper.Run(source);
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);

        return (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod("Run")!.Invoke(null, null)!;
    }

    private const string PatchModel = @"
using System.Collections.Generic;
using AnvilMap;

namespace Sample;

[MapTo(typeof(Address))]
public sealed class AddressDto { public string? City { get; set; } }
public sealed class Address { public string City { get; set; } = """"; }

[MapTo(typeof(Tag))]
public sealed class TagDto { public string Name { get; set; } = """"; }
public sealed class Tag { public string Name { get; set; } = """"; }

[MapTo(typeof(Customer), SkipNullSourceValues = true)]
public sealed class CustomerPatch
{
    public string? Name { get; set; }
    public string Email { get; set; } = null!;
    public int? Age { get; set; }
    public int Visits { get; set; }
    public AddressDto? Address { get; set; }
    public List<TagDto> Tags { get; set; } = null!;
    public HashSet<TagDto>? Labels { get; set; }
}
public sealed class Customer
{
    public string Name { get; set; } = ""unnamed"";
    public string Email { get; set; } = ""none"";
    public int? Age { get; set; } = 1;
    public int Visits { get; set; } = 1;
    public Address Address { get; set; } = new() { City = ""home"" };
    public List<Tag> Tags { get; set; } = new() { new Tag { Name = ""t"" } };
    public HashSet<Tag> Labels { get; set; } = new() { new Tag { Name = ""l"" } };
}
";

    [Fact]
    public void NullSourceValues_LeaveExistingDestinationValuesAlone()
    {
        var output = Run(PatchModel + @"
public static class Scenario
{
    public static string Run()
    {
        var customer = new Customer { Name = ""ada"", Email = ""a@x"", Age = 30, Visits = 5 };
        new CustomerPatch { Visits = 0 }.ToCustomer(customer);
        var untouched = $""{customer.Name}|{customer.Email}|{customer.Age}|{customer.Visits}|{customer.Address.City}|{customer.Tags.Count}|{customer.Labels.Count}"";

        new CustomerPatch
        {
            Name = ""bob"",
            Email = ""b@x"",
            Age = 40,
            Visits = 7,
            Address = new AddressDto { City = ""rome"" },
            Tags = new List<TagDto>(),
            Labels = new HashSet<TagDto> { new TagDto(), new TagDto() },
        }.ToCustomer(customer);
        var patched = $""{customer.Name}|{customer.Email}|{customer.Age}|{customer.Visits}|{customer.Address.City}|{customer.Tags.Count}|{customer.Labels.Count}"";

        return untouched + "" / "" + patched;
    }
}
");

        Assert.Equal("ada|a@x|30|0|home|1|1 / bob|b@x|40|7|rome|0|2", output);
    }

    [Fact]
    public void OneArgOverload_KeepsTheNewDestinationsOwnInitialValues()
    {
        var output = Run(PatchModel + @"
public static class Scenario
{
    public static string Run()
    {
        var customer = new CustomerPatch { Age = 9 }.ToCustomer();
        return $""{customer.Name}|{customer.Email}|{customer.Age}|{customer.Address.City}|{customer.Tags.Count}"";
    }
}
");

        Assert.Equal("unnamed|none|9|home|1", output);
    }

    [Fact]
    public void WithoutTheOption_NullSourceValuesStillOverwrite()
    {
        var result = GeneratorTestHelper.Run(PatchModel.Replace(", SkipNullSourceValues = true", ""));

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.DoesNotContain("source.Name != null", result.GeneratedSource);
        Assert.Contains("destination.Name = source.Name;", result.GeneratedSource);
    }

    [Fact]
    public void FlattenedPaths_SkipWhenAnySegmentIsNull()
    {
        var output = Run(@"
using AnvilMap;

namespace Sample;

public sealed class Owner { public string? Name { get; set; } public Point Spot { get; set; } }
public struct Point { public int X { get; set; } }

[MapTo(typeof(Summary), SkipNullSourceValues = true)]
[MapProperty(typeof(Summary), ""Owner.Name"", nameof(Summary.Holder))]
public sealed class Account
{
    public Owner Owner { get; set; } = null!;
}
public sealed class Summary
{
    public string OwnerName { get; set; } = ""kept"";
    public string Holder { get; set; } = ""kept"";
    public int OwnerSpotX { get; set; } = 3;
}

public static class Scenario
{
    public static string Run()
    {
        var summary = new Summary();
        new Account().ToSummary(summary);
        var first = $""{summary.OwnerName}|{summary.Holder}|{summary.OwnerSpotX}"";

        new Account { Owner = new Owner() }.ToSummary(summary);
        var second = $""{summary.OwnerName}|{summary.Holder}|{summary.OwnerSpotX}"";

        new Account { Owner = new Owner { Name = ""ada"", Spot = new Point { X = 8 } } }.ToSummary(summary);
        return $""{first} / {second} / {summary.OwnerName}|{summary.Holder}|{summary.OwnerSpotX}"";
    }
}
");

        Assert.Equal("kept|kept|3 / kept|kept|0 / ada|ada|8", output);
    }

    [Fact]
    public void ConverterReturningNull_IsSkipped_ButValueTypeConverterIsNot()
    {
        var output = Run(@"
using AnvilMap;

namespace Sample;

[MapTo(typeof(Entity), SkipNullSourceValues = true)]
[MapUsing(typeof(Entity), nameof(Entity.Code), nameof(ToCode))]
[MapUsing(typeof(Entity), nameof(Entity.Length), nameof(ToLength))]
public sealed class Patch
{
    public string? Raw { get; set; }
    public static string? ToCode(Patch source) => source.Raw?.ToUpperInvariant();
    public static int ToLength(Patch source) => source.Raw?.Length ?? 0;
}
public sealed class Entity { public string? Code { get; set; } = ""OLD""; public int Length { get; set; } = 5; }

public static class Scenario
{
    public static string Run()
    {
        var entity = new Entity();
        new Patch().ToEntity(entity);
        var first = $""{entity.Code}|{entity.Length}"";
        new Patch { Raw = ""abc"" }.ToEntity(entity);
        return $""{first} / {entity.Code}|{entity.Length}"";
    }
}
");

        Assert.Equal("OLD|0 / ABC|3", output);
    }

    [Fact]
    public void MapDefault_WinsOverSkip_AndReportsAM036()
    {
        var source = @"
using AnvilMap;

namespace Sample;

[MapTo(typeof(Entity), SkipNullSourceValues = true)]
[MapDefault(typeof(Entity), nameof(Entity.Name), ""n/a"")]
public sealed class Patch { public string? Name { get; set; } public string? Note { get; set; } }
public sealed class Entity { public string Name { get; set; } = ""old""; public string Note { get; set; } = ""old""; }

public static class Scenario
{
    public static string Run()
    {
        var entity = new Entity();
        new Patch().ToEntity(entity);
        return $""{entity.Name}|{entity.Note}"";
    }
}
";
        var result = GeneratorTestHelper.Run(source);

        Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM036" && d.GetMessage().Contains("'Name'"));
        Assert.Equal("n/a|old", Run(source));
    }

    [Fact]
    public void CombinesWithConditionsNestedInPlaceAndKeyedCollections()
    {
        var output = Run(@"
using System.Collections.Generic;
using AnvilMap;

namespace Sample;

[MapTo(typeof(Rule))]
public sealed class RuleDto { public int Id { get; set; } public string Name { get; set; } = """"; }
public sealed class Rule { public int Id { get; set; } public string Name { get; set; } = """"; }

[MapTo(typeof(Owner))]
public sealed class OwnerDto { public string Name { get; set; } = """"; }
public sealed class Owner { public string Name { get; set; } = """"; }

[MapTo(typeof(Dialplan), SkipNullSourceValues = true, UpdateNestedInPlace = true)]
[MapCollectionKey(typeof(Dialplan), nameof(Dialplan.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
[MapCondition(typeof(Dialplan), nameof(Dialplan.Name), nameof(CanRename))]
public sealed class DialplanPatch
{
    public string? Name { get; set; }
    public OwnerDto? Owner { get; set; }
    public List<RuleDto>? Rules { get; set; }
    public static bool CanRename(DialplanPatch source) => source.Name != ""locked"";
}
public sealed class Dialplan
{
    public string Name { get; set; } = ""main"";
    public Owner Owner { get; set; } = new() { Name = ""ada"" };
    public List<Rule> Rules { get; set; } = new() { new Rule { Id = 1, Name = ""r1"" } };
}

public static class Scenario
{
    public static string Run()
    {
        var plan = new Dialplan();
        var owner = plan.Owner;
        var rule = plan.Rules[0];

        new DialplanPatch().ToDialplan(plan);
        var nulls = $""{plan.Name}|{ReferenceEquals(plan.Owner, owner)}:{owner.Name}|{plan.Rules.Count}"";

        new DialplanPatch { Name = ""locked"" }.ToDialplan(plan);
        var locked = plan.Name;

        new DialplanPatch
        {
            Name = ""next"",
            Owner = new OwnerDto { Name = ""bob"" },
            Rules = new List<RuleDto> { new RuleDto { Id = 1, Name = ""r1b"" } },
        }.ToDialplan(plan);

        return $""{nulls} / {locked} / {plan.Name}|{ReferenceEquals(plan.Owner, owner)}:{owner.Name}|{ReferenceEquals(plan.Rules[0], rule)}:{rule.Name}"";
    }
}
");

        Assert.Equal("main|True:ada|1 / main / next|True:bob|True:r1b", output);
    }

    [Fact]
    public void GeneratedGuards_CompileForCSharp73Consumers()
    {
        var source = @"
using System.Collections.Generic;
using AnvilMap;

namespace Sample
{
    [MapTo(typeof(Customer), SkipNullSourceValues = true)]
    public sealed class CustomerPatch
    {
        public string Name { get; set; }
        public int? Age { get; set; }
        public List<string> Tags { get; set; }
    }

    public sealed class Customer
    {
        public string Name { get; set; }
        public int? Age { get; set; }
        public List<string> Tags { get; set; }
    }
}
";
        var result = GeneratorTestHelper.Run(
            source,
            GeneratorTestHelper.PlatformReferences.Append(MetadataReference.CreateFromFile(typeof(MapToAttribute).Assembly.Location)).ToArray(),
            new CSharpParseOptions(LanguageVersion.CSharp7_3));

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains("if (source.Name != null)", result.GeneratedSource);
        Assert.Contains("if (source.Age != null)", result.GeneratedSource);
    }

    [Fact]
    public void GenerateReverse_CarriesTheOptionOver()
    {
        var result = GeneratorTestHelper.Run(@"
using AnvilMap;

namespace Sample;

[MapTo(typeof(Entity), SkipNullSourceValues = true, GenerateReverse = true)]
public sealed class Patch { public string? Name { get; set; } }
public sealed class Entity { public string? Name { get; set; } }
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Equal(2, CountOccurrences(result.GeneratedSource!, "if (source.Name != null)"));
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;

        for (var index = text.IndexOf(value); index >= 0; index = text.IndexOf(value, index + value.Length))
        {
            count++;
        }

        return count;
    }
}
