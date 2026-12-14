using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator.Tests;

public class PolymorphicTreeUpdateTests
{
    private const string Source = @"
using System;
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

public interface IBlockModel
{
    int Id { get; }
    string Name { get; }
}

public sealed class TextBlockModel : IBlockModel
{
    public int Id { get; set; }
    public string Name { get; set; } = """";
    public string Text { get; set; } = """";
}

public sealed class AssetBlockModel : IBlockModel
{
    public int Id { get; set; }
    public string Name { get; set; } = """";
    public int AssetId { get; set; }
}

public sealed class SwitchBlockModel : IBlockModel
{
    public int Id { get; set; }
    public string Name { get; set; } = """";
    public List<IBranchModel> Branches { get; set; } = new();
}

public interface IBranchModel
{
    int Id { get; }
    string Label { get; }
    PageModel Page { get; }
}

public sealed class RangeBranchModel : IBranchModel
{
    public int Id { get; set; }
    public string Label { get; set; } = """";
    public PageModel Page { get; set; } = new();
    public IList<string> Hours { get; set; } = new List<string>();
}

public sealed class KeyBranchModel : IBranchModel
{
    public int Id { get; set; }
    public string Label { get; set; } = """";
    public PageModel Page { get; set; } = new();
    public int Key { get; set; }
    public List<int> TagIds { get; set; } = new();
}

public sealed class PageModel
{
    public int Id { get; set; }
    public List<IBlockModel> Blocks { get; set; } = new();
}

public sealed class Asset
{
    public int Id { get; set; }
    public string Title { get; set; } = """";
}

public sealed class Page
{
    public int Id { get; set; }
    public List<Block> Blocks { get; set; } = new();
}

public abstract class Block
{
    public int Id { get; set; }
    public string Name { get; set; } = """";
    public int Position { get; set; }
    public int PageId { get; set; }
    public Page? Page { get; set; }
}

public sealed class TextBlock : Block { public string Text { get; set; } = """"; }

public sealed class AssetBlock : Block
{
    public int AssetId { get; set; }
    public Asset? Asset { get; set; }
}

public sealed class SwitchBlock : Block { public List<Branch> Branches { get; set; } = new(); }

public abstract class Branch
{
    public int Id { get; set; }
    public string Label { get; set; } = """";
    public Page Page { get; set; } = new();
}

public sealed class RangeBranch : Branch { public string? Hours { get; set; } }

public sealed class KeyBranch : Branch
{
    public int Key { get; set; }
    public bool IsDefault { get; set; }
    public List<BranchTag> Tags { get; set; } = new();
}

public sealed class BranchTag { public int TagId { get; set; } }

public sealed class EditContext
{
    public Dictionary<int, Asset> Assets { get; } = new();
    public Dictionary<int, Page> Pages { get; } = new();
    public Dictionary<int, Block> Blocks { get; } = new();

    public void Index(Page page)
    {
        Pages.Add(page.Id, page);
        foreach (var block in page.Blocks)
        {
            Blocks.Add(block.Id, block);
            if (block is SwitchBlock switchBlock)
            {
                foreach (var branch in switchBlock.Branches)
                {
                    Index(branch.Page);
                }
            }
        }
    }
}

public static class PageUpdater
{
    public static Page Apply(PageModel source, Page root, EditContext context)
    {
        context.Index(root);
        return Update(source, context);
    }

