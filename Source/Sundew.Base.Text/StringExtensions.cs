// --------------------------------------------------------------------------------------------------------------------
// <copyright file="StringExtensions.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Text;

using System;
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

/// <summary>
/// Extends the string with extension methods.
/// </summary>
public static class StringExtensions
{
#if NET8_0_OR_GREATER
    /// <summary>
    /// The characters for which <see cref="char.IsWhiteSpace(char)"/> is <c>true</c>.
    /// </summary>
    private static readonly SearchValues<char> WhitespaceCharacters = SearchValues.Create(
        "\u0009\u000A\u000B\u000C\u000D\u0020\u0085\u00A0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200A\u2028\u2029\u202F\u205F\u3000");
#endif

    /// <summary>
    /// Determines whether [is null or empty] [the specified input].
    /// </summary>
    /// <param name="input">The input.</param>
    /// <returns>
    ///   <c>true</c> if [is null or empty] [the specified input]; otherwise, <c>false</c>.
    /// </returns>
    [MethodImpl((MethodImplOptions)0x300)]
    public static bool IsNullOrEmpty([NotNullWhen(false)] this string? input)
    {
        return string.IsNullOrEmpty(input);
    }

    /// <summary>
    /// Toes the URI.
    /// </summary>
    /// <param name="path">The URI string.</param>
    /// <param name="uriKind">Kind of the URI.</param>
    /// <returns>The new Uri.</returns>
    public static Uri ToUri(this string path, UriKind uriKind = UriKind.RelativeOrAbsolute)
    {
        return new Uri(path, uriKind);
    }

    /// <summary>
    /// Removes the whitespace, meaning every character for which <see cref="char.IsWhiteSpace(char)"/> is <c>true</c>.
    /// </summary>
    /// <param name="input">The input.</param>
    /// <returns>The input without whitespace, or the input itself when it contains none.</returns>
    public static string RemoveWhitespace(this string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return input;
        }

        var remaining = input.AsSpan();
        var index = IndexOfWhitespace(remaining);
        if (index < 0)
        {
            return input;
        }

#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP
        const int maxStackLength = 256;
        char[]? rentedBuffer = null;
        Span<char> buffer = input.Length <= maxStackLength
            ? stackalloc char[maxStackLength]
            : (rentedBuffer = ArrayPool<char>.Shared.Rent(input.Length));
#else
        var array = new char[input.Length];
        Span<char> buffer = array;
#endif
        var written = 0;
        while (index >= 0)
        {
            remaining.Slice(0, index).CopyTo(buffer.Slice(written));
            written += index;
            remaining = remaining.Slice(index + 1);
            index = IndexOfWhitespace(remaining);
        }

        remaining.CopyTo(buffer.Slice(written));
        written += remaining.Length;
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP
        var result = new string(buffer.Slice(0, written));
        if (rentedBuffer != null)
        {
            ArrayPool<char>.Shared.Return(rentedBuffer);
        }

