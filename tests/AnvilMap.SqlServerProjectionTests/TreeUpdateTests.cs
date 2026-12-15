using Microsoft.EntityFrameworkCore;

namespace AnvilMap.SqlServerProjectionTests;

[Collection(SqlServerCollection.Name)]
public sealed class TreeUpdateTests(SqlServerFixture fixture)
{
    private static string Describe(TreeContainer container)
        => string.Join(",", container.Items.OrderBy(i => i.Position).Select(i => i switch
        {
            TreeNote note => $"Note:{note.Text}@{i.Position}",
            TreeFolder folder => $"Folder[{Describe(folder.Content)}]@{i.Position}",
            _ => "?",
        }));

    [SqlServerFact]
    public void MatchPool_MovesTrackedItemsBetweenContainers_AndDeletesTheOnesLeftOut()
    {
        int rootId, folderId, innerId, movedId, keptId, removedInnerId, removedRootId;

        using (var db = new TreeDbContext(fixture.Trees))
        {
            var moved = new TreeNote { Text = "a" };
            var kept = new TreeNote { Text = "old" };
            var removedInner = new TreeNote { Text = "removed" };
            var inner = new TreeContainer { Items = { kept, removedInner } };
            var folder = new TreeFolder { Content = inner };
            var removedRoot = new TreeNote { Text = "removed" };
            var root = new TreeContainer { Items = { moved, folder, removedRoot } };

            db.Containers.Add(root);
            db.SaveChanges();

            (rootId, folderId, innerId, movedId, keptId, removedInnerId, removedRootId) =
                (root.Id, folder.Id, inner.Id, moved.Id, kept.Id, removedInner.Id, removedRoot.Id);
        }

        using (var db = new TreeDbContext(fixture.Trees))
        {
            db.Containers.Include(c => c.Items).Where(c => c.Id == rootId || c.Id == innerId).ToList();
            var root = db.Containers.Local.Single(c => c.Id == rootId);

            var source = new TreeContainerModel
            {
                Id = rootId,
                Items =
                {
                    new TreeFolderModel
                    {
                        Id = folderId,
                        Content = new TreeContainerModel
                        {
                            Id = innerId,
                            Items = { new TreeNoteModel { Id = movedId, Text = "moved" }, new TreeNoteModel { Id = keptId, Text = "kept" } },
                        },
                    },
                    new TreeNoteModel { Id = 0, Text = "added" },
                },
            };

            var context = TreeUpdateContext.For(root);
            source.ToTreeContainer(root, context);

            Assert.Equal(new[] { removedInnerId, removedRootId }.OrderBy(id => id), context.Items.Remaining.Select(i => i.Id).OrderBy(id => id));
            db.SaveChanges();
        }

        using (var db = new TreeDbContext(fixture.Trees))
        {
            db.Containers.Include(c => c.Items).Where(c => c.Id == rootId || c.Id == innerId).ToList();
            var root = db.Containers.Local.Single(c => c.Id == rootId);
            var inner = db.Containers.Local.Single(c => c.Id == innerId);

            Assert.Equal("Folder[Note:moved@0,Note:kept@1]@0,Note:added@1", Describe(root));
            Assert.Equal(movedId, inner.Items.Single(i => i.Position == 0).Id);
            Assert.Equal(keptId, inner.Items.Single(i => i.Position == 1).Id);
            Assert.False(db.Items.Any(i => i.Id == removedInnerId || i.Id == removedRootId));
        }
    }
}