    public static Page Update(PageModel source, EditContext context)
    {
        var page = source.Id == 0
            ? new Page()
            : context.Pages.Remove(source.Id, out var found) ? found : throw new InvalidOperationException($""No page {source.Id}."");

        page.Blocks.Clear();

        for (var i = 0; i < source.Blocks.Count; i++)
        {
            var sourceBlock = source.Blocks[i];
            var block = sourceBlock.Id == 0
                ? sourceBlock.ToBlock(context)
                : context.Blocks.Remove(sourceBlock.Id, out var existing)
                    ? sourceBlock.ToBlock(existing, context)
                    : throw new InvalidOperationException($""No block {sourceBlock.Id}."");

            block.Position = i;
            block.Page = page;
            block.PageId = page.Id;
            page.Blocks.Add(block);
        }

        return page;
    }
}

public static class EditMaps
{
    [MapBetween(typeof(IBlockModel), typeof(Block), Context = typeof(EditContext))]
    [MapInclude(typeof(Block), typeof(TextBlockModel), typeof(TextBlock), InheritConfiguration = true)]
    [MapInclude(typeof(Block), typeof(AssetBlockModel), typeof(AssetBlock), InheritConfiguration = true)]
    [MapInclude(typeof(Block), typeof(SwitchBlockModel), typeof(SwitchBlock), InheritConfiguration = true)]
    [MapIgnoreProperty(typeof(Block), nameof(Block.Position))]
    [MapIgnoreProperty(typeof(Block), nameof(Block.PageId))]
    [MapIgnoreProperty(typeof(Block), nameof(Block.Page))]
    public static class BlockMap { }

    [MapBetween(typeof(TextBlockModel), typeof(TextBlock))]
    public static class TextBlockMap { }

    [MapBetween(typeof(AssetBlockModel), typeof(AssetBlock), Context = typeof(EditContext))]
    [MapUsing(typeof(AssetBlock), nameof(AssetBlock.Asset), nameof(LoadAsset))]
    public static class AssetBlockMap
    {
        public static Asset LoadAsset(AssetBlockModel source, EditContext context) => context.Assets[source.AssetId];
    }

    [MapBetween(typeof(SwitchBlockModel), typeof(SwitchBlock), Context = typeof(EditContext))]
    [MapCollectionKey(typeof(SwitchBlock), nameof(SwitchBlock.Branches), nameof(IBranchModel.Id), nameof(Branch.Id))]
    public static class SwitchBlockMap { }

    [MapBetween(typeof(IBranchModel), typeof(Branch), Context = typeof(EditContext))]
    [MapInclude(typeof(Branch), typeof(RangeBranchModel), typeof(RangeBranch))]
    [MapInclude(typeof(Branch), typeof(KeyBranchModel), typeof(KeyBranch))]
    public static class BranchMap { }

    [MapBetween(typeof(RangeBranchModel), typeof(RangeBranch), Context = typeof(EditContext))]
    [MapUsing(typeof(RangeBranch), nameof(RangeBranch.Page), nameof(UpdatePage))]
    [MapUsing(typeof(RangeBranch), nameof(RangeBranch.Hours), nameof(JoinHours))]
    public static class RangeBranchMap
    {
        public static Page UpdatePage(RangeBranchModel source, EditContext context) => PageUpdater.Update(source.Page, context);
        public static string? JoinHours(RangeBranchModel source) => source.Hours.Count == 0 ? null : string.Join("","", source.Hours);
    }

    [MapBetween(typeof(KeyBranchModel), typeof(KeyBranch), Context = typeof(EditContext))]
    [MapUsing(typeof(KeyBranch), nameof(KeyBranch.Page), nameof(UpdatePage))]
    [MapUsing(typeof(KeyBranch), nameof(KeyBranch.IsDefault), nameof(IsDefault))]
    [MapUsing(typeof(KeyBranch), nameof(KeyBranch.Tags), nameof(ToTags))]
    public static class KeyBranchMap
    {
        public static Page UpdatePage(KeyBranchModel source, EditContext context) => PageUpdater.Update(source.Page, context);
        public static bool IsDefault(KeyBranchModel source) => source.Key == 0;
        public static List<BranchTag> ToTags(KeyBranchModel source) => source.TagIds.Select(id => new BranchTag { TagId = id }).ToList();
    }

