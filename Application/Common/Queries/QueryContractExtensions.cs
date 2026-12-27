using System.Collections;
using System.Globalization;
using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Application.Common.Queries;

public static class QueryContractExtensions
{
    public static (int Skip, int Take, int Page, int Size) ToPaging<TEntity>(
        this QueryContract<TEntity> query)
        where TEntity : class
    {
        var page = query.Page ?? 1;
        var size = query.Size ?? 20;

        return (
            (page - 1) * size,
            size,
            page,
            size
        );
    }

    /// <summary>
    /// F-23: کلید کش یک query؛ <c>{prefix}:q:{sha256}</c> با طول ثابت.
    /// پیش از این متن خام فیلتر داخل کلید می‌رفت (طول نامحدود)، و مرتب‌سازی فقط با نام نوعش ثبت می‌شد،
    /// پس <c>sort=name</c> و <c>sort=price</c> یک کلید مشترک داشتند.
    /// </summary>
    public static string ToCacheKey<TEntity>(this QueryContract<TEntity> query, string prefix) where TEntity : class
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(query)));
        return $"{prefix}:q:{Convert.ToHexString(hash).ToLowerInvariant()}";
    }

    /// <summary>شکل متنی یکتا و پایدار از query که هش می‌شود.</summary>
    private static string Normalize<TEntity>(QueryContract<TEntity> query) where TEntity : class
    {
        var p = query.Page ?? 1;
        var s = query.Size ?? 20;
        var skip = query.Skip?.ToString() ?? "0";
        var take = query.Take?.ToString() ?? s.ToString();
        var filter = query.Filter != null ? ToStableString(query.Filter) : "none";
        var sorts = query.Sorts != null && query.Sorts.Count > 0
            ? string.Join(",", query.Sorts.Select(x => $"{(x.Descending ? "desc" : "asc")}:{ToStableString(x.KeySelector)}"))
            : "none";

        return $"p{p}|s{s}|sk{skip}|tk{take}|f{filter}|o{sorts}";
    }

    /// <summary>
    /// Phase 17 (Batch 112): شکل پایدار عبارت برای کلید کش؛ علاوه بر رشته‌ها، آرایه‌ها/کالکشن‌ها (<c>int[]</c>، <c>string[]</c>)
    /// و تاریخ‌ها (<c>DateTime</c>) نیز با مقادیر واقعی‌شان سریال می‌شوند تا دو دسته‌بندی یا دو فیلتر ویژگی مختلف هرگز
    /// روی کلید یکسان «System.Int32[]» / «System.String[]» برخورد نکنند.
    /// </summary>
    private static string ToStableString(Expression expression)
    {
        var sb = new StringBuilder();
        FormatExpression(expression, sb);
        return sb.ToString();
    }

    private static void FormatExpression(Expression? node, StringBuilder sb)
    {
        if (node is null)
        {
            sb.Append("null");
            return;
        }

        switch (node)
        {
            case LambdaExpression lambda:
                sb.Append('(');
                for (var i = 0; i < lambda.Parameters.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(lambda.Parameters[i].Name);
                }
                sb.Append("=>");
                FormatExpression(lambda.Body, sb);
                sb.Append(')');
                break;

            case BinaryExpression bin:
                sb.Append('(');
                FormatExpression(bin.Left, sb);
                sb.Append(' ').Append(bin.NodeType).Append(' ');
                FormatExpression(bin.Right, sb);
                sb.Append(')');
                break;

            case UnaryExpression unary:
                sb.Append(unary.NodeType).Append('(');
                FormatExpression(unary.Operand, sb);
                if (unary.NodeType is ExpressionType.Convert or ExpressionType.ConvertChecked or ExpressionType.TypeAs)
                    sb.Append(':').Append(unary.Type.FullName);
                sb.Append(')');
                break;

            case MethodCallExpression call:
                if (call.Object is not null)
                {
                    FormatExpression(call.Object, sb);
                    sb.Append('.');
                }
                else
                {
                    sb.Append(call.Method.DeclaringType?.Name).Append('.');
                }
                sb.Append(call.Method.Name).Append('(');
                for (var i = 0; i < call.Arguments.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    FormatExpression(call.Arguments[i], sb);
                }
                sb.Append(')');
                break;

            case MemberExpression member:
                if (member.Expression is not null)
                {
                    FormatExpression(member.Expression, sb);
                    sb.Append('.');
                }
                else
                {
                    sb.Append(member.Member.DeclaringType?.Name).Append('.');
                }
                sb.Append(member.Member.Name);
                break;

            case ParameterExpression param:
                sb.Append(param.Name ?? "p");
                break;

            case ConstantExpression constant:
                FormatConstant(constant.Value, sb);
                break;

            case NewArrayExpression newArray:
                sb.Append('[');
                for (var i = 0; i < newArray.Expressions.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    FormatExpression(newArray.Expressions[i], sb);
                }
                sb.Append(']');
                break;

            case ConditionalExpression cond:
                sb.Append("IIF(");
                FormatExpression(cond.Test, sb);
                sb.Append(',');
                FormatExpression(cond.IfTrue, sb);
                sb.Append(',');
                FormatExpression(cond.IfFalse, sb);
                sb.Append(')');
                break;

            case TypeBinaryExpression typeBin:
                sb.Append('(');
                FormatExpression(typeBin.Expression, sb);
                sb.Append(" is ").Append(typeBin.TypeOperand.FullName).Append(')');
                break;

            case InvocationExpression inv:
                sb.Append("Invoke(");
                FormatExpression(inv.Expression, sb);
                foreach (var arg in inv.Arguments)
                {
                    sb.Append(',');
                    FormatExpression(arg, sb);
                }
                sb.Append(')');
                break;

            default:
                sb.Append(node);
                break;
        }
    }

    private static void FormatConstant(object? value, StringBuilder sb)
    {
        switch (value)
        {
            case null:
                sb.Append("null");
                break;
            case string s:
                sb.Append(JsonSerializer.Serialize(s));
                break;
            case DateTime dt:
                sb.Append('"').Append(dt.ToString("O", CultureInfo.InvariantCulture)).Append('"');
                break;
            case DateTimeOffset dto:
                sb.Append('"').Append(dto.ToString("O", CultureInfo.InvariantCulture)).Append('"');
                break;
            case IEnumerable seq:
                sb.Append('[');
                var first = true;
                foreach (var item in seq)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    FormatConstant(item, sb);
                }
                sb.Append(']');
                break;
            case IFormattable formattable:
                sb.Append(formattable.ToString(null, CultureInfo.InvariantCulture));
                break;
            default:
                sb.Append(value);
                break;
        }
    }
}