namespace AnvilMap.Generator.Tests;

public class ProjectionFieldNamingTests
{
    [Fact]
    public void SameSimpleNameInDifferentNamespaces_WithGenerateReverse_GetsQualifiedProjectionFields()
    {
        var result = GeneratorTestHelper.Run(@"
using System.Linq;
using AnvilMap;

namespace Domain
{
    [MapTo(typeof(Data.BoardNote), GenerateReverse = true)]
    public sealed class BoardNote { public string Target { get; set; } = """"; }
}

namespace Data
{
    public sealed class BoardNote { public string Target { get; set; } = """"; }
}

namespace Sample
{
    public static class Scenario
    {
        public static string Run()
        {
            var domain = new Domain.BoardNote { Target = ""a"" };
            var data = new Data.BoardNote { Target = ""b"" };
            var forward = GeneratedMappings.Domain_BoardNoteToData_BoardNoteProjection.Compile()(domain);
            var reverse = GeneratedMappings.Data_BoardNoteToDomain_BoardNoteProjection.Compile()(data);
            return $""{domain.ToBoardNote().Target}|{data.ToBoardNote().Target}|{forward.Target}|{reverse.Target}"";
        }
    }
}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);
        var output = (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod("Run")!.Invoke(null, null)!;
        Assert.Equal("a|b|a|b", output);
        Assert.DoesNotContain("BoardNoteToBoardNoteProjection", result.GeneratedSource);
    }

    [Fact]
    public void UniqueSimpleNames_KeepUnqualifiedProjectionFieldNames()
    {
        var result = GeneratorTestHelper.Run(@"
using AnvilMap;

namespace Sample;

[MapTo(typeof(PostDto), GenerateReverse = true)]
public sealed class Post { public int Id { get; set; } }
public sealed class PostDto { public int Id { get; set; } }
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains("PostToPostDtoProjection =", result.GeneratedSource);
        Assert.Contains("PostDtoToPostProjection =", result.GeneratedSource);
    }
}
