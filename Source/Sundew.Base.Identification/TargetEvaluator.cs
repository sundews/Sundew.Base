// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TargetEvaluator.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Identification;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using Sundew.Base.Collections.Immutable;
using Sundew.Base.Collections.Linq;
using Sundew.Base.Identification.Parsing;
using Sundew.Base.Text;

internal static class TargetEvaluator
{
    private static readonly Dictionary<Type, string> PrimitiveAliases = new()
    {
        [typeof(bool)] = "bool",
        [typeof(byte)] = "byte",
        [typeof(sbyte)] = "sbyte",
        [typeof(char)] = "char",
        [typeof(decimal)] = "decimal",
        [typeof(double)] = "double",
        [typeof(float)] = "float",
        [typeof(int)] = "int",
        [typeof(uint)] = "uint",
        [typeof(long)] = "long",
        [typeof(ulong)] = "ulong",
        [typeof(short)] = "short",
        [typeof(ushort)] = "ushort",
        [typeof(string)] = "string",
        [typeof(object)] = "object",
        [typeof(void)] = "void",
    };

    [RequiresUnreferencedCode(TrimmingMessages.ResolvesTypesByName)]
    public static R<Type> GetResultType(Source source, Path? path, IFormatProvider? formatProvider)
    {
        var sourceType = source.TryGetType();
        if (sourceType.IsError)
        {
            return R.Error();
        }

        if (!path.HasValue)
        {
            return sourceType;
        }

        var memberInfo = GetTargetMemberInfo(sourceType.Value, path, formatProvider ?? CultureInfo.InvariantCulture);
        if (memberInfo.HasValue)
        {
            switch (memberInfo)
            {
                case MethodInfo methodInfo:
                    return R.Success(methodInfo.ReturnType);
                case PropertyInfo propertyInfo:
                    return R.Success(propertyInfo.PropertyType);
            }
        }

        return R.Error();
    }

    [RequiresUnreferencedCode(TrimmingMessages.ResolvesTypesByName)]
    public static R<IReadOnlyList<Type>> GetInputTypes(Source source, Path? path, Arguments? arguments, IFormatProvider? formatProvider)
    {
        var sourceType = source.TryGetType();
        if (sourceType.IsError)
        {
            return R.Error();
        }

        if (arguments.HasValue)
        {
            var typesFromMetadata = arguments.Items.Select(x => x.ValueId.TryGetType()).AllOrFailed(x => x.ToItem());
            if (typesFromMetadata.IsSuccess)
            {
                return typesFromMetadata.Map(x => (IReadOnlyList<Type>)x.Items);
            }

            // Fall back to member signature when some arguments lack metadata (e.g. primitives/defaults)
            if (path.HasValue)
            {
                var fallbackMemberInfo = GetTargetMemberInfo(sourceType.Value, path, formatProvider ?? CultureInfo.InvariantCulture);
                if (fallbackMemberInfo is MethodInfo fallbackMethodInfo)
                {
                    var parameters = fallbackMethodInfo.GetParameters();
                    if (parameters.Length == arguments.Items.Count)
                    {
                        var types = new Type[parameters.Length];
                        for (var i = 0; i < parameters.Length; i++)
                        {
                            var argType = arguments.Items[i].ValueId.TryGetType();
                            types[i] = argType.IsSuccess ? argType.Value : parameters[i].ParameterType;
                        }

                        return R.Success<IReadOnlyList<Type>>(types);
                    }
                }
            }

            return R.Error();
        }

        if (!path.HasValue)
        {
            return R.Success<IReadOnlyList<Type>>([sourceType.Value]);
        }

        var memberInfo = GetTargetMemberInfo(sourceType.Value, path, formatProvider ?? CultureInfo.InvariantCulture);
        if (memberInfo.HasValue)
        {
            switch (memberInfo)
            {
                case MethodInfo methodInfo:
                    return R.Success<IReadOnlyList<Type>>(methodInfo.GetParameters().Select(x => x.ParameterType).ToArray());
                case PropertyInfo propertyInfo:
                    return R.Success<IReadOnlyList<Type>>([propertyInfo.PropertyType]);
            }
        }

        return R.Error();
    }

