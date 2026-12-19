using WinControl.Core.Interfaces;
using WinControl.Core.Models;
using WinControl.Core.Services;

namespace WinControl.Tests.Core;

public class ComponentCatalogTests
{
    private static ComponentInfo C(string key, string? display = null, string? desc = null, string category = "General",
        ComponentState state = ComponentState.Discovered, bool isProtected = false) => new()
    {
        ModuleId = "m",
        Key = key,
        Name = key,
        DisplayName = display,
        Description = desc,
        Category = category,
        State = state,
        IsProtected = isProtected,
    };

    private static ComponentCatalog Catalog()
    {
        var cat = new ComponentCatalog();
        cat.Replace("m",
        [
            C("Spooler", "Print Spooler", "Loads files to memory for later printing", "Service"),
            C("Ndu", "Windows Network Data Usage Monitoring Driver", "Network data usage", "Kernel driver"),
            C("RpcSs", "Remote Procedure Call (RPC)", "COM and DCOM server", "Service",
                ComponentState.Installed | ComponentState.Running, isProtected: true),
        ]);
        return cat;
    }

    [Fact]
    public void Exact_name_match_ranks_first()
    {
        var results = Catalog().Search(new ComponentQuery("ndu"));
        Assert.Equal("Ndu", results[0].Key);
    }

    [Fact]
    public void All_tokens_must_match()
    {
        var cat = Catalog();
        Assert.Single(cat.Search(new ComponentQuery("print spooler")));
        Assert.Empty(cat.Search(new ComponentQuery("print driver")));
    }

    [Fact]
    public void Description_matches_are_found()
    {
        Assert.Equal("RpcSs", Catalog().Search(new ComponentQuery("DCOM")).Single().Key);
    }

    [Fact]
    public void Filters_by_category_state_and_protection()
    {
        var cat = Catalog();
        Assert.Single(cat.Search(new ComponentQuery(Category: "Kernel driver")));
        Assert.Single(cat.Search(new ComponentQuery(RequiredState: ComponentState.Running)));
        Assert.Single(cat.Search(new ComponentQuery(ProtectedOnly: true)));
    }

    [Fact]
    public void Replace_raises_event_and_updates_count()
    {
        var cat = Catalog();
        string? updated = null;
        cat.ModuleUpdated += (_, id) => updated = id;
        cat.Replace("other", [C("x")]);
        Assert.Equal("other", updated);
        Assert.Equal(4, cat.TotalCount);
    }
}