        return result;
#else
        return new string(array, 0, written);
#endif
    }

    /// <summary>
    /// Replaces text at the given index.
    /// </summary>
    /// <param name="input">The input.</param>
    /// <param name="startIndex">The start index.</param>
    /// <param name="replacement">The replacement.</param>
    /// <returns>The new string.</returns>
    public static string ReplaceAt(this string input, int startIndex, string replacement)
    {
        VerifyBounds(input, startIndex, replacement.Length);

        return ReplaceAtUnsafe(input, startIndex, replacement, replacement.Length);
    }

    /// <summary>
    /// Replaces text at the given index by the given length.
    /// </summary>
    /// <param name="input">The input.</param>
    /// <param name="startIndex">The start index.</param>
    /// <param name="replacement">The replacement.</param>
    /// <param name="length">The length.</param>
    /// <returns>
    /// The new string.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">length.</exception>
    public static string ReplaceAt(this string input, int startIndex, string replacement, int length)
    {
        if (length < 0 || replacement.Length < length)
        {
            throw new ArgumentOutOfRangeException(nameof(length), length, $"The length: {length} is not between 0 and the replacement length: {replacement.Length}.");
        }

        VerifyBounds(input, startIndex, length);

        return ReplaceAtUnsafe(input, startIndex, replacement, length);
    }

    /// <summary>Gets a string where the first letter is lowercase.</summary>
    /// <param name="input">The input.</param>
    /// <returns>The uncapitalized string.</returns>
    public static string Uncapitalize(this string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return input;
        }

        return input.ToLower(0, 1, CultureInfo.CurrentCulture);
    }

    /// <summary>Gets a string where the first letter is lowercase.</summary>
    /// <param name="input">The input.</param>
    /// <param name="cultureInfo">The culture info.</param>
    /// <returns>The capitalized string.</returns>
    public static string Uncapitalize(this string input, CultureInfo cultureInfo)
    {
        if (string.IsNullOrEmpty(input))
        {
            return input;
        }

        return input.ToLower(0, 1, cultureInfo);
    }

    /// <summary>Gets a string where the letters from the start index are lowercase.</summary>
    /// <param name="input">The input.</param>
    /// <param name="startIndex">The start index.</param>
    /// <param name="cultureInfo">The culture info.</param>
    /// <returns>The capitalized string.</returns>
    public static string ToLower(this string input, int startIndex, CultureInfo? cultureInfo = default)
    {
        return input.ToLower(startIndex, input.Length - startIndex, cultureInfo);
    }

    /// <summary>Gets a string where the letters within the range are lowercase.</summary>
    /// <param name="input">The input.</param>
    /// <param name="startIndex">The start index.</param>
    /// <param name="length">The length.</param>
    /// <param name="cultureInfo">The culture info.</param>
    /// <returns>The new string.</returns>
    public static string ToLower(this string input, int startIndex, int length, CultureInfo? cultureInfo = default)
    {
        VerifyBounds(input, startIndex, length);
        if (length == 0)
        {
            return input;
        }

        for (int i = 0; i < length; i++)
        {
            if (!char.IsLower(input[i]))
            {
                return PrivateToLower(input, startIndex, length, cultureInfo ?? CultureInfo.CurrentCulture);
            }
        }

        return input;
    }

    /// <summary>Capitalizes the specified culture information.</summary>
    /// <param name="input">The input.</param>
    /// <returns>The capitalized string.</returns>
    public static string Capitalize(this string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return input;
        }

        return input.ToUpper(0, 1, CultureInfo.CurrentCulture);
    }

    /// <summary>Capitalizes the specified culture information.</summary>
    /// <param name="input">The input.</param>
    /// <param name="cultureInfo">The culture information.</param>
    /// <returns>The capitalized string.</returns>
    public static string Capitalize(this string input, CultureInfo cultureInfo)
    {
        if (string.IsNullOrEmpty(input))
        {
            return input;
        }

        return input.ToUpper(0, 1, cultureInfo);
    }

    /// <summary>Gets a string where the letters from the start index are uppercase.</summary>
    /// <param name="input">The input.</param>
    /// <param name="startIndex">The start index.</param>
    /// <param name="cultureInfo">The culture info.</param>
    /// <returns>The capitalized string.</returns>
    public static string ToUpper(this string input, int startIndex, CultureInfo? cultureInfo = null)
    {
        return input.ToUpper(startIndex, input.Length - startIndex, cultureInfo);
    }

    /// <summary>Gets a string where the letters within the range are uppercase.</summary>
    /// <param name="input">The input.</param>
    /// <param name="startIndex">The start index.</param>
    /// <param name="length">The length.</param>
    /// <param name="cultureInfo">The culture info.</param>
    /// <returns>The capitalized string.</returns>
    public static string ToUpper(this string input, int startIndex, int length, CultureInfo? cultureInfo = default)
    {
        VerifyBounds(input, startIndex, length);
        if (length == 0)
        {
            return input;
        }

        for (int i = startIndex; i < length; i++)
        {
            if (!char.IsUpper(input[i]))
            {
                return PrivateToUpper(input, startIndex, length, cultureInfo ?? CultureInfo.CurrentCulture);
            }
        }

        return input;
    }

    /// <summary>
    /// Aligns the specified value to the left and limits the length.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="length">The length.</param>
    /// <param name="paddingCharacter">The padding character.</param>
    /// <param name="limit">The limit.</param>
    /// <returns>
    /// The string with the fixed length.
    /// </returns>
    public static string AlignLeftAndLimit(this string value, int length, char paddingCharacter, Limit limit = default)
    {
        return value.AlignAndLimit(length, paddingCharacter, Alignment.Left, limit);
    }

    /// <summary>
    /// Aligns the specified value to the right and limits the length.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="length">The length.</param>
    /// <param name="paddingCharacter">The padding character.</param>
    /// <param name="limit">The limit.</param>
    /// <returns>
    /// The string with the fixed length.
    /// </returns>
    public static string AlignRightAndLimit(this string value, int length, char paddingCharacter, Limit limit = default)
    {
        return value.AlignAndLimit(length, paddingCharacter, Alignment.Right, limit);
    }

    /// <summary>
    /// Fixes the length.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="length">The length.</param>
    /// <param name="paddingCharacter">The padding character.</param>
    /// <param name="alignment">The pad side.</param>
    /// <param name="limit">The limit.</param>
    /// <returns>
    /// The string with the fixed length.
    /// </returns>
    public static string AlignAndLimit(this string value, int length, char paddingCharacter, Alignment alignment, Limit limit)
    {
        var stringBuilder = new StringBuilder();
        stringBuilder.Append(value, length, paddingCharacter, alignment, limit);
        return stringBuilder.ToString();
    }

    private static int IndexOfWhitespace(ReadOnlySpan<char> text)
    {
#if NET8_0_OR_GREATER
        return text.IndexOfAny(WhitespaceCharacters);
#else
        for (var index = 0; index < text.Length; index++)
        {
            if (char.IsWhiteSpace(text[index]))
            {
                return index;
            }
        }

        return -1;
#endif
    }

    private static void VerifyBounds(string input, int startIndex, int length)
    {
        if (startIndex < 0 || input.Length < startIndex)
        {
            throw new ArgumentOutOfRangeException(nameof(startIndex), startIndex, $"The startIndex: {startIndex} is not within 0 and the length of the input: {input.Length}.");
        }

        if (input.Length < startIndex + length)
        {
            throw new ArgumentOutOfRangeException(nameof(length), length, $"The length: {length} at the startIndex: {startIndex} exceeds the input length: {input.Length}.");
        }
    }

    private static string ReplaceAtUnsafe(this string input, int startIndex, string replacement, int length)
    {
        unsafe
        {
            fixed (char* inputPointer = input)
            {
                var newString = new string(inputPointer, 0, input.Length);
                fixed (char* newStringPointer = newString)
                {
                    fixed (char* replacementPointer = replacement)
                    {
                        var startPointer = newStringPointer + startIndex;
                        Unsafe.CopyBlock(startPointer, replacementPointer, (uint)length << 1);
                        return newString;
                    }
                }
            }
        }
    }

    private static string PrivateToUpper(string input, in int startIndex, in int length, CultureInfo cultureInfo)
    {
        unsafe
        {
            fixed (char* inputPointer = input)
            {
                var value = new string(inputPointer, 0, input.Length);
                fixed (char* fixedPointer = value)
                {
                    var pointer = fixedPointer + startIndex;
                    for (int i = 0; i < length; i++)
                    {
                        *pointer = cultureInfo.TextInfo.ToUpper(*pointer);
                        pointer++;
                    }

                    return value;
                }
            }
        }
    }

    private static string PrivateToLower(string input, in int startIndex, int length, CultureInfo cultureInfo)
    {
        unsafe
        {
            fixed (char* inputPointer = input)
            {
                var value = new string(inputPointer, 0, input.Length);
                fixed (char* fixedPointer = value)
                {
                    var pointer = fixedPointer + startIndex;
                    for (int i = 0; i < length; i++)
                    {
                        *pointer = cultureInfo.TextInfo.ToLower(*pointer);
                        pointer++;
                    }

                    return value;
                }
            }
        }
    }
}