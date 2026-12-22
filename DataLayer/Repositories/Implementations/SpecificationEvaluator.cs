using Application.Common.Specifications;
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using System.Reflection;

namespace DataLayer.Repositories.Implementations;

public static class SpecificationEvaluator<TEntity>
    where TEntity : class
{
    private static readonly ConcurrentDictionary<string, MethodInfo> OrderMethodCache = new();
    private static readonly Lazy<LambdaExpression?> ConventionPrimaryKeySelector = new(BuildConventionPrimaryKeySelector);

    private static LambdaExpression? BuildConventionPrimaryKeySelector()
    {
        var type = typeof(TEntity);
        var props = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
            .ToArray();

        var keyProp =
            props.FirstOrDefault(p => p.GetCustomAttribute<KeyAttribute>() is not null)
            ?? props.FirstOrDefault(p => string.Equals(p.Name, $"{type.Name}Id", StringComparison.OrdinalIgnoreCase))
            ?? props.FirstOrDefault(p => string.Equals(p.Name, "Id", StringComparison.OrdinalIgnoreCase))
            ?? props.FirstOrDefault(p =>
                p.Name.EndsWith("Id", StringComparison.Ordinal)
                && (p.PropertyType == typeof(int) || p.PropertyType == typeof(long) || p.PropertyType == typeof(Guid)));

        if (keyProp is null)
            return null;

        var param = Expression.Parameter(type, "e");
        var body = Expression.Property(param, keyProp);
        return Expression.Lambda(body, param);
    }

    private static IQueryable<TEntity> IncludeByExpression(
        IQueryable<TEntity> source,
        LambdaExpression expression)
    {
        var entityType = typeof(TEntity);
        var propertyType = expression.ReturnType;

        // پیدا کردن متد Include<TEntity, TProperty>
        var includeMethod = typeof(EntityFrameworkQueryableExtensions)
            .GetMethods(BindingFlags.Static | BindingFlags.Public)
            .First(m => m.Name == "Include" &&
                        m.GetParameters().Length == 2 &&
                        m.GetParameters()[1].ParameterType.GenericTypeArguments.Length == 1 &&
                        m.GetParameters()[1].ParameterType.GenericTypeArguments[0]
                            .GenericTypeArguments.Length == 2)
            .MakeGenericMethod(entityType, propertyType);

        return (IQueryable<TEntity>)includeMethod.Invoke(
            null,
            new object[] { source, expression })!;
    }

    // ───── GetQuery با تضمین مرتب‌سازی قطعی هنگام صفحه‌بندی (الزام SplitQuery در SQL Server) ─────
    public static IQueryable<TEntity> GetQuery(
        IQueryable<TEntity> inputQuery,
        ISpecification<TEntity> spec,
        LambdaExpression? defaultOrderKeySelector = null)
    {
        var query = inputQuery;

        if (spec.Criteria != null)
            query = query.Where(spec.Criteria);

        // اعمال Include‌ها
        foreach (var include in spec.Includes)
        {
            query = IncludeByExpression(query, include);
        }

        if (spec.IsReadOnly)
            query = query.AsNoTracking();

        if (spec.OrderExpressions.Any())
        {
            IOrderedQueryable<TEntity>? orderedQuery = null;
            foreach (var (keySelector, descending) in spec.OrderExpressions)
            {
                orderedQuery = ApplyOrdering(
                    orderedQuery ?? query,
                    keySelector,
                    descending,
                    orderedQuery != null);
            }
            query = orderedQuery ?? query;
        }
        else if (spec.IsPagingEnabled)
        {
            var fallbackKey = defaultOrderKeySelector ?? ConventionPrimaryKeySelector.Value;
            if (fallbackKey is not null)
                query = ApplyOrdering(query, fallbackKey, descending: false, isThenBy: false);
        }

        if (spec.IsPagingEnabled)
            query = query
                .Skip(spec.Skip!.Value)
                .Take(spec.Take!.Value);

        return query;
    }

    private static IOrderedQueryable<TEntity> ApplyOrdering(
        IQueryable<TEntity> source,
        LambdaExpression keySelector,
        bool descending,
        bool isThenBy)
    {
        var methodName = isThenBy
            ? (descending ? "ThenByDescending" : "ThenBy")
            : (descending ? "OrderByDescending" : "OrderBy");

        var method = GetOrderMethod(
            typeof(TEntity),
            keySelector.ReturnType,
            methodName);

        return (IOrderedQueryable<TEntity>)method.Invoke(
            null,
            [source, keySelector])!;
    }

    private static MethodInfo GetOrderMethod(
        Type entityType,
        Type keyType,
        string methodName)
    {
        var cacheKey = $"{entityType.FullName}:{keyType.FullName}:{methodName}";

        return OrderMethodCache.GetOrAdd(cacheKey, _ =>
        {
            return typeof(Queryable)
                .GetMethods()
                .First(m =>
                    m.Name == methodName &&
                    m.GetParameters().Length == 2)
                .MakeGenericMethod(entityType, keyType);
        });
    }
}