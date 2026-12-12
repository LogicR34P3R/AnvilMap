namespace AnvilMap.Generator.Tests;

public class InheritConfigurationTests
{
    private static string Run(string source)
    {
        var result = GeneratorTestHelper.Run(source);
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);

        return (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod("Run")!.Invoke(null, null)!;
    }

    private static string Hierarchy(bool inherit, string dogAttributes = "", string extraDogMembers = "") => $@"
using AnvilMap;

namespace Sample;

[MapTo(typeof(AnimalDto))]
[MapInclude(typeof(AnimalDto), typeof(Dog), typeof(DogDto){(inherit ? ", InheritConfiguration = true" : "")})]
[MapProperty(typeof(AnimalDto), nameof(Animal.Nickname), nameof(AnimalDto.DisplayName))]
[MapUsing(typeof(AnimalDto), nameof(AnimalDto.Owner), nameof(ResolveOwner))]
[MapCondition(typeof(AnimalDto), nameof(AnimalDto.Weight), nameof(HasWeight))]
[MapDefault(typeof(AnimalDto), nameof(AnimalDto.Color), ""unknown"")]
public class Animal
{{
    public string Nickname {{ get; set; }} = """";
    public int OwnerId {{ get; set; }}
    public int Weight {{ get; set; }}
    public string? Color {{ get; set; }}
    public string Secret {{ get; set; }} = ""secret"";
    public static string ResolveOwner(Animal source) => ""owner"" + source.OwnerId;
    public static bool HasWeight(Animal source, AnimalDto? destination) => source.Weight > 0;
}}

[MapTo(typeof(DogDto))]
{dogAttributes}
public class Dog : Animal
{{
    public bool Barks {{ get; set; }}
{extraDogMembers}
}}

public class AnimalDto
{{
    public string DisplayName {{ get; set; }} = """";
    public string Owner {{ get; set; }} = """";
    public int Weight {{ get; set; }} = -1;
    public string Color {{ get; set; }} = """";
    [MapIgnore(typeof(Animal))]
    public string Secret {{ get; set; }} = ""hidden"";
}}

public class DogDto : AnimalDto {{ public bool Barks {{ get; set; }} }}
";

    private const string Scenario = @"
public static class Scenario
{
    public static string Run()
    {
        Animal animal = new Dog { Nickname = ""rex"", OwnerId = 7, Weight = 0, Barks = true };
        var dto = (DogDto)animal.ToAnimalDto();
        return $""{dto.DisplayName}|{dto.Owner}|{dto.Weight}|{dto.Color}|{dto.Secret}|{dto.Barks}"";
    }
}
";

    [Fact]
    public void DerivedMapping_InheritsEveryKindOfBaseConfiguration()
    {
        Assert.Equal("rex|owner7|-1|unknown|hidden|True", Run(Hierarchy(inherit: true) + Scenario));
    }

