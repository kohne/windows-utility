using UserTaskManager.Core;
using Xunit;

namespace UserTaskManager.Core.Tests;

public class ListMergerTests
{
    private sealed class Item
    {
        public required int Key { get; init; }
        public string Value { get; set; } = "";
    }

    [Fact]
    public void AddsUpdatesAndRemovesInPlace()
    {
        var keep = new Item { Key = 1, Value = "old" };
        var items = new List<Item> { keep, new() { Key = 2, Value = "gone" } };

        var (added, removed) = ListMerger.Merge(
            items,
            new[] { (1, "new"), (3, "added") },
            i => i.Key, s => s.Item1,
            s => new Item { Key = s.Item1, Value = s.Item2 },
            (i, s) => i.Value = s.Item2);

        Assert.Equal(1, added);
        Assert.Equal(1, removed);
        Assert.Equal(new[] { 1, 3 }, items.Select(i => i.Key));
        // 既存の行は同じインスタンスのまま更新される（選択が外れない）
        Assert.Same(keep, items[0]);
        Assert.Equal("new", keep.Value);
    }

    [Fact]
    public void DuplicateItemsAreRemoved()
    {
        var items = new List<Item> { new() { Key = 1 }, new() { Key = 1 } };
        var (_, removed) = ListMerger.Merge(items, new[] { 1 }, i => i.Key, s => s,
            s => new Item { Key = s }, (_, _) => { });
        Assert.Equal(1, removed);
        Assert.Single(items);
    }
}
