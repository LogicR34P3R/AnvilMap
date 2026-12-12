namespace AnvilMap.Generator.Tests;

public class MapBetweenTests
{
    private static string Run(string source)
    {
        var result = GeneratorTestHelper.Run(source);
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);

        return (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod("Run")!.Invoke(null, null)!;
    }

    private const string PlainTypes = @"
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

public sealed class Address { public string City { get; set; } = """"; }
public sealed class AddressDto { public string City { get; set; } = """"; }

public sealed class Dialplan
{
    public int OwnerId { get; set; }
    public string Name { get; set; } = """";
    public string? Note { get; set; }
    public bool Locked { get; set; }
    public string AuditTrail { get; set; } = ""audit"";
    public Address Address { get; set; } = new();
}

public sealed class DialplanDto
{
    public string Owner { get; set; } = """";
    public string Label { get; set; } = """";
    public string Note { get; set; } = """";
    public string Status { get; set; } = ""unset"";
    public string AuditTrail { get; set; } = ""kept"";
    public AddressDto Address { get; set; } = new();
}
";

    [Fact]
    public void ConfigurationClass_MapsTypesThatCarryNoAttributes()
    {
        var output = Run(PlainTypes + @"
public static class DialplanMappings
{
    [MapBetween(typeof(Address), typeof(AddressDto))]
    internal static class AddressMap { }

    [MapBetween(typeof(Dialplan), typeof(DialplanDto))]
    [MapProperty(typeof(DialplanDto), nameof(Dialplan.Name), nameof(DialplanDto.Label))]
    [MapUsing(typeof(DialplanDto), nameof(DialplanDto.Owner), nameof(ResolveOwner))]
    [MapUsing(typeof(DialplanDto), nameof(DialplanDto.Status), nameof(ToStatus))]
    [MapCondition(typeof(DialplanDto), nameof(DialplanDto.Status), nameof(IsUnlocked))]
    [MapDefault(typeof(DialplanDto), nameof(DialplanDto.Note), ""none"")]
    [MapIgnoreProperty(typeof(DialplanDto), nameof(DialplanDto.AuditTrail))]
    internal static class DialplanMap
    {
        internal static string ResolveOwner(Dialplan source) => ""owner"" + source.OwnerId;
        internal static string ToStatus(Dialplan source) => ""open"";
        internal static bool IsUnlocked(Dialplan source) => !source.Locked;
    }
}

public static class Scenario
{
    public static string Run()
    {
        var open = new Dialplan { OwnerId = 7, Name = ""main"", Address = new Address { City = ""rome"" } }.ToDialplanDto();
        var locked = new Dialplan { Locked = true }.ToDialplanDto();
        return $""{open.Owner}|{open.Label}|{open.Note}|{open.Status}|{open.AuditTrail}|{open.Address.City} / {locked.Status}"";
    }
}
");

        Assert.Equal("owner7|main|none|open|kept|rome / unset", output);
    }

    [Fact]
    public void GeneratedCode_QualifiesNestedConfigurationClassMethods_AndKeepsEverySurface()
    {
        var result = GeneratorTestHelper.Run(PlainTypes + @"
public static class DialplanMappings
{
    [MapBetween(typeof(Address), typeof(AddressDto), GenerateReverse = true)]
    internal static class AddressMap { }

    [MapBetween(typeof(Dialplan), typeof(DialplanDto))]
    [MapUsing(typeof(DialplanDto), nameof(DialplanDto.Owner), nameof(ResolveOwner))]
    internal static class DialplanMap
    {
        internal static string ResolveOwner(Dialplan source) => """";
    }
}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains("destination.Owner = global::Sample.DialplanMappings.DialplanMap.ResolveOwner(source);", result.GeneratedSource);
        Assert.Contains("ToAddress(this global::Sample.AddressDto source)", result.GeneratedSource);
        Assert.Contains("ProjectToDialplanDto(this IQueryable<global::Sample.Dialplan> source)", result.GeneratedSource);
        Assert.Contains("[(typeof(global::Sample.Dialplan), typeof(global::Sample.DialplanDto))]", result.GeneratedSource);
    }

    [Theory]
    [InlineData("private static string ResolveOwner(Dialplan source) => \"\";", "internal static class DialplanMap")]
    [InlineData("internal static string ResolveOwner(Dialplan source) => \"\";", "private static class DialplanMap")]
    public void InaccessibleMethod_ReportsAM038AndSkipsTheProperty(string method, string classDeclaration)
    {
        var result = GeneratorTestHelper.Run(PlainTypes + $@"
public static class DialplanMappings
{{
    [MapBetween(typeof(Address), typeof(AddressDto))]
    internal static class AddressMap {{ }}

    [MapBetween(typeof(Dialplan), typeof(DialplanDto))]
    [MapUsing(typeof(DialplanDto), nameof(DialplanDto.Owner), nameof(ResolveOwner))]
    {classDeclaration}
    {{
        {method}
    }}
}}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result, "AM038");
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM038" && d.GetMessage().Contains("ResolveOwner"));
        Assert.DoesNotContain("destination.Owner =", result.GeneratedSource);
    }

    [Fact]
    public void PrivateConverterOnAMapToHost_ReportsAM038Too()
    {
        var result = GeneratorTestHelper.Run(@"
using AnvilMap;

namespace Sample;

[MapTo(typeof(Dto))]
[MapUsing(typeof(Dto), nameof(Dto.Name), nameof(ToName))]
[MapCondition(typeof(Dto), nameof(Dto.Code), nameof(HasCode))]
public sealed class Entity
{
    public string Code { get; set; } = """";
    private static string ToName(Entity source) => """";
    private static bool HasCode(Entity source) => true;
}
public sealed class Dto { public string Name { get; set; } = """"; public string Code { get; set; } = """"; }
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result, "AM038");
        Assert.Equal(2, result.GeneratorDiagnostics.Count(d => d.Id == "AM038"));
    }

    [Fact]
    public void MapIgnoreProperty_UnknownAndDuplicateNames_AreReported()
    {
        var result = GeneratorTestHelper.Run(PlainTypes + @"
[MapBetween(typeof(Address), typeof(AddressDto))]
[MapIgnoreProperty(typeof(AddressDto), ""Town"")]
[MapIgnoreProperty(typeof(AddressDto), nameof(AddressDto.City))]
[MapIgnoreProperty(typeof(AddressDto), nameof(AddressDto.City))]
internal static class AddressMap { }
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM039" && d.GetMessage().Contains("'Town'"));
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM017" && d.GetMessage().Contains("City"));
        Assert.DoesNotContain("destination.City =", result.GeneratedSource);
    }

    [Fact]
    public void MapIgnoreProperty_WorksAlongsideMapToAndMapFrom()
    {
        var output = Run(@"
using AnvilMap;

namespace Sample;

[MapTo(typeof(Dto))]
[MapIgnoreProperty(typeof(Dto), nameof(Dto.Secret))]
public sealed class Entity { public string Name { get; set; } = """"; public string Secret { get; set; } = ""s""; }

[MapFrom(typeof(Entity))]
[MapIgnoreProperty(typeof(Entity), nameof(Summary.Name))]
public sealed class Summary { public string Name { get; set; } = ""kept""; public string Secret { get; set; } = """"; }

public sealed class Dto { public string Name { get; set; } = """"; public string Secret { get; set; } = ""kept""; }

public static class Scenario
{
    public static string Run()
    {
        var entity = new Entity { Name = ""n"" };
        var dto = entity.ToDto();
        var summary = entity.ToSummary();
        return $""{dto.Name}|{dto.Secret} / {summary.Name}|{summary.Secret}"";
    }
}
");

        Assert.Equal("n|kept / kept|s", output);
    }

    [Fact]
    public void SamePairDeclaredTwice_ReportsAM011()
    {
        var result = GeneratorTestHelper.Run(@"
using AnvilMap;

namespace Sample;

[MapTo(typeof(Dto))]
public sealed class Entity { public string Name { get; set; } = """"; }
public sealed class Dto { public string Name { get; set; } = """"; }

[MapBetween(typeof(Entity), typeof(Dto))]
internal static class EntityMap { }
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM011");
    }

    [Fact]
    public void ConfigurationClass_SupportsIncludesContextAndKeyedCollections()
    {
        var output = Run(@"
using System.Collections.Generic;
using AnvilMap;

namespace Sample;

public sealed class Ctx { public string Prefix { get; set; } = ""#""; }

public class Animal { public int Id { get; set; } public string Name { get; set; } = """"; }
public class Dog : Animal { public string Breed { get; set; } = """"; }
public class AnimalDto { public int Id { get; set; } public string Label { get; set; } = """"; }
public class DogDto : AnimalDto { public string Breed { get; set; } = """"; }

public sealed class Shelter { public List<Animal> Animals { get; set; } = new(); }
public sealed class ShelterDto { public List<AnimalDto> Animals { get; set; } = new(); }

public static class ShelterMappings
{
    [MapBetween(typeof(Animal), typeof(AnimalDto), Context = typeof(Ctx))]
    [MapInclude(typeof(AnimalDto), typeof(Dog), typeof(DogDto), InheritConfiguration = true)]
    [MapUsing(typeof(AnimalDto), nameof(AnimalDto.Label), nameof(ToLabel))]
    internal static class AnimalMap
    {
        internal static string ToLabel(Animal source, Ctx context) => context.Prefix + source.Name;
    }

    [MapBetween(typeof(Dog), typeof(DogDto), Context = typeof(Ctx))]
    internal static class DogMap { }

    [MapBetween(typeof(Shelter), typeof(ShelterDto), Context = typeof(Ctx))]
    internal static class ShelterMap { }
}

public static class Scenario
{
    public static string Run()
    {
        var shelter = new Shelter { Animals = { new Animal { Id = 1, Name = ""a"" }, new Dog { Id = 2, Name = ""d"", Breed = ""lab"" } } };
        var dto = shelter.ToShelterDto(new Ctx());
        return string.Join("","", dto.Animals.ConvertAll(a => a is DogDto dog ? $""{dog.Label}:{dog.Breed}"" : a.Label));
    }
}
");

        Assert.Equal("#a,#d:lab", output);
    }
}
