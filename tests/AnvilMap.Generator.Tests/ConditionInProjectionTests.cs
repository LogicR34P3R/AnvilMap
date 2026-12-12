namespace AnvilMap.Generator.Tests;

public class ConditionInProjectionTests
{
    private static string Model(string condition, string attributeExtras = ", IncludeInProjection = true", string extraAttributes = "", string extraMembers = "") => $@"
using System.Linq;
using AnvilMap;

namespace Sample;

public sealed class Ctx {{ }}

[MapTo(typeof(PostDto))]
[MapCondition(typeof(PostDto), nameof(PostDto.Body), nameof(IsPublic){attributeExtras})]
{extraAttributes}
public sealed class Post
{{
    public string Body {{ get; set; }} = """";
    public bool Hidden {{ get; set; }}
    {condition}
    {extraMembers}
}}

public sealed class PostDto {{ public string? Body {{ get; set; }} }}
";

    [Fact]
    public void OptedInOneArgCondition_ProjectsAsAConditional()
    {
        var result = GeneratorTestHelper.Run(Model("public static bool IsPublic(Post source) => !source.Hidden;") + @"
public static class Scenario
{
    public static string Run()
    {
        var posts = new[] { new Post { Body = ""a"" }, new Post { Body = ""b"", Hidden = true } };
        return string.Join("","", posts.AsQueryable().ProjectToPostDto().Select(d => d.Body ?? ""null""));
    }
}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id is "AM005" or "AM037");
        Assert.Contains("PostToPostDtoProjection = source => new global::Sample.PostDto { Body = (!(source).Hidden) ? source.Body : default(string)! };", result.GeneratedSource);
        Assert.Equal("a,null", (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod("Run")!.Invoke(null, null)!);
    }

    [Fact]
    public void MapDefault_IsTheFallbackWhenTheConditionIsFalse()
    {
        var result = GeneratorTestHelper.Run(Model(
            "public static bool IsPublic(Post source) => !source.Hidden;",
            extraAttributes: @"[MapDefault(typeof(PostDto), nameof(PostDto.Body), ""(hidden)"")]"));

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains("Body = (!(source).Hidden) ? source.Body ?? \"(hidden)\" : \"(hidden)\" };", result.GeneratedSource);
    }

    [Fact]
    public void WithoutTheOption_ThePropertyIsStillLeftOut()
    {
        var result = GeneratorTestHelper.Run(Model("public static bool IsPublic(Post source) => !source.Hidden;", attributeExtras: ""));

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM005");
        Assert.Contains("PostToPostDtoProjection = source => new global::Sample.PostDto {  };", result.GeneratedSource);
    }

    [Theory]
    [InlineData("public static bool IsPublic(Post source, PostDto? destination) => !source.Hidden;", "takes the destination")]
    [InlineData("public static bool IsPublic(Post source) { var hidden = source.Hidden; return !hidden; }", "isn't a single expression")]
    [InlineData("public static bool IsPublic(Post source) => !Secret(source); private static bool Secret(Post source) => source.Hidden;", "private")]
    public void IneligibleCondition_ReportsAM037AndFallsBackToAM005(string condition, string reason)
    {
        var result = GeneratorTestHelper.Run(Model(condition));

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM037" && d.GetMessage().Contains(reason));
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM005");
        Assert.Contains("new global::Sample.PostDto {  }", result.GeneratedSource);
    }

    [Fact]
    public void ContextTakingCondition_ReportsAM037()
    {
        var result = GeneratorTestHelper.Run(Model("public static bool IsPublic(Post source, Ctx context) => !source.Hidden;")
            .Replace("[MapTo(typeof(PostDto))]", "[MapTo(typeof(PostDto), Context = typeof(Ctx))]"));

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM037" && d.GetMessage().Contains("mapping context"));
    }

    [Fact]
    public void ConvertedAndNestedProperties_CanBeConditionedToo()
    {
        var result = GeneratorTestHelper.Run(@"
using System.Linq;
using AnvilMap;

namespace Sample;

[MapTo(typeof(AuthorDto))]
public sealed class Author { public string Name { get; set; } = """"; }
public sealed class AuthorDto { public string Name { get; set; } = """"; }

[MapTo(typeof(PostDto))]
[MapUsing(typeof(PostDto), nameof(PostDto.Title), nameof(ToTitle))]
[MapCondition(typeof(PostDto), nameof(PostDto.Title), nameof(IsPublic), IncludeInProjection = true)]
[MapCondition(typeof(PostDto), nameof(PostDto.Author), nameof(IsPublic), IncludeInProjection = true)]
public sealed class Post
{
    public string Raw { get; set; } = """";
    public bool Hidden { get; set; }
    public Author Author { get; set; } = new();
    public static string ToTitle(Post source) => source.Raw.ToUpper();
    public static bool IsPublic(Post source) => !source.Hidden;
}
public sealed class PostDto { public string? Title { get; set; } public AuthorDto? Author { get; set; } }

public static class Scenario
{
    public static string Run()
    {
        var posts = new[] { new Post { Raw = ""a"", Author = new Author { Name = ""ada"" } }, new Post { Raw = ""b"", Hidden = true } };
        return string.Join("","", posts.AsQueryable().ProjectToPostDto().Select(d => (d.Title ?? ""-"") + "":"" + (d.Author == null ? ""-"" : d.Author.Name)));
    }
}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains("Title = (!(source).Hidden) ? global::Sample.Post.ToTitle(source) : default(string)!", result.GeneratedSource);
        Assert.Contains("Author = (!(source).Hidden) ? new global::Sample.AuthorDto { Name = source.Author.Name } : default(global::Sample.AuthorDto)!", result.GeneratedSource);
        Assert.Equal("A:ada,-:-", (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod("Run")!.Invoke(null, null)!);
    }
}
