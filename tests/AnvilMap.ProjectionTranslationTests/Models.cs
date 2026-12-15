namespace AnvilMap.ProjectionTranslationTests;

[MapTo(typeof(AnimalDto))]
[MapInclude(typeof(AnimalDto), typeof(Dog), typeof(DogDto))]
[MapInclude(typeof(AnimalDto), typeof(Cat), typeof(CatDto))]
public class Animal
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int? OwnerId { get; set; }
}

[MapTo(typeof(DogDto))]
[MapInclude(typeof(DogDto), typeof(Puppy), typeof(PuppyDto))]
public class Dog : Animal
{
    public string Breed { get; set; } = "";
}

[MapTo(typeof(PuppyDto))]
public class Puppy : Dog
{
    public int AgeWeeks { get; set; }
}

[MapTo(typeof(CatDto))]
public class Cat : Animal
{
    public bool IsIndoor { get; set; }
}

public class AnimalDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public class DogDto : AnimalDto
{
    public string Breed { get; set; } = "";
}

public class PuppyDto : DogDto
{
    public int AgeWeeks { get; set; }
}

public class CatDto : AnimalDto
{
    public bool IsIndoor { get; set; }
}

[MapTo(typeof(OwnerDto))]
public class Owner
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int FavoriteId { get; set; }
    public Animal Favorite { get; set; } = null!;
    public List<Animal> Pets { get; set; } = new();
}

public class OwnerDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public AnimalDto Favorite { get; set; } = null!;
    public List<AnimalDto> Pets { get; set; } = new();
}

[MapTo(typeof(VehicleDto))]
[MapInclude(typeof(VehicleDto), typeof(Car), typeof(CarDto))]
[MapInclude(typeof(VehicleDto), typeof(Truck), typeof(TruckDto))]
public class Vehicle
{
    public int Id { get; set; }
    public string Plate { get; set; } = "";
    public int? GarageId { get; set; }
}

[MapTo(typeof(CarDto))]
public class Car : Vehicle
{
    public int Seats { get; set; }
}

[MapTo(typeof(TruckDto))]
public class Truck : Vehicle
{
    public double PayloadTons { get; set; }
}

public class VehicleDto
{
    public int Id { get; set; }
    public string Plate { get; set; } = "";
}

public class CarDto : VehicleDto
{
    public int Seats { get; set; }
}

public class TruckDto : VehicleDto
{
    public double PayloadTons { get; set; }
}

[MapTo(typeof(GarageDto))]
public class Garage
{
    public int Id { get; set; }
    public List<Vehicle> Vehicles { get; set; } = new();
}

public class GarageDto
{
    public int Id { get; set; }
    public List<VehicleDto> Vehicles { get; set; } = new();
}

[MapTo(typeof(ArticleDto))]
[MapCondition(typeof(ArticleDto), nameof(ArticleDto.Body), nameof(IsPublished), IncludeInProjection = true)]
[MapCondition(typeof(ArticleDto), nameof(ArticleDto.Summary), nameof(IsPublished), IncludeInProjection = true)]
[MapDefault(typeof(ArticleDto), nameof(ArticleDto.Summary), "(draft)")]
public class Article
{
    public int Id { get; set; }
    public string Body { get; set; } = "";
    public string? Summary { get; set; }
    public bool Published { get; set; }

    public static bool IsPublished(Article source) => source.Published && source.Body != "";
}

public class ArticleDto
{
    public string? Body { get; set; }
    public string Summary { get; set; } = "";
}

public enum StepKind
{
    Plain,
    Menu,
    Transfer,
}

[MapTo(typeof(StepDto))]
[MapIncludeWhen(typeof(StepDto), typeof(MenuStepDto), nameof(IsMenu), InlineInProjection = true)]
[MapIncludeWhen(typeof(StepDto), typeof(TransferStepDto), nameof(IsTransfer), InlineInProjection = true)]
[MapTo(typeof(MenuStepDto))]
[MapTo(typeof(TransferStepDto))]
public class Step
{
    public int Id { get; set; }
    public StepKind Kind { get; set; }
    public string Name { get; set; } = "";
    public string Prompt { get; set; } = "";
    public string Target { get; set; } = "";

    public static bool IsMenu(Step step) => step.Kind == StepKind.Menu;

    public static bool IsTransfer(Step step) => step.Kind == StepKind.Transfer && step.Target != "";
}

public class StepDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public sealed class MenuStepDto : StepDto
{
    public string Prompt { get; set; } = "";
}

public sealed class TransferStepDto : StepDto
{
    public string Target { get; set; } = "";
}
