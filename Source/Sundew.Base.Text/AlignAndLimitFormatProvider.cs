// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AlignAndLimitFormatProvider.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Text;

using System;
using System.Globalization;
using System.Text;

/// <summary>
/// Format provider for padding and limiting text.
/// </summary>
/// <remarks>
/// <para>The format of a format item, the text after <c>:</c> in <c>{0:format}</c>, is one of:</para>
/// <list type="bullet">
/// <item><description>
/// <c>Length,PaddingCharacter Alignment Limit[LimitMarker][:ValueFormat]</c>, for example <c>{0:12,-=&lt;&gt;D:N2}</c>, which formats the value,
/// pads it to Length characters and cuts it when it is longer:
/// Length is ASCII digits, PaddingCharacter is any character,
/// Alignment is <c>&lt;</c> (left), <c>&gt;</c> (right), <c>=</c> or <c>=&lt;</c> (centre, extra padding on the right) or <c>=&gt;</c> (centre, extra padding on the left),
/// Limit is <c>&lt;</c> (cut the start) or <c>&gt;</c> (cut the end),
/// LimitMarker is either <c>|</c> followed by the text that marks the cut, up to the next <c>:</c>, or a single <c>D</c> (three dots) or <c>E</c> (an ellipsis),
/// and ValueFormat is the rest of the format, passed to the value.
/// Alignment and limit are mirrored for right-to-left cultures.
/// </description></item>
/// <item><description><c>ValueFormat</c> or <c>:ValueFormat</c>, for example <c>{0:N2}</c> or <c>{0::N2}</c>, which only formats the value. A value format that starts with <c>:</c> must be written as <c>::</c>.</description></item>
/// <item><description>No format, for example <c>{0}</c>, which formats the value as <see cref="string.Format(IFormatProvider, string, object)"/> would.</description></item>
/// </list>
/// <para>
/// A format that starts with ASCII digits, <c>,</c>, any character and <c>&lt;</c>, <c>&gt;</c> or <c>=</c> is read as the first form,
/// and a <see cref="FormatException"/> is thrown when the rest does not follow it.
/// </para>
/// </remarks>
/// <seealso cref="System.IFormatProvider" />
/// <seealso cref="System.ICustomFormatter" />
public class AlignAndLimitFormatProvider : IFormatProvider, ICustomFormatter
{
    private const string AlignCenter = "=";
    private const string AlignCenterLeft = "=<";
    private const string AlignCenterRight = "=>";
    private const string Left = "<";
    private const string Right = ">";
    private const string Dots = "D";
    private const string Epsilon = "E";
    private const string FormatPlaceholder = "{0}";

    private readonly IFormatProvider formatProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="AlignAndLimitFormatProvider"/> class.
    /// </summary>
    public AlignAndLimitFormatProvider()
        : this(CultureInfo.CurrentCulture)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AlignAndLimitFormatProvider" /> class.
    /// </summary>
    /// <param name="formatProvider">The format provider.</param>
    public AlignAndLimitFormatProvider(IFormatProvider? formatProvider)
    {
        this.formatProvider = formatProvider ?? CultureInfo.CurrentCulture;
    }

    /// <summary>
    /// Converts the value of a specified object to an equivalent string representation using specified format and culture-specific formatting information.
    /// </summary>
    /// <param name="format">A format string containing formatting specifications.</param>
    /// <param name="arg">An object to format.</param>
    /// <param name="formatProvider">An object that supplies format information about the current instance.</param>
    /// <returns>
    /// The string representation of the value of <paramref name="arg" />, formatted as specified by <paramref name="format" /> and <paramref name="formatProvider" />.
    /// </returns>
    public string Format(string? format, object? arg, IFormatProvider? formatProvider)
    {
        var specification = FormatSpecification.Parse(format);
        if (specification.Length == null)
        {
            return GetValue(arg, specification.ValueFormat, this.formatProvider);
        }

        var length = int.Parse(specification.Length, CultureInfo.InvariantCulture);
        var paddingCharacter = specification.PaddingCharacter;
        var alignment = GetAlignment(specification.Alignment!);
        var limit = GetLimit(specification.Limit!, specification.LimitMode, specification.LimitString);
        var stringBuilder = new StringBuilder();
        string value = GetValue(arg, specification.ValueFormat, this.formatProvider);

        var isRightToLeft = this.formatProvider is CultureInfo cultureInfo && cultureInfo.TextInfo.IsRightToLeft;
        return stringBuilder.Append(value, length, paddingCharacter, alignment, limit, isRightToLeft).ToString();
    }