    [RequiresUnreferencedCode(TrimmingMessages.ResolvesTypesByName)]
    public static R<Type> GetDeclaringType(Source source, Path? path, IFormatProvider? formatProvider)
    {
        var sourceType = source.TryGetType();
        if (sourceType.IsError)
        {
            return R.Error();
        }

        if (!path.HasValue)
        {
            return sourceType;
        }

        var memberInfo = GetTargetMemberInfo(sourceType.Value, path, formatProvider ?? CultureInfo.InvariantCulture);
        if (memberInfo.HasValue)
        {
            return R.From(memberInfo.DeclaringType);
        }

        return R.Error();
    }

    public static bool IsKnownType(Type type)
    {
        return PrimitiveAliases.ContainsKey(type);
    }

    internal static R<Type> TryGetKnownType(string? inputSource)
    {
        return R.From(PrimitiveAliases.FirstOrDefault(x => x.Value == inputSource).Key);
    }

    internal static bool GetTypeName(Type type, StringBuilder stringBuilder)
    {
        if (PrimitiveAliases.TryGetValue(type, out var alias))
        {
            stringBuilder.Append(alias);
            return true;
        }

        if (type.IsArray)
        {
            var elementType = type.GetElementType()!;
            var rank = type.GetArrayRank();
            var commas = rank > 1 ? new string(',', rank - 1) : string.Empty;
            GetTypeName(elementType, stringBuilder);
            stringBuilder.Append($"[{commas}]");
            return false;
        }

        if (type.IsGenericType)
        {
            var genericDef = type.GetGenericTypeDefinition();
            var baseName = genericDef.Name;
            var backtickIndex = baseName.IndexOf('`');
            if (backtickIndex > 0)
            {
                baseName = baseName[..backtickIndex];
            }

            stringBuilder
                .Append(baseName)
                .Append(Grammar.ArrayStart)
                .AppendItems(type.GetGenericArguments(), (builder, x) => GetTypeName(x, builder), Grammar.ArrayElementSeparator)
                .Append(Grammar.ArrayEnd);

            return false;
        }

        // Nested types: strip the declaring type prefix, keep the + separator
        // e.g. "MyType+MyNestedType" from FullName "MyNameSpace.MyType+MyNestedType"
        if (type.IsNested)
        {
            // Walk up to build "OuterType+InnerType" without namespace
            BuildNestedName(type, stringBuilder);
            return false;
        }

        // Regular type: just the simple name
        stringBuilder.Append(type.Name);
        return false;
    }

    private static void BuildNestedName(Type type, StringBuilder stringBuilder)
    {
        if (!type.DeclaringType.HasValue)
        {
            stringBuilder.Append(type.Name);
            return;
        }

        BuildNestedName(type.DeclaringType, stringBuilder);
        stringBuilder.Append('+');
        stringBuilder.Append(type.Name);
    }

    [RequiresUnreferencedCode(TrimmingMessages.ResolvesTypesByName)]
    private static MemberInfo? GetTargetMemberInfo(Type sourceType, Path path, IFormatProvider formatProvider)
    {
        var currentType = sourceType;
        MemberInfo? memberInfo = null;
        foreach (var segment in path.Segments)
        {
            var memberInfos = currentType.GetMember(segment.Name, MemberTypes.Method | MemberTypes.Property, BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy);
            var cardinality = memberInfos.ByCardinality();
            switch (cardinality)
            {
                case Empty<MemberInfo> empty:
                    break;
                case Multiple<MemberInfo> multiple:
                    var valueIds = segment.Arguments?.Items ?? [];
                    var candidates = multiple.Items.OfType<MethodInfo>()
                        .Select(methodInfo => (methodInfo, Parameters: methodInfo.GetParameters()))
                        .Where(x => x.Parameters.Length == valueIds.Count)
                        .ToArray();

                    // Any value fits a string or an object parameter, so an overload with a more specific parameter wins.
                    var methodInfo = candidates.FirstOrDefault(x => IsMatch(x.Parameters, valueIds, formatProvider, false)).methodInfo
                                     ?? candidates.FirstOrDefault(x => IsMatch(x.Parameters, valueIds, formatProvider, true)).methodInfo;
                    memberInfo = methodInfo;
                    if (methodInfo.HasValue)
                    {
                        currentType = methodInfo.ReturnType;
                    }

                    break;
                case Single<MemberInfo> single:
                    if (single.Item is MethodInfo singleMethodInfo)
                    {
                        memberInfo = singleMethodInfo;
                        currentType = singleMethodInfo.ReturnType;
                    }
                    else if (single.Item is PropertyInfo propertyInfo)
                    {
                        memberInfo = propertyInfo;
                        currentType = propertyInfo.PropertyType;
                    }

                    break;
            }
        }

        return memberInfo;
    }

