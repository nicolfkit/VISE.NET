namespace ViseMenu.Framework;

internal sealed partial class Menu
{
    private sealed record Route(string Prefix, bool Wildcard, string Title, Action<Page, string> Build);
    private readonly List<Route> _routes = [];

    internal string CurrentPage => _page.Id;
    internal Row? SelectedRow => Open && _edit == null ? Rows.ElementAtOrDefault(_index) : null;

    // Exact id or one trailing '*'. More specific prefixes win, independent of registration order.
    internal void Dynamic(string pattern, string title, Action<Page, string> build)
    {
        bool wildcard = pattern.EndsWith('*');
        string prefix = wildcard ? pattern[..^1] : pattern;
        if (string.IsNullOrEmpty(prefix) || prefix.Contains('*') ||
            (!wildcard && _pages.ContainsKey(prefix)) || _routes.Any(r => r.Prefix == prefix && r.Wildcard == wildcard))
            throw new ArgumentException($"Invalid or duplicate page pattern {pattern}.");
        _routes.Add(new(prefix, wildcard, title, build));
        _routes.Sort((a, b) => b.Prefix.Length.CompareTo(a.Prefix.Length));
    }

    private Route? Match(string id) => _routes.Find(r => r.Wildcard
        ? id.Length > r.Prefix.Length && id.StartsWith(r.Prefix, StringComparison.Ordinal)
        : id == r.Prefix);

    internal bool HasPage(string id) => _pages.ContainsKey(id) || Match(id) != null;

    private Page? Resolve(string id)
    {
        if (_pages.TryGetValue(id, out var existing)) return existing;
        if (Match(id) is not { } route) return null;
        var page = new Page(id, route.Title);
        route.Build(page, id[route.Prefix.Length..]);
        HideMissingLinks(page);
        return page;
    }

    private void HideMissingLinks(Page page) =>
        page.Rows.RemoveAll(row => row.Target != null && !HasPage(row.Target));

    internal bool Navigate(string id, bool search = false)
    {
        if (!Open || Resolve(id) is not { } next) return false;
        _history.Push((_page.Id, _index, _filter));
        _page = next;
        _filter = "";
        _edit = search ? "" : null;
        _commit = null;
        Select(0, 1);
        return true;
    }

    internal void Refresh()
    {
        if (_pages.ContainsKey(_page.Id) || _edit != null) return;
        _page = Resolve(_page.Id)!;
        Select(Math.Min(_index, _page.Rows.Count - 1), 1);
    }

    internal void Search()
    {
        _edit = _filter;
        _commit = null;
        _confirm = null;
    }

    private void Secondary(Row row)
    {
        _confirm = null;
        if (row.Secondary != null) row.Secondary();
        else if (row.Favorite is { } key)
        {
            if (!Favorites.Toggle(key)) Toast("Could not save favorites");
            else Toast(Favorites.Contains(key) ? "Added to favorites" : "Removed from favorites");
        }
        Refresh();
    }
}
