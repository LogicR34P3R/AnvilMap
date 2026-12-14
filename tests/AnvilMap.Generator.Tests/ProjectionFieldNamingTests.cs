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
    [MapTo(typeof(Data.DialplanBusyStep), GenerateReverse = true)]
    public sealed class DialplanBusyStep { public string Target { get; set; } = """"; }
}

namespace Data
{
    public sealed class DialplanBusyStep { public string Target { get; set; } = """"; }
}

namespace Sample
{
    public static class Scenario
    {
        public static string Run()
        {
            var domain = new Domain.DialplanBusyStep { Target = ""a"" };
            var data = new Data.DialplanBusyStep { Target = ""b"" };
            var forward = GeneratedMappings.Domain_DialplanBusyStepToData_DialplanBusyStepProjection.Compile()(domain);
            var reverse = GeneratedMappings.Data_DialplanBusyStepToDomain_DialplanBusyStepProjection.Compile()(data);
            return $""{domain.ToDialplanBusyStep().Target}|{data.ToDialplanBusyStep().Target}|{forward.Target}|{reverse.Target}"";
        }
    }
}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);
        var output = (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod("Run")!.Invoke(null, null)!;
        Assert.Equal("a|b|a|b", output);
        Assert.DoesNotContain("DialplanBusyStepToDialplanBusyStepProjection", result.GeneratedSource);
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