    [MapBetween(typeof(RangeBranch), typeof(RangeBranchModel))]
    [MapUsing(typeof(RangeBranchModel), nameof(RangeBranchModel.Hours), nameof(SplitHours))]
    [MapIgnoreProperty(typeof(RangeBranchModel), nameof(RangeBranchModel.Page))]
    public static class RangeBranchReadMap
    {
        public static IList<string> SplitHours(RangeBranch source) => source.Hours?.Split(',') ?? Array.Empty<string>();
    }
}

public sealed class ViewContext
{
    public Dictionary<int, int> Current { get; } = new();
}

public interface IBlockView { int Id { get; } }
public sealed record TextView(int Id, string Name, string Text) : IBlockView;
public sealed record AssetView(int Id, string Name, string AssetTitle) : IBlockView;
public sealed record SwitchView(int Id, string Name, IReadOnlyList<BranchView> Branches, IReadOnlyList<IBlockView> Fallback, int Current) : IBlockView;
public sealed record BranchView(string Label, IReadOnlyList<IBlockView> Blocks);

public static class ViewMaps
{
    [MapBetween(typeof(Block), typeof(IBlockView), Context = typeof(ViewContext), MethodName = ""ToView"")]
    [MapInclude(typeof(IBlockView), typeof(TextBlock), typeof(TextView))]
    [MapInclude(typeof(IBlockView), typeof(AssetBlock), typeof(AssetView))]
    [MapInclude(typeof(IBlockView), typeof(SwitchBlock), typeof(SwitchView))]
    public static class BlockView { }

    [MapBetween(typeof(TextBlock), typeof(TextView))]
    public static class TextViewMap { }

    [MapBetween(typeof(AssetBlock), typeof(AssetView))]
    public static class AssetViewMap { }

    [MapBetween(typeof(SwitchBlock), typeof(SwitchView), Context = typeof(ViewContext))]
    [MapUsing(typeof(SwitchView), nameof(SwitchView.Branches), nameof(ToBranches))]
    [MapUsing(typeof(SwitchView), nameof(SwitchView.Fallback), nameof(ToFallback))]
    [MapUsing(typeof(SwitchView), nameof(SwitchView.Current), nameof(ToCurrent))]
    public static class SwitchViewMap
    {
        public static IReadOnlyList<BranchView> ToBranches(SwitchBlock source, ViewContext context)
            => source.Branches
                .Where(b => b is not KeyBranch { IsDefault: true })
                .Select(b => new BranchView(b.Label, b.Page.Blocks.Select(x => x.ToView(context)).ToList()))
                .ToList();

        public static IReadOnlyList<IBlockView> ToFallback(SwitchBlock source, ViewContext context)
            => source.Branches.OfType<KeyBranch>().SingleOrDefault(b => b.IsDefault)?.Page.Blocks.Select(x => x.ToView(context)).ToList()
               ?? new List<IBlockView>();

        public static int ToCurrent(SwitchBlock source, ViewContext context) => context.Current[source.Id];
    }
}

public static class Describe
{
    public static string Blocks(IEnumerable<Block> blocks) => string.Join("","", blocks.Select(Block));

    public static string Block(Block block) => block switch
    {
        TextBlock t => $""Text{t.Id}:{t.Text}@{t.Position}/{t.PageId}"",
        AssetBlock a => $""Asset{a.Id}:{a.Asset?.Title}@{a.Position}/{a.PageId}"",
        SwitchBlock s => $""Switch{s.Id}@{s.Position}[{string.Join("";"", s.Branches.Select(Branch))}]"",
        _ => ""?""
    };

    public static string Branch(Branch branch) => branch switch
    {
        RangeBranch r => $""Range{r.Id}:{r.Hours}:({Blocks(r.Page.Blocks)})"",
        KeyBranch k => $""Key{k.Id}:{k.Key}:{k.IsDefault}:{string.Join(""+"", k.Tags.Select(t => t.TagId))}:({Blocks(k.Page.Blocks)})"",
        _ => ""?""
    };

