// --------------------------------------------------------------------------------------------------------------------
// <copyright file="NotificationOwnerModel.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Notifications.Generator;

/// <summary>
/// What is needed to generate TargetSubscriptions for a partial class.
/// </summary>
/// <param name="HintName">The hint name of the generated file.</param>
/// <param name="Namespace">The namespace, or an empty string for the global namespace.</param>
/// <param name="Declarations">The partial declarations from the outermost type to the target type, one per line, such as <c>partial class Outer&lt;T&gt;</c>.</param>
internal sealed record NotificationOwnerModel(string HintName, string Namespace, string Declarations);
