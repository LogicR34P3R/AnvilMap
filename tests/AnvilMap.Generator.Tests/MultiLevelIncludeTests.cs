namespace AnvilMap.Generator.Tests;

public class MultiLevelIncludeTests
{
    private static string Run(string source)
    {
        var result = GeneratorTestHelper.Run(source);
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);

        return (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod("Run")!.Invoke(null, null)!;
    }

    private const string Types = @"
using AnvilMap;

namespace Sample;

public class AnimalDto { public string Name { get; set; } = """"; }
public class DogDto : AnimalDto { public string Breed { get; set; } = """"; }
public class PuppyDto : DogDto { public int AgeWeeks { get; set; } }
";

    [Fact]
    public void BaseNamingSeveralLevels_OrdersSwitchArmsMostDerivedFirst()
    {
        var source = Types + @"
[MapTo(typeof(AnimalDto))]
[MapInclude(typeof(AnimalDto), typeof(Dog), typeof(DogDto))]
[MapInclude(typeof(AnimalDto), typeof(Puppy), typeof(PuppyDto))]
public class Animal { public string Name { get; set; } = """"; }

[MapTo(typeof(DogDto))]
public class Dog : Animal { public string Breed { get; set; } = """"; }

[MapTo(typeof(PuppyDto))]
public class Puppy : Dog { public int AgeWeeks { get; set; } }

public static class Scenario
{
    public static string Run()
    {
        Animal[] animals = { new Animal(), new Dog(), new Puppy { AgeWeeks = 3 } };
        return string.Join(""|"", System.Linq.Enumerable.Select(animals, a => a.ToAnimalDto().GetType().Name));
    }
}
";
        var result = GeneratorTestHelper.Run(source);
        var generated = result.GeneratedSource!;

        Assert.True(generated.IndexOf("Puppy d => d.ToPuppyDto()") < generated.IndexOf("Dog d => d.ToDogDto()"));
        Assert.Equal("AnimalDto|DogDto|PuppyDto", Run(source));
    }

    [Fact]
    public void ChainedIncludes_DispatchThroughEveryLevel_IncludingTheGenericDispatcher()
    {
        var output = Run(Types + @"
[MapTo(typeof(AnimalDto))]
[MapInclude(typeof(AnimalDto), typeof(Dog), typeof(DogDto))]
public class Animal { public string Name { get; set; } = """"; }

[MapTo(typeof(DogDto))]
[MapInclude(typeof(DogDto), typeof(Puppy), typeof(PuppyDto))]
public class Dog : Animal { public string Breed { get; set; } = """"; }

[MapTo(typeof(PuppyDto))]
[MapInclude(typeof(PuppyDto), typeof(Newborn), typeof(NewbornDto))]
public class Puppy : Dog { public int AgeWeeks { get; set; } }

[MapTo(typeof(NewbornDto))]
public sealed class Newborn : Puppy { }
public sealed class NewbornDto : PuppyDto { }

public static class Scenario
{
    public static string Run()
    {
        Animal puppy = new Puppy { Name = ""bit"", AgeWeeks = 4 };
        object newborn = new Newborn();
        var direct = puppy.ToAnimalDto();
        System.Func<object, AnimalDto> toAnimal = GeneratedMappings.Map<AnimalDto>;
        System.Func<object, DogDto> toDog = GeneratedMappings.Map<DogDto>;
        System.Func<Animal, AnimalDto> typedToAnimal = GeneratedMappings.Map<Animal, AnimalDto>;
        System.Func<object, AnimalDto> serviceToAnimal = new AnvilMapService().Map<AnimalDto>;
        var generic = toAnimal(puppy);
        var typed = typedToAnimal(puppy);
        var deepest = toAnimal(newborn);
        var viaDog = toDog(newborn);
        var service = serviceToAnimal(puppy);
        return $""{direct.GetType().Name}|{generic.GetType().Name}:{((PuppyDto)generic).AgeWeeks}|{typed.GetType().Name}|{deepest.GetType().Name}|{viaDog.GetType().Name}|{service.GetType().Name}"";
    }
}
");

        Assert.Equal("PuppyDto|PuppyDto:4|PuppyDto|NewbornDto|NewbornDto|PuppyDto", output);
    }

    [Fact]
    public void InheritConfiguration_WorksAcrossLevels_NearestBaseWinning()
    {
        var output = Run(Types + @"
[MapTo(typeof(AnimalDto))]
[MapInclude(typeof(AnimalDto), typeof(Puppy), typeof(PuppyDto), InheritConfiguration = true)]
[MapUsing(typeof(AnimalDto), nameof(AnimalDto.Name), nameof(AnimalName))]
public class Animal
{
    public string Name { get; set; } = """";
    public static string AnimalName(Animal source) => ""animal:"" + source.Name;
}

[MapTo(typeof(DogDto))]
[MapInclude(typeof(DogDto), typeof(Puppy), typeof(PuppyDto), InheritConfiguration = true)]
[MapDefault(typeof(DogDto), nameof(DogDto.Breed), ""mixed"")]
public class Dog : Animal { public string? Breed { get; set; } }

[MapTo(typeof(PuppyDto))]
public class Puppy : Dog { public int AgeWeeks { get; set; } }

public static class Scenario
{
    public static string Run()
    {
        var dto = new Puppy { Name = ""bit"" }.ToPuppyDto();
        return $""{dto.Name}|{dto.Breed}"";
    }
}
");

        Assert.Equal("animal:bit|mixed", output);
    }

    [Fact]
    public void NearerBaseConfiguration_OverridesAFartherOne()
    {
        var output = Run(Types + @"
[MapTo(typeof(AnimalDto))]
[MapInclude(typeof(AnimalDto), typeof(Puppy), typeof(PuppyDto), InheritConfiguration = true)]
[MapUsing(typeof(AnimalDto), nameof(AnimalDto.Name), nameof(AnimalName))]
public class Animal
{
    public string Name { get; set; } = """";
    public static string AnimalName(Animal source) => ""animal"";
}

[MapTo(typeof(DogDto))]
[MapInclude(typeof(DogDto), typeof(Puppy), typeof(PuppyDto), InheritConfiguration = true)]
[MapUsing(typeof(DogDto), nameof(DogDto.Name), nameof(DogName))]
public class Dog : Animal
{
    public string Breed { get; set; } = """";
    public static string DogName(Dog source) => ""dog"";
}

[MapTo(typeof(PuppyDto))]
public class Puppy : Dog { public int AgeWeeks { get; set; } }

public static class Scenario
{
    public static string Run() => new Puppy().ToPuppyDto().Name;
}
");

        Assert.Equal("dog", output);
    }
}
