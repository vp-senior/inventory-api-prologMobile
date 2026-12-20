using Inventory.Core.Aggregation;

namespace Inventory.Core.Tests;

public class CategoryNormalizerTests
{
    private readonly CategoryNormalizer _normalizer = new();

    [Fact]
    public void Lists_every_raw_spelling_under_the_canonical_category_it_normalises_to()
    {
        var result = _normalizer.Describe(
        [
            Records.Create(1, category: "Electronics"),
            Records.Create(2, category: " electronics "),
            Records.Create(3, category: "ELECTRONICS"),
            Records.Create(4, category: "Electronics"),
            Records.Create(5, category: "Toys"),
        ]);

        Assert.Equal(["Electronics", "Toys"], result.Categories.Select(category => category.Category));
        var electronics = result.Categories[0];
        Assert.Equal(4, electronics.RecordCount);
        Assert.Equal(
            [new RawCategorySpelling(" electronics ", 1), new RawCategorySpelling("ELECTRONICS", 1), new RawCategorySpelling("Electronics", 2)],
            electronics.Spellings);
        Assert.Equal(4, result.RawSpellingCount);
        Assert.Equal(5, result.TotalRecordCount);
    }

    [Fact]
    public void Includes_records_without_stock_because_normalisation_happens_before_the_stock_rule()
    {
        var result = _normalizer.Describe(
        [
            Records.Create(1, category: "Discontinued", quantity: 0),
            Records.Create(2, category: "discontinued ", quantity: 0),
            Records.Create(3, category: "Toys", quantity: 1),
        ]);

        var discontinued = result.Categories.Single(category => category.Category == "Discontinued");
        Assert.Equal(2, discontinued.RecordCount);
        Assert.Equal(2, discontinued.Spellings.Count);
        Assert.Equal(3, result.TotalRecordCount);
    }

    [Fact]
    public void Treats_spellings_that_differ_only_in_case_or_spacing_as_distinct_spellings()
    {
        var result = _normalizer.Describe(
        [
            Records.Create(1, category: "Home & Kitchen"),
            Records.Create(2, category: "Home  & Kitchen"),
            Records.Create(3, category: "home & kitchen"),
        ]);

        var category = Assert.Single(result.Categories);
        Assert.Equal("Home & Kitchen", category.Category);
        Assert.Equal(3, category.Spellings.Count);
    }

    [Fact]
    public void Orders_categories_and_spellings_the_same_way_whatever_the_input_order()
    {
        InventoryRecord[] records =
        [
            Records.Create(1, category: "toys"),
            Records.Create(2, category: "Electronics"),
            Records.Create(3, category: "TOYS"),
            Records.Create(4, category: " Electronics"),
        ];

        var forwards = _normalizer.Describe(records);
        var backwards = _normalizer.Describe(records.Reverse().ToArray());

        Assert.Equal(["Electronics", "Toys"], forwards.Categories.Select(category => category.Category));
        Assert.Equal([" Electronics", "Electronics"], forwards.Categories[0].Spellings.Select(spelling => spelling.Spelling));
        Assert.Equal(
            forwards.Categories.SelectMany(category => category.Spellings),
            backwards.Categories.SelectMany(category => category.Spellings));
    }

    [Fact]
    public void Describes_an_empty_dataset_as_no_categories()
    {
        var result = _normalizer.Describe([]);

        Assert.Empty(result.Categories);
        Assert.Equal(0, result.RawSpellingCount);
        Assert.Equal(0, result.TotalRecordCount);
    }
}
