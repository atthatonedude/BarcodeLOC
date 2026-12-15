using BarcodeLOC.Hybrid.Barcodes;
using BarcodeLOC.Hybrid.Services;

namespace BarcodeLOC.Hybrid.Tests;

public class KitPrefixStoreTests
{
    [Fact]
    public void Nothing_is_set_until_the_user_sets_it()
    {
        Assert.Equal(["", ""], new KitPrefixStore(new FakePreferences()).Load());
    }

    [Fact]
    public void Saved_prefixes_are_loaded_again()
    {
        var prefs = new FakePreferences();
        var store = new KitPrefixStore(prefs);

        store.Save(0, "ABC");
        store.Save(1, "XYZ-");
        Assert.Equal(["ABC", "XYZ-"], new KitPrefixStore(prefs).Load());
        Assert.Equal("ABC", prefs.Get("prefix0", "", KitPrefixStore.SharedName));

        store.Save(0, ""); // cleared
        Assert.Equal(["", "XYZ-"], new KitPrefixStore(prefs).Load());
    }

    [Fact]
    public void Prefixes_are_kept_apart_from_the_wildcards()
    {
        var prefs = new FakePreferences();
        new KitPrefixStore(prefs).Save(0, "ABC");
        new WildcardStore(prefs).Save(["W1", "W2", "W3"]);

        Assert.Equal(["ABC", ""], new KitPrefixStore(prefs).Load());
        Assert.Equal(["W1", "W2", "W3"], new WildcardStore(prefs).Load());
    }

    [Fact]
    public void Invalid_saved_prefixes_are_not_used()
    {
        var prefs = new FakePreferences();
        prefs.Set("prefix1", "bad\tvalue", KitPrefixStore.SharedName);
        Assert.Equal("", new KitPrefixStore(prefs).Load()[1]);
    }

    [Fact]
    public void Save_rejects_a_kit_barcode_that_does_not_exist()
    {
        var store = new KitPrefixStore(new FakePreferences());
        Assert.Throws<ArgumentOutOfRangeException>(() => store.Save(-1, "A"));
        Assert.Throws<ArgumentOutOfRangeException>(() => store.Save(KitBarcodes.Count, "A"));
    }
}
