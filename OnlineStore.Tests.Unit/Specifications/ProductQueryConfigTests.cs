using Application.Entities;
using BusinessLogic.DTOs.Product;
using BusinessLogic.Specifications.Products;
using FluentAssertions;
using System;
using System.Linq;
using Xunit;

namespace OnlineStore.Tests.Unit.Specifications;

public class ProductQueryConfigTests
{
    [Fact]
    public void AllowedFields_ContainsAllExpectedFields()
    {
        // Arrange
        var expected = new[]
        {
            "name",
            "slug",
            "description",
            "subcategory.subcategoryname",
            "isactive",
            "brandid",
            "brand.name",
            "brand.slug"
        };

        // Act
        var actual = ProductQueryConfig.AllowedFields;

        // Assert
        actual.Should().BeEquivalentTo(expected);
        actual.Should().HaveCount(expected.Length);
    }

    [Fact]
    public void Projection_WhenSubcategoryIsNotNull_MapsCorrectly()
    {
        // Arrange
        var category = new ProductCategory { CategoryId = 5, CategoryName = "Gadgets" };
        var subcategory = new ProductSubcategory
        {
            SubcategoryId = 10,
            SubcategoryName = "Electronics",
            CategoryId = category.CategoryId,
            Category = category
        };
        var product = new Product
        {
            ProductId = 1,
            Name = "Test Product",
            Description = "Test description",
            SubcategoryId = 10,
            Subcategory = subcategory,
            IsActive = true,
        };

        // Act
        var dto = ProductQueryConfig.Projection.Compile()(product);

        // Assert
        dto.Should().NotBeNull();
        dto.CategoryName.Should().Be("Gadgets");
        dto.SubcategoryName.Should().Be("Electronics");
    }

    [Fact]
    public void Projection_WhenSubcategoryIsNull_ShouldHandleNullGracefully()
    {
        // Arrange
        var product = new Product
        {
            ProductId = 2,
            Name = "Test Product",
            Description = "Test description",
            SubcategoryId = 99,
            Subcategory = null!,
            IsActive = true,
        };

        // Act
        var dto = ProductQueryConfig.Projection.Compile()(product);

        // Assert
        dto.Should().NotBeNull();
        dto.SubcategoryName.Should().Be(string.Empty);
        dto.CategoryName.Should().Be(string.Empty);
        dto.CategoryId.Should().Be(0);
    }
}