    public static string View(IBlockView view) => view switch
    {
        TextView t => $""TextView:{t.Text}"",
        AssetView a => $""AssetView:{a.AssetTitle}"",
        SwitchView s => $""SwitchView:{s.Current}[{string.Join("";"", s.Branches.Select(b => b.Label + ""="" + string.Join(""+"", b.Blocks.Select(View))))}]fallback={string.Join(""+"", s.Fallback.Select(View))}"",
        _ => ""?""
    };
}

public static class Scenario
{
    private static (Page Root, EditContext Context, Dictionary<string, object> Originals) Existing()
    {
        var context = new EditContext();
        context.Assets.Add(5, new Asset { Id = 5, Title = ""logo"" });
        context.Assets.Add(6, new Asset { Id = 6, Title = ""banner"" });

        var text10 = new TextBlock { Id = 10, Text = ""hello"" };
        var asset20 = new AssetBlock { Id = 20, AssetId = 5, Asset = context.Assets[5] };
        var text21 = new TextBlock { Id = 21, Text = ""removed"" };
        var page2 = new Page { Id = 2, Blocks = { asset20, text21 } };
        var range30 = new RangeBranch { Id = 30, Label = ""day"", Hours = ""9,10"", Page = page2 };
        var page3 = new Page { Id = 3, Blocks = { new TextBlock { Id = 22, Text = ""removed"" } } };
        var key31 = new KeyBranch { Id = 31, Label = ""default"", Key = 0, IsDefault = true, Page = page3 };
        var switch11 = new SwitchBlock { Id = 11, Branches = { range30, key31 } };
        var root = new Page { Id = 1, Blocks = { text10, switch11, new TextBlock { Id = 12, Text = ""removed"" } } };

        var originals = new Dictionary<string, object>
        {
            [""root""] = root, [""text10""] = text10, [""asset20""] = asset20, [""page2""] = page2,
            [""range30""] = range30, [""switch11""] = switch11,
        };

        return (root, context, originals);
    }

    public static string MoveAddRemove()
    {
        var (root, context, originals) = Existing();

        var source = new PageModel
        {
            Id = 1,
            Blocks =
            {
                new SwitchBlockModel
                {
                    Id = 11,
                    Branches =
                    {
                        new RangeBranchModel
                        {
                            Id = 30, Label = ""day"", Hours = { ""8"", ""9"" },
                            Page = new PageModel { Id = 2, Blocks = { new TextBlockModel { Id = 10, Text = ""moved"" }, new AssetBlockModel { Id = 20, AssetId = 6 } } }
                        },
                        new KeyBranchModel
                        {
                            Id = 0, Label = ""five"", Key = 5, TagIds = { 1, 2 },
                            Page = new PageModel { Id = 0, Blocks = { new AssetBlockModel { Id = 0, AssetId = 5 } } }
                        },
                    }
                },
                new TextBlockModel { Id = 0, Text = ""added"" },
            }
        };

        var result = PageUpdater.Apply(source, root, context);
        var switchBlock = (SwitchBlock)result.Blocks[0];
        var range = (RangeBranch)switchBlock.Branches.Single(b => b.Id == 30);
        var newBranch = (KeyBranch)switchBlock.Branches.Single(b => b.Id == 0);

        return string.Join("" | "", new[]
        {
            Describe.Blocks(result.Blocks),
            string.Join("","", new[]
            {
                ReferenceEquals(result, originals[""root""]),
                ReferenceEquals(switchBlock, originals[""switch11""]),
                ReferenceEquals(range, originals[""range30""]),
                ReferenceEquals(range.Page, originals[""page2""]),
                ReferenceEquals(range.Page.Blocks[0], originals[""text10""]),
                ReferenceEquals(range.Page.Blocks[1], originals[""asset20""]),
                ReferenceEquals(range.Page.Blocks[0].Page, range.Page),
                ReferenceEquals(newBranch.Page.Blocks[0].Page, newBranch.Page),
            }.Select(x => x.ToString())),
        });
    }