    /// <summary>
    /// Returns an object that provides formatting services for the specified type.
    /// </summary>
    /// <param name="formatType">An object that specifies the type of format object to return.</param>
    /// <returns>
    /// An instance of the object specified by <paramref name="formatType" />, if the <see cref="T:System.IFormatProvider" /> implementation can supply that type of object; otherwise, <see langword="null" />.
    /// </returns>
    public object GetFormat(Type? formatType)
    {
        if (formatType == typeof(ICustomFormatter))
        {
            return this;
        }

        return default!;
    }

    private static string GetValue(object? value, string? valueFormat, IFormatProvider? formatProvider)
    {
        value ??= string.Empty;

        if (!string.IsNullOrEmpty(valueFormat))
        {
            if (value is IFormattable formattable)
            {
                return formattable.ToString(valueFormat, formatProvider);
            }

            // Like string.Format, without building a composite format from the value format, which may contain braces.
            return formatProvider?.GetFormat(typeof(ICustomFormatter)) is ICustomFormatter customFormatter
                ? customFormatter.Format(valueFormat, value, formatProvider) ?? value.ToString() ?? string.Empty
                : value.ToString() ?? string.Empty;
        }

        return string.Format(formatProvider, FormatPlaceholder, value);
    }

    private static Limit GetLimit(string limit, string? limitMode, string? limitString)
    {
        var isLeft = limit switch
        {
            Right => false,
            Left => true,
            _ => throw new FormatException($"Invalid limit: {limit}.{Environment.NewLine}Supported values: >, <"),
        };

        if (limitString != null)
        {
            return Text.Limit.With(isLeft, limitString);
        }

        if (limitMode != null)
        {
            return limitMode switch
            {
                Dots => Text.Limit.WithDots(isLeft),
                Epsilon => Text.Limit.WithEpsilon(isLeft),
                _ => throw new FormatException(
                    $"Invalid limit mode: {limitMode}.{Environment.NewLine}Supported values: E=>Epsilon, D=>Dots"),
            };
        }

        return Text.Limit.With(isLeft);
    }

    private static Alignment GetAlignment(string value)
    {
        return value switch
        {
            AlignCenter => Text.Alignment.CenterLeft,
            AlignCenterLeft => Text.Alignment.CenterLeft,
            AlignCenterRight => Text.Alignment.CenterRight,
            Right => Text.Alignment.Right,
            Left => Text.Alignment.Left,
            _ => throw new FormatException($"Invalid alignment: {value}.{Environment.NewLine}Supported values: =>, =<, >, <"),
        };
    }

