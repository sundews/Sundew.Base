// --------------------------------------------------------------------------------------------------------------------
// <copyright file="UriText.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Identification.Parsing;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// Converts between the text of <see cref="Id"/>s and <see cref="Uri"/>s.
/// An uri has one path, one query and one fragment, and some characters of the grammar are always escaped in it, so the text differs in these ways:
/// <list type="bullet">
/// <item><description>A <c>^</c> in front of a literal is escaped. A string that looks like an escaped literal gets one more <c>%5E</c>.</description></item>
/// <item><description><c>;</c> separates the ids of an <see cref="IdRoute"/> and <c>@</c> starts the fragment of all but the last id, which uses the fragment of the uri.</description></item>
/// </list>
/// </summary>
internal static partial class UriText
{
    private const string EscapedLiteralSeparator = "%5E";
    private const char UriIdSeparator = ';';
    private const char UriFragmentSeparator = '@';
    private static readonly Uri RelativeBaseUri = new("https://localhost");

    public static Uri Create(string? scheme, string? userInfo, string? host, int port, IReadOnlyCollection<Id> ids)
    {
        var text = string.Join(UriIdSeparator, ids.Select((id, index) => GetText(id, index == ids.Count - 1 ? Grammar.FragmentSeparator : UriFragmentSeparator)));
        var (pathAndQuery, fragment) = Split(text, Grammar.FragmentSeparator);
        var (path, query) = Split(pathAndQuery, Grammar.ArgumentsSeparator);
        var isRelative = string.IsNullOrEmpty(scheme) && string.IsNullOrEmpty(host);
        if (isRelative)
        {
            host = RelativeBaseUri.Host;
        }

        if (string.IsNullOrEmpty(scheme))
        {
            scheme = Uri.UriSchemeHttps;
        }

        var pathPrefix = string.IsNullOrEmpty(host) ? "///" : string.Empty;
        const int noPort = -1;
        var uri = new UriBuilder(scheme, host, port > 0 ? port : noPort, pathPrefix + path)
        {
            UserName = userInfo,
            Query = query,
            Fragment = fragment,
        }.Uri;
        return isRelative ? new Uri(uri.PathAndQuery + uri.Fragment, UriKind.Relative) : uri;
    }

    public static string GetIdText(Uri uri)
    {
        uri = ToAbsolute(uri);
        return ToGrammar(GetPathAndQuery(uri) + GetPart(uri.Fragment));
    }

    public static string GetIdRouteText(Uri uri)
    {
        uri = ToAbsolute(uri);
        var pathAndQuery = GetPathAndQuery(uri)
            .Replace(UriIdSeparator, Grammar.IdSeparator)
            .Replace(UriFragmentSeparator, Grammar.FragmentSeparator);
        return ToGrammar(pathAndQuery + GetPart(uri.Fragment));
    }

    private static Uri ToAbsolute(Uri uri)
    {
        // Only an absolute uri can be split into its parts.
        return uri.IsAbsoluteUri ? uri : new Uri(RelativeBaseUri, uri);
    }

    private static string GetText(Id id, char fragmentSeparator)
    {
        var stringBuilder = new StringBuilder();
        id.AppendInto(stringBuilder, fragmentSeparator);
        var text = EscapedLiteralRegex().Replace(stringBuilder.ToString(), EscapedLiteralSeparator + "$0");
        return text.Replace(Grammar.LiteralSeparator.ToString(), EscapedLiteralSeparator);
    }

    private static string ToGrammar(string text)
    {
        text = NameCharactersRegex().Replace(text, match => Uri.UnescapeDataString(match.Value));
        return EscapedLiteralRegex().Replace(
            text,
            match =>
            {
                var remaining = match.Value.Substring(EscapedLiteralSeparator.Length);
                return remaining.StartsWith('%') ? remaining : Grammar.LiteralSeparator + remaining;
            });
    }

    private static string GetPathAndQuery(Uri uri)
    {
        var path = uri.AbsolutePath;
        if (path.StartsWith(Grammar.PathSegmentSeparator))
        {
            path = path.Substring(1);
        }

        return path.TrimEnd(Grammar.PathSegmentSeparator) + GetPart(uri.Query);
    }

    private static string GetPart(string part)
    {
        // A lone ? or # has no arguments after it.
        return part.Length > 1 ? part : string.Empty;
    }

    private static (string First, string Second) Split(string text, char separator)
    {
        var index = text.IndexOf(separator);
        return index < 0 ? (text, string.Empty) : (text.Substring(0, index), text.Substring(index + 1));
    }

    /// <summary>Matches a whole value that consists of one or more escaped <c>^</c> and the text of a literal.</summary>
    [GeneratedRegex(@"(?<=^|[=\[,(&?#@])(?:%5[Ee])+(?:null|empty|[0-9]+)(?=[),\]&#>@]|$)")]
    private static partial Regex EscapedLiteralRegex();

    /// <summary>Matches escaped characters without a meaning in the grammar, as names are not unescaped when they are parsed.</summary>
    [GeneratedRegex("(?:%[89A-Fa-f][0-9A-Fa-f])+|%(?!2[1345689CcFf]|3[BbDdEeFf]|40|5[BbDdEe]|7[EeFf])[2-7][0-9A-Fa-f]")]
    private static partial Regex NameCharactersRegex();
}