    [Fact]
    public void WithoutTheOption_DerivedMappingStaysIndependent()
    {
        var result = GeneratorTestHelper.Run(Hierarchy(inherit: false) + Scenario);

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM001" && d.GetMessage().Contains("'Owner'"));
        Assert.Equal("||0||secret|True", (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod("Run")!.Invoke(null, null)!);
    }

    [Fact]
    public void DerivedConfiguration_ReplacesTheBasesForThatPropertyOnly()
    {
        var output = Run(Hierarchy(
            inherit: true,
            dogAttributes: @"
[MapUsing(typeof(DogDto), nameof(DogDto.Weight), nameof(DogWeight))]
[MapProperty(typeof(DogDto), nameof(Dog.Secret), nameof(DogDto.Secret))]",
            extraDogMembers: "    public static int DogWeight(Dog source) => 99;") + Scenario);

        Assert.Equal("rex|owner7|99|unknown|secret|True", output);
    }

    [Fact]
    public void ConfigurationIsInheritedDownAChainOfIncludes()
    {
        var output = Run(@"
using AnvilMap;

namespace Sample;

[MapTo(typeof(AnimalDto))]
[MapInclude(typeof(AnimalDto), typeof(Dog), typeof(DogDto), InheritConfiguration = true)]
[MapUsing(typeof(AnimalDto), nameof(AnimalDto.Label), nameof(ToLabel))]
public class Animal
{
    public string Name { get; set; } = """";
    public static string ToLabel(Animal source) => ""animal:"" + source.Name;
}

[MapTo(typeof(DogDto))]
[MapInclude(typeof(DogDto), typeof(Puppy), typeof(PuppyDto), InheritConfiguration = true)]
[MapDefault(typeof(DogDto), nameof(DogDto.Breed), ""mixed"")]
public class Dog : Animal { public string? Breed { get; set; } }

[MapTo(typeof(PuppyDto))]
public class Puppy : Dog { public int AgeWeeks { get; set; } }

public class AnimalDto { public string Label { get; set; } = """"; }
public class DogDto : AnimalDto { public string Breed { get; set; } = """"; }
public class PuppyDto : DogDto { public int AgeWeeks { get; set; } }

public static class Scenario
{
    public static string Run()
    {
        var puppy = new Puppy { Name = ""bit"", AgeWeeks = 6 }.ToPuppyDto();
        var viaBase = (PuppyDto)((Animal)new Puppy { Name = ""bob"" }).ToAnimalDto();
        return $""{puppy.Label}|{puppy.Breed}|{puppy.AgeWeeks} / {viaBase.Label}|{viaBase.Breed}"";
    }
}
");

        Assert.Equal("animal:bit|mixed|6 / animal:bob|mixed", output);
    }

    [Fact]
    public void MapFromDeclaredBase_LooksUpInheritedMethodsOnItsOwnHost()
    {
        var output = Run(@"
using AnvilMap;

namespace Sample;

public class Animal { public string Name { get; set; } = """"; }
public class Dog : Animal { }

[MapFrom(typeof(Animal))]
[MapInclude(typeof(Animal), typeof(Dog), typeof(DogDto), InheritConfiguration = true)]
[MapUsing(typeof(Animal), nameof(Label), nameof(ToLabel))]
public class AnimalDto
{
    public string Label { get; set; } = """";
    public static string ToLabel(Animal source) => ""from-dto:"" + source.Name;
}

[MapFrom(typeof(Dog))]
public class DogDto : AnimalDto { }

public static class Scenario
{
    public static string Run() => new Dog { Name = ""rex"" }.ToDogDto().Label;
}
");

        Assert.Equal("from-dto:rex", output);
    }

    [Fact]
    public void InheritedConverterAndCondition_CanTakeTheMappingContext()
    {
        var output = Run(@"
using AnvilMap;

namespace Sample;

public sealed class Ctx { public string Prefix { get; set; } = ""ctx:""; }

[MapTo(typeof(AnimalDto), Context = typeof(Ctx))]
[MapInclude(typeof(AnimalDto), typeof(Dog), typeof(DogDto), InheritConfiguration = true)]
[MapUsing(typeof(AnimalDto), nameof(AnimalDto.Label), nameof(ToLabel))]
[MapCondition(typeof(AnimalDto), nameof(AnimalDto.Name), nameof(CanName))]
public class Animal
{
    public string Name { get; set; } = """";
    public static string ToLabel(Animal source, Ctx context) => context.Prefix + source.Name;
    public static bool CanName(Animal source, Ctx context) => context.Prefix != ""skip"";
}

[MapTo(typeof(DogDto), Context = typeof(Ctx))]
public class Dog : Animal { }

public class AnimalDto { public string Label { get; set; } = """"; public string Name { get; set; } = ""none""; }
public class DogDto : AnimalDto { }

public static class Scenario
{
    public static string Run()
    {
        var first = ((Animal)new Dog { Name = ""rex"" }).ToAnimalDto(new Ctx());
        var second = new Dog { Name = ""max"" }.ToDogDto(new Ctx { Prefix = ""skip"" });
        return $""{first.Label}|{first.Name} / {second.Label}|{second.Name}"";
    }
}
");

        Assert.Equal("ctx:rex|rex / skipmax|none", output);
    }
}