    /// <summary>
    /// The parts of a format, as described on <see cref="AlignAndLimitFormatProvider"/>.
    /// </summary>
    private readonly struct FormatSpecification
    {
        private const string ExpectedFormat = "<Length>,<PaddingCharacter><Alignment (< | > | = | =< | =>)><Limit (< | >)>[|<LimitString> or <LimitMode (D | E)>][:<ValueFormat>]";

        private FormatSpecification(string? length, char paddingCharacter, string? alignment, string? limit, string? limitString, string? limitMode, string? valueFormat)
        {
            this.Length = length;
            this.PaddingCharacter = paddingCharacter;
            this.Alignment = alignment;
            this.Limit = limit;
            this.LimitString = limitString;
            this.LimitMode = limitMode;
            this.ValueFormat = valueFormat;
        }

        /// <summary>
        /// Gets the length digits, or <c>null</c> when the format has no alignment and limit part.
        /// </summary>
        public string? Length { get; }

        /// <summary>
        /// Gets the padding character.
        /// </summary>
        public char PaddingCharacter { get; }

        /// <summary>
        /// Gets the alignment text.
        /// </summary>
        public string? Alignment { get; }

        /// <summary>
        /// Gets the limit text.
        /// </summary>
        public string? Limit { get; }

        /// <summary>
        /// Gets the text that marks where the value was cut, or <c>null</c>.
        /// </summary>
        public string? LimitString { get; }

        /// <summary>
        /// Gets the limit mode, or <c>null</c>.
        /// </summary>
        public string? LimitMode { get; }

        /// <summary>
        /// Gets the format for the value, or <c>null</c>.
        /// </summary>
        public string? ValueFormat { get; }

        /// <summary>
        /// Parses the specified format.
        /// </summary>
        /// <param name="format">The format.</param>
        /// <returns>The format specification.</returns>
        /// <exception cref="FormatException">Text that is not a value format follows the alignment and limit part.</exception>
        public static FormatSpecification Parse(string? format)
        {
            if (string.IsNullOrEmpty(format))
            {
                return default;
            }

            var position = 0;
            if (!TryParseAlignAndLimit(format!, ref position, out var lengthEnd, out var alignmentStart, out var limitStart))
            {
                if (alignmentStart > 0)
                {
                    throw new FormatException($"The format: {format} is missing a limit at index {position}.{Environment.NewLine}Expected format: {ExpectedFormat}");
                }

                // Only a value format, with the leading ':' of earlier versions still accepted.
                return new FormatSpecification(null, default, null, null, null, null, format![0] == ':' ? format.Substring(1) : format);
            }

            string? limitString = null;
            string? limitMode = null;
            if (position < format!.Length && format[position] == '|')
            {
                var limitStringStart = position + 1;
                position = format.IndexOf(':', limitStringStart);
                if (position < 0)
                {
                    position = format.Length;
                }

                limitString = format.Substring(limitStringStart, position - limitStringStart);
            }
            else if (position < format.Length && format[position] != ':')
            {
                limitMode = format.Substring(position, 1);
                position++;
            }

            string? valueFormat = null;
            if (position < format.Length)
            {
                if (format[position] != ':')
                {
                    throw new FormatException($"The format: {format} was invalid at index {position}.{Environment.NewLine}Expected format: {ExpectedFormat}");
                }

                valueFormat = format.Substring(position + 1);
            }

            return new FormatSpecification(
                format.Substring(0, lengthEnd),
                format[lengthEnd + 1],
                format.Substring(alignmentStart, limitStart - alignmentStart),
                format.Substring(limitStart, 1),
                limitString,
                limitMode,
                valueFormat);
        }

        /// <summary>
        /// Tries to parse the alignment and limit part.
        /// </summary>
        /// <returns><c>true</c> if the part was found; otherwise <c>false</c>, with <paramref name="alignmentStart"/> above zero when the format has length, padding and alignment, but no limit.</returns>
        private static bool TryParseAlignAndLimit(string format, ref int position, out int lengthEnd, out int alignmentStart, out int limitStart)
        {
            alignmentStart = 0;
            limitStart = 0;
            while (position < format.Length && format[position] is >= '0' and <= '9')
            {
                position++;
            }

            lengthEnd = position;
            if (lengthEnd == 0 || position + 2 >= format.Length || format[position] != ',' || !IsAlignOrLimit(format[position + 2], true))
            {
                return false;
            }

            alignmentStart = position + 2;
            position = alignmentStart + 1;

            // The second alignment character is only taken when a limit character follows it.
            if (position + 1 < format.Length && IsAlignOrLimit(format[position], false) && IsAlignOrLimit(format[position + 1], false))
            {
                position++;
            }

            if (position >= format.Length || !IsAlignOrLimit(format[position], false))
            {
                return false;
            }

            limitStart = position;
            position++;
            return true;
        }

        private static bool IsAlignOrLimit(char character, bool allowCenter)
        {
            return character is '<' or '>' || (allowCenter && character == '=');
        }
    }
}