    public static string UnknownBlockId()
    {
        var (root, context, _) = Existing();
        var source = new PageModel { Id = 1, Blocks = { new TextBlockModel { Id = 99 } } };

        try
        {
            PageUpdater.Apply(source, root, context);
            return ""updated"";
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
    }

    public static string TypeChangeUnderTheSameId()
    {
        var (root, context, _) = Existing();
        var source = new PageModel { Id = 1, Blocks = { new AssetBlockModel { Id = 10, AssetId = 5 } } };

        try
        {
            PageUpdater.Apply(source, root, context);
            return ""updated"";
        }
        catch (InvalidOperationException)
        {
            return ""threw"";
        }
    }

    public static string ReadBack()
    {
        var (root, _, _) = Existing();
        var switchBlock = (SwitchBlock)root.Blocks[1];
        var view = new AnvilMapService().Map<IBlockView>(switchBlock, new ViewContext { Current = { [11] = 2 } });
        var hours = string.Join(""+"", ((RangeBranch)switchBlock.Branches[0]).ToRangeBranchModel().Hours);
        return Describe.View(view) + "" | "" + hours;
    }
}
";

    private static GeneratorTestResult Run()
    {
        var result = GeneratorTestHelper.Run(Source);
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);
        return result;
    }

    private static string Invoke(GeneratorTestResult result, string method)
        => (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod(method)!.Invoke(null, null)!;

    [Fact]
    public void GeneratedCode_CompilesWithoutWarnings()
    {
        var result = Run();

        Assert.Empty(result.CompilationDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning).Select(d => d.ToString()));
    }

    [Fact]
    public void Update_MovesBlocksIntoABranchPage_AddsAndRemoves_AndKeepsEveryExistingInstance()
    {
        var result = Run();

        Assert.Equal(
            "Switch11@0[Range30:8,9:(Text10:moved@0/2,Asset20:banner@1/2);Key0:5:False:1+2:(Asset0:logo@0/0)],Text0:added@1/1"
            + " | True,True,True,True,True,True,True,True",
            Invoke(result, "MoveAddRemove"));
    }

    [Fact]
    public void Update_UnknownId_Throws()
    {
        var result = Run();

        Assert.Equal("No block 99.", Invoke(result, "UnknownBlockId"));
    }

    [Fact]
    public void Update_TypeChangeUnderTheSameId_Throws()
    {
        var result = Run();

        Assert.Equal("threw", Invoke(result, "TypeChangeUnderTheSameId"));
    }

    [Fact]
    public void Read_PolymorphicPositionalRecords_WithAPerCallContext_AndASplitRange()
    {
        var result = Run();

        Assert.Equal(
            "SwitchView:2[day=AssetView:logo+TextView:removed]fallback=TextView:removed | 9+10",
            Invoke(result, "ReadBack"));
    }

    [Fact]
    public void IncludeOfASkippedDerivedMapping_ReportsAM044_InsteadOfACompileError()
    {
        var result = GeneratorTestHelper.Run(@"
using AnvilMap;

namespace Sample;

public abstract class Shape { public int Id { get; set; } }
public sealed class Circle : Shape { public double Radius { get; set; } }

public interface IShapeView { int Id { get; } }
public sealed record CircleView(int Id, double Diameter) : IShapeView;

public static class Maps
{
    [MapBetween(typeof(Shape), typeof(IShapeView))]
    [MapInclude(typeof(IShapeView), typeof(Circle), typeof(CircleView))]
    public static class ShapeMap { }

    [MapBetween(typeof(Circle), typeof(CircleView))]
    public static class CircleMap { }
}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result, "AM044");
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM006");
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM044" && d.GetMessage().Contains("'Sample.Circle' -> 'Sample.CircleView'"));
        Assert.DoesNotContain("ToCircleView", result.GeneratedSource);
    }
}
