namespace UserTaskManager.Core;

/// <summary>
/// 画面の一覧を作り直さずに、追加・更新・削除だけを反映する。
/// 作り直すと選択行やスクロール位置が毎回リセットされるため。
/// </summary>
public static class ListMerger
{
    /// <returns>(追加数, 削除数)</returns>
    public static (int Added, int Removed) Merge<TItem, TSource, TKey>(
        IList<TItem> items,
        IEnumerable<TSource> sources,
        Func<TItem, TKey> itemKey,
        Func<TSource, TKey> sourceKey,
        Func<TSource, TItem> create,
        Action<TItem, TSource> update)
        where TKey : notnull
    {
        var sourceByKey = new Dictionary<TKey, TSource>();
        foreach (var s in sources)
        {
            sourceByKey[sourceKey(s)] = s; // 同じキーが重複したら後勝ち
        }

        int removed = 0;
        var existing = new HashSet<TKey>();
        for (int i = items.Count - 1; i >= 0; i--)
        {
            var key = itemKey(items[i]);
            if (sourceByKey.TryGetValue(key, out var src) && existing.Add(key))
            {
                update(items[i], src);
            }
            else
            {
                items.RemoveAt(i);
                removed++;
            }
        }

        int added = 0;
        foreach (var (key, src) in sourceByKey)
        {
            if (!existing.Contains(key))
            {
                items.Add(create(src));
                added++;
            }
        }
        return (added, removed);
    }
}
