using Microsoft.EntityFrameworkCore;

namespace AnvilMap.SqlServerProjectionTests;

public interface ITreeItemModel
{
    int Id { get; }
}

public sealed class TreeNoteModel : ITreeItemModel
{
    public int Id { get; set; }
    public string Text { get; set; } = "";
}

public sealed class TreeFolderModel : ITreeItemModel
{
    public int Id { get; set; }
    public TreeContainerModel Content { get; set; } = new();
}

public sealed class TreeContainerModel
{
    public int Id { get; set; }
    public List<ITreeItemModel> Items { get; set; } = new();
}

public abstract class TreeItem
{
    public int Id { get; set; }
    public int Position { get; set; }
    public int ContainerId { get; set; }
    public TreeContainer? Parent { get; set; }
}

public sealed class TreeNote : TreeItem
{
    public string Text { get; set; } = "";
}

public sealed class TreeFolder : TreeItem
{
    public int ContentId { get; set; }
    public TreeContainer Content { get; set; } = new();
}

public sealed class TreeContainer
{
    public int Id { get; set; }
    public List<TreeItem> Items { get; set; } = new();
}

public sealed class TreeUpdateContext
{
    public MatchPool<int, TreeItem> Items { get; } = new();

    public static TreeUpdateContext For(TreeContainer root)
    {
        var context = new TreeUpdateContext();
        Fill(root, context.Items);
        return context;
    }

    private static void Fill(TreeContainer container, MatchPool<int, TreeItem> pool)
    {
        foreach (var item in container.Items)
        {
            pool.Add(item.Id, item);
            if (item is TreeFolder folder)
            {
                Fill(folder.Content, pool);
            }
        }
    }
}

[MapBetween(typeof(TreeNoteModel), typeof(TreeNote), Context = typeof(TreeUpdateContext))]
[MapIgnoreProperty(typeof(TreeNote), nameof(TreeNote.Position))]
[MapIgnoreProperty(typeof(TreeNote), nameof(TreeNote.ContainerId))]
[MapIgnoreProperty(typeof(TreeNote), nameof(TreeNote.Parent))]
public static class TreeNoteMapping;

[MapBetween(typeof(TreeFolderModel), typeof(TreeFolder), Context = typeof(TreeUpdateContext), UpdateNestedInPlace = true)]
[MapIgnoreProperty(typeof(TreeFolder), nameof(TreeFolder.Position))]
[MapIgnoreProperty(typeof(TreeFolder), nameof(TreeFolder.ContainerId))]
[MapIgnoreProperty(typeof(TreeFolder), nameof(TreeFolder.Parent))]
[MapIgnoreProperty(typeof(TreeFolder), nameof(TreeFolder.ContentId))]
public static class TreeFolderMapping;

[MapBetween(typeof(ITreeItemModel), typeof(TreeItem), Context = typeof(TreeUpdateContext))]
[MapInclude(typeof(TreeItem), typeof(TreeNoteModel), typeof(TreeNote))]
[MapInclude(typeof(TreeItem), typeof(TreeFolderModel), typeof(TreeFolder))]
[MapIgnoreProperty(typeof(TreeItem), nameof(TreeItem.Position))]
[MapIgnoreProperty(typeof(TreeItem), nameof(TreeItem.ContainerId))]
[MapIgnoreProperty(typeof(TreeItem), nameof(TreeItem.Parent))]
public static class TreeItemMapping;

[MapBetween(typeof(TreeContainerModel), typeof(TreeContainer), Context = typeof(TreeUpdateContext))]
[MapCollectionKey(typeof(TreeContainer), nameof(TreeContainer.Items), nameof(ITreeItemModel.Id), nameof(TreeItem.Id),
    Pool = nameof(TreeUpdateContext.Items), ParentProperty = nameof(TreeItem.Parent), OrderProperty = nameof(TreeItem.Position))]
public static class TreeContainerMapping;

public sealed class TreeDbContext(DbContextOptions<TreeDbContext> options) : DbContext(options)
{
    public DbSet<TreeContainer> Containers => Set<TreeContainer>();

    public DbSet<TreeItem> Items => Set<TreeItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TreeContainer>().HasMany(c => c.Items).WithOne(i => i.Parent).HasForeignKey(i => i.ContainerId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<TreeNote>();
        modelBuilder.Entity<TreeFolder>().HasOne(f => f.Content).WithMany().HasForeignKey(f => f.ContentId).OnDelete(DeleteBehavior.NoAction);
    }
}