    [RequiresUnreferencedCode(TrimmingMessages.ResolvesTypesByName)]
    private static bool IsMatch(ParameterInfo[] parameterInfos, ValueArray<Argument> arguments, IFormatProvider formatProvider, bool acceptText)
    {
        return parameterInfos.Zip(arguments).All(x =>
        {
            return IsMatch(x.First.ParameterType, x.Second.ValueId, formatProvider, acceptText);
        });
    }

    [RequiresUnreferencedCode(TrimmingMessages.ResolvesTypesByName)]
    private static bool IsMatch(Type parameterType, ValueId valueId, IFormatProvider formatProvider, bool acceptText)
    {
        return valueId.Metadata.HasValue
            ? parameterType.IsAssignableFrom(Source.Parse(valueId.Metadata, CultureInfo.InvariantCulture).TryGetType().Value)
            : IsMatch(parameterType, valueId.Value, formatProvider, acceptText);
    }

    [RequiresUnreferencedCode(TrimmingMessages.ResolvesTypesByName)]
    private static bool IsMatch(Type keyType, Type valueType, ComplexValue entry, IFormatProvider formatProvider, bool acceptText)
    {
        return entry.Items is [{ Name: ValueConverter.EntryKey } key, { Name: ValueConverter.EntryValue } value]
               && IsMatch(keyType, key.ValueId, formatProvider, acceptText)
               && IsMatch(valueType, value.ValueId, formatProvider, acceptText);
    }

    [RequiresUnreferencedCode(TrimmingMessages.ResolvesTypesByName)]
    private static bool IsMatch(Type parameterType, ArrayValue arrayValue, IFormatProvider formatProvider, bool acceptText)
    {
        if (parameterType == typeof(object))
        {
            return acceptText;
        }

        if (ValueConverter.GetEntryTypes(parameterType) is var (keyType, valueType))
        {
            return arrayValue.Items.All(x => x.Value is ComplexValue entry && IsMatch(keyType, valueType, entry, formatProvider, acceptText));
        }

        var itemType = ValueConverter.GetItemType(parameterType) ?? typeof(object);
        return ValueConverter.IsList(parameterType) && arrayValue.Items.All(x => IsMatch(itemType, x, formatProvider, acceptText));
    }

    [RequiresUnreferencedCode(TrimmingMessages.ResolvesTypesByName)]
    private static bool IsMatch(Type parameterType, IValue value, IFormatProvider formatProvider, bool acceptText)
    {
        var valueType = Nullable.GetUnderlyingType(parameterType) ?? parameterType;
        return value switch
        {
            LiteralValue literalValue => literalValue.Value == LiteralValue.Null && (!parameterType.IsValueType || valueType != parameterType),
            ScalarValue scalarValue => valueType == typeof(string) || valueType == typeof(object)
                ? acceptText
                : CanParse(valueType, scalarValue.Value, formatProvider),
            ComplexValue complexValue => ValueConverter.GetEntryTypes(valueType) is var (entryKeyType, entryValueType) && IsMatch(entryKeyType, entryValueType, complexValue, formatProvider, acceptText),
            ArrayValue arrayValue => IsMatch(parameterType, arrayValue, formatProvider, acceptText),
        };
    }

    [RequiresUnreferencedCode(TrimmingMessages.ResolvesTypesByName)]
    private static bool CanParse(Type type, string value, IFormatProvider formatProvider)
    {
        const string parseName = "Parse";
        const BindingFlags publicStatic = BindingFlags.Public | BindingFlags.Static;
        object[] parameters = [value, formatProvider];
        var parseMethod = type.GetMethod(parseName, publicStatic, [typeof(string), typeof(IFormatProvider)]);
        if (!parseMethod.HasValue)
        {
            parameters = [value];
            parseMethod = type.GetMethod(parseName, publicStatic, [typeof(string)]);
        }

        try
        {
            return type.IsInstanceOfType(parseMethod?.Invoke(null, BindingFlags.DoNotWrapExceptions, null, parameters, null));
        }
        catch (Exception exception) when (exception is FormatException or OverflowException or ArgumentException)
        {
            return false;
        }
    }
}