using System.Text;

namespace ViseMenu.Framework;

// Stable "page/label" row ids, for anything that runs a row without the menu showing it.
internal sealed partial class Menu
{
    // A page as it would be shown now. Null when there is no such page.
    internal Page? Build(string page) => page.Length > 0 && HasPage(page) ? Resolve(page) : null;

    // Port of upstream make_row_slug: a trailing "(12/64)" style counter is not part of the id.
    internal static string Slug(string label)
    {
        label = label.TrimEnd(' ');
        int open = label.LastIndexOf('(');
        if (label.Length >= 4 && label[^1] == ')' && open > 0)
        {
            var inner = label.AsSpan(open + 1, label.Length - open - 2);
            if (inner.IndexOfAnyInRange('0', '9') >= 0 && !inner.ContainsAnyExcept("0123456789/ .,%+-x") &&
                label[..open].TrimEnd(' ') is { Length: > 0 } head)
                label = head;
        }
        var slug = new StringBuilder();
        bool separator = false;
        foreach (byte b in Encoding.UTF8.GetBytes(label))
        {
            if (slug.Length >= 64) break;
            string piece;
            if (b >= 0x80) piece = b.ToString("x2");
            else if (char.IsAsciiLetterOrDigit((char)b)) piece = char.ToLowerInvariant((char)b).ToString();
            else
            {
                separator = slug.Length > 0;
                continue;
            }
            if (separator) slug.Append('_');
            separator = false;
            slug.Append(piece);
        }
        string result = slug.ToString(0, Math.Min(slug.Length, 64)).TrimEnd('_');
        return result.Length == 0 ? "row" : result;
    }

    internal static IEnumerable<(string Id, Row Row)> Identified(Page page)
    {
        var used = new Dictionary<string, int>();
        foreach (var row in page.Rows)
        {
            if (!row.Selectable) continue;
            string id = page.Id + "/" + Slug(row.Label);
            used[id] = used.TryGetValue(id, out int count) ? ++count : count = 1;
            yield return (count == 1 ? id : $"{id}~{count}", row);
        }
    }

    internal Row? FindRow(string rowId)
    {
        int slash = rowId.LastIndexOf('/');
        if (slash <= 0 || Build(rowId[..slash]) is not { } page) return null;
        return Identified(page).FirstOrDefault(r => r.Id == rowId).Row;
    }
}
