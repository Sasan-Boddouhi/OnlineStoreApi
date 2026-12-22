using Application.Common.Specifications;
using Application.Entities;
using DataLayer.Repositories.Implementations;
using FluentAssertions;

namespace OnlineStore.Tests.Unit.Specifications;

public class SpecificationEvaluatorTests
{
    private readonly List<Product> _data;

    public SpecificationEvaluatorTests()
    {
        _data = new()
        {
            new Product { ProductId = 1, Name = "A", SubcategoryId = 1 },
            new Product { ProductId = 2, Name = "B", SubcategoryId = 1 },
            new Product { ProductId = 3, Name = "C", SubcategoryId = 1 }
        };
    }

    private IQueryable<Product> GetQueryable() => _data.AsQueryable();

    [Fact]
    public void GetQuery_WithCriteria_Filters()
    {
        var spec = new Spec<Product>().Where(p => p.Name != "A");
        var result = SpecificationEvaluator<Product>.GetQuery(GetQueryable(), spec).ToList();
        result.Should().HaveCount(2);
        result.Should().Contain(p => p.Name == "B" || p.Name == "C");
    }

    [Fact]
    public void GetQuery_WithOrdering_Ascending()
    {
        var spec = new Spec<Product>().OrderBy(p => p.Name);
        var result = SpecificationEvaluator<Product>.GetQuery(GetQueryable(), spec).ToList();
        result[0].Name.Should().Be("A");
        result[1].Name.Should().Be("B");
        result[2].Name.Should().Be("C");
    }

    [Fact]
    public void GetQuery_WithOrdering_Descending()
    {
        var spec = new Spec<Product>().OrderByDescending(p => p.ProductId);
        var result = SpecificationEvaluator<Product>.GetQuery(GetQueryable(), spec).ToList();
        result[0].ProductId.Should().Be(3);
        result[2].ProductId.Should().Be(1);
    }

    [Fact]
    public void GetQuery_WithInclude_IncludesNavigation()
    {
        var spec = new Spec<Product>().Include(p => p.Subcategory);
        var act = () => SpecificationEvaluator<Product>.GetQuery(GetQueryable(), spec).ToList();
        act.Should().NotThrow();
    }

    [Fact]
    public void GetQuery_WithPagingAndNoExplicitOrder_AppliesDeterministicPrimaryKeyOrdering()
    {
        var unsorted = new List<Product>
        {
            new() { ProductId = 30, Name = "C", SubcategoryId = 1 },
            new() { ProductId = 10, Name = "A", SubcategoryId = 1 },
            new() { ProductId = 20, Name = "B", SubcategoryId = 1 }
        }.AsQueryable();

        var spec = new Spec<Product>().ApplyPaging(skip: 0, take: 2);
        var query = SpecificationEvaluator<Product>.GetQuery(unsorted, spec);

        query.Expression.ToString().Should().Contain("OrderBy");
        var result = query.ToList();
        result.Select(p => p.ProductId).Should().ContainInOrder(10, 20);
    }
}