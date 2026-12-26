// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ExpressionEvaluator.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Identification;

using System;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// Provides static methods for evaluating mathematical and logical expressions represented as strings.
/// </summary>
internal static class ExpressionEvaluator
{
    /// <summary>
    /// Gets a <see cref="Path"/> for the specified expression.
    /// </summary>
    /// <param name="pathExpression">The path expression.</param>
    /// <param name="formatProvider">The format provider, <c>null</c> uses the invariant culture.</param>
    /// <param name="valueId">The value id.</param>
    /// <returns>A new <see cref="Path"/>.</returns>
    public static (Source Source, Path Path, Arguments? Arguments) From(LambdaExpression pathExpression, IFormatProvider? formatProvider, ValueId? valueId = null)
    {
        formatProvider ??= CultureInfo.InvariantCulture;
        var isUsed = false;
        var segments = ImmutableArray.CreateBuilder<Segment>();
        var source = Source.FromType(pathExpression.Parameters.First().Type);
        var valueIds = ImmutableArray.CreateBuilder<Argument>();
        EvaluateToPath(pathExpression);

        return (source, new Path(segments.ToImmutable()), !valueId.HasValue || isUsed || !valueId.HasValue ? null : new Arguments(ValueArray<Argument>.Empty.Add(new Argument(null, valueId))));

        void EvaluateToPath(Expression expression)
        {
            switch (expression)
            {
                case LambdaExpression lambdaExpression:
                    EvaluateToPath(lambdaExpression.Body);
                    break;
                case MethodCallExpression methodCallExpression:
                    if (methodCallExpression.Object.HasValue)
                    {
                        EvaluateToPath(methodCallExpression.Object);
                    }

                    valueIds = ImmutableArray.CreateBuilder<Argument>();
                    var parameterInfos = methodCallExpression.Method.GetParameters();
                    foreach (var argument in methodCallExpression.Arguments.Zip(parameterInfos))
                    {
                        if (IsPlaceholder(argument.First) && valueId.HasValue)
                        {
                            valueIds.Add(new Argument(argument.Second.Name, valueId));
                            isUsed = true;
                        }
                        else
                        {
                            GetArgument(argument.First, argument.Second, valueIds, new ValueIdOptions(formatProvider));
                        }
                    }

                    segments.Add(new Segment(methodCallExpression.Method.Name, new Arguments(valueIds.ToValueArray())));

                    break;
                case MemberExpression memberExpression:
                    if (memberExpression.Expression.HasValue)
                    {
                        EvaluateToPath(memberExpression.Expression);
                    }

                    segments.Add(new Segment(memberExpression.Member.Name));
                    break;
                case UnaryExpression unaryExpression:
                    EvaluateToPath(unaryExpression.Operand);
                    break;
            }
        }
    }

    private static void GetArgument(Expression argument, ParameterInfo parameterInfo, ImmutableArray<Argument>.Builder builder, ValueIdOptions options)
    {
        if (IsPlaceholder(argument))
        {
            // A placeholder that no value was passed for is left open.
            return;
        }

        var valueExpression = RemoveAssignableConversions(argument);
        if (valueExpression is NewExpression { Constructor: { } constructor } newExpression && !ValueConverter.IsList(newExpression.Type))
        {
            var newBuilder = ImmutableArray.CreateBuilder<Argument>();
            foreach (var valueTuple in newExpression.Arguments.Zip(constructor.GetParameters()))
            {
                GetArgument(valueTuple.First, valueTuple.Second, newBuilder, options);
            }

            builder.Add(new Argument(parameterInfo.Name, new ValueId(GetMetadata(newExpression.Type), new ComplexValue(newBuilder.ToImmutable()))));
            return;
        }

        builder.Add(new Argument(parameterInfo.Name, ValueConverter.ToValueId(Evaluate(valueExpression), valueExpression.Type, options, GetMetadata)));
    }

    private static bool IsPlaceholder(Expression argument)
    {
        while (argument is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } conversion)
        {
            argument = conversion.Operand;
        }

        return argument is MethodCallExpression { Method.Name: nameof(Id.Argument) } methodCallExpression && methodCallExpression.Method.DeclaringType == typeof(Id);
    }

    private static Expression RemoveAssignableConversions(Expression expression)
    {
        // Boxing, nullable and base type conversions keep the value, other conversions (like int to double) change it and must be evaluated.
        while (expression is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked, Method: null } conversion
               && conversion.Type.IsAssignableFrom(conversion.Operand.Type))
        {
            expression = conversion.Operand;
        }

        return expression;
    }

    private static object? Evaluate(Expression expression)
    {
        return expression switch
        {
            ConstantExpression constantExpression => constantExpression.Value,
            MemberExpression { Expression: ConstantExpression container, Member: FieldInfo fieldInfo } => fieldInfo.GetValue(container.Value),
            _ => Expression.Lambda<Func<object?>>(Expression.Convert(expression, typeof(object))).Compile(preferInterpretation: true)(),
        };
    }

    private static string? GetMetadata(object? value, Type type)
    {
        return value == null && ValueConverter.IsList(type) ? null : GetMetadata(type);
    }

    private static string? GetMetadata(Type type)
    {
        // The underlying type is written even when it is a known type, so an int? argument is not mistaken for a string or a double.
        var underlyingType = Nullable.GetUnderlyingType(type);
        if (underlyingType.HasValue)
        {
            return Source.FromType(underlyingType).ToString();
        }

        return TargetEvaluator.IsKnownType(type) ? null : Source.FromType(type).ToString();
    }
}