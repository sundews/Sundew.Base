// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DelegateEventSubscribeBenchmark.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.Base.Development.PerformanceBenchmark.Notifications;

using System;
using System.Threading;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using Sundew.Base.Notifications;

/// <summary>
/// Compares subscribing many subscribers to a <see cref="DelegateEvent{TEvent}"/> with subscribing them to a plain .NET event and to
/// the <see cref="PreviousDelegateEvent{TEvent}"/>.
/// </summary>
/// <remarks>
/// Each operation starts from a new event and subscribes <see cref="Subscribers"/> subscribers, each an object of its own as a
/// view model or a live translation would be, so the numbers include creating the subscribers. Both events append to spare
/// capacity when subscribing: the runtime grows a multicast delegate's invocation list in place when it can, and the delegate event
/// keeps an array with room to spare. The delegate event pays for a subscription and a weak reference per subscriber on top.
/// The unsubscribe benchmarks then remove the subscribers in the order they subscribed. A plain event's <c>-=</c> searches the
/// invocation list from the end and copies the rest into a new one, so unsubscribing everyone grows with the square of the number
/// of subscribers; the delegate event only clears the handler and drops the entry on its next copy. The previous delegate event
/// copied its whole array of weak references on every subscribe and unsubscribe.
/// </remarks>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class DelegateEventSubscribeBenchmark
{
    private readonly object @event = new();

    /// <summary>
    /// Gets or sets the number of subscribers.
    /// </summary>
    [Params(10, 100, 1_000, 10_000)]
    public int Subscribers { get; set; }

    /// <summary>
    /// Subscribes to a plain .NET event and raises it once.
    /// </summary>
    /// <returns>The event, so that nothing is optimized away.</returns>
    [Benchmark(Baseline = true)]
    [BenchmarkCategory("Subscribe")]
    public PlainEventSource PlainEvent()
    {
        var source = new PlainEventSource();
        for (var i = 0; i < this.Subscribers; i++)
        {
            source.Raised += new PlainSubscriber().OnRaised;
        }

        source.Raise(this.@event);
        return source;
    }

    /// <summary>
    /// Subscribes to a delegate event and raises it once.
    /// </summary>
    /// <returns>The owners, so that the subscriptions stay alive until the operation ends.</returns>
    [Benchmark]
    [BenchmarkCategory("Subscribe")]
    public Owner[] DelegateEvent()
    {
        var delegateEvent = new DelegateEvent<object>();
        var owners = new Owner[this.Subscribers];
        for (var i = 0; i < owners.Length; i++)
        {
            owners[i] = new Owner(delegateEvent);
        }

        delegateEvent.Raise(this.@event);
        return owners;
    }

    /// <summary>
    /// Subscribes to the previous delegate event and raises it once.
    /// </summary>
    /// <returns>The owners, so that the subscriptions stay alive until the operation ends.</returns>
    [Benchmark]
    [BenchmarkCategory("Subscribe")]
    public Owner[] PreviousDelegateEvent()
    {
        var delegateEvent = new PreviousDelegateEvent<object>();
        var owners = new Owner[this.Subscribers];
        for (var i = 0; i < owners.Length; i++)
        {
            owners[i] = new Owner(delegateEvent);
        }

        delegateEvent.Raise(this.@event);
        return owners;
    }

    /// <summary>
    /// Subscribes to a plain .NET event and unsubscribes again in the same order.
    /// </summary>
    /// <returns>The event, so that nothing is optimized away.</returns>
    [Benchmark(Baseline = true)]
    [BenchmarkCategory("SubscribeAndUnsubscribe")]
    public PlainEventSource PlainEventUnsubscribe()
    {
        var source = new PlainEventSource();
        var handlers = new Action<object>[this.Subscribers];
        for (var i = 0; i < handlers.Length; i++)
        {
            handlers[i] = new PlainSubscriber().OnRaised;
            source.Raised += handlers[i];
        }

        for (var i = 0; i < handlers.Length; i++)
        {
            source.Raised -= handlers[i];
        }

        return source;
    }

    /// <summary>
    /// Subscribes to a delegate event and unsubscribes again in the same order.
    /// </summary>
    /// <returns>The event, so that nothing is optimized away.</returns>
    [Benchmark]
    [BenchmarkCategory("SubscribeAndUnsubscribe")]
    public DelegateEvent<object> DelegateEventUnsubscribe()
    {
        var delegateEvent = new DelegateEvent<object>();
        var owners = new Owner[this.Subscribers];
        for (var i = 0; i < owners.Length; i++)
        {
            owners[i] = new Owner(delegateEvent);
        }

        for (var i = 0; i < owners.Length; i++)
        {
            owners[i].Subscription.Unsubscribe();
        }

        return delegateEvent;
    }

    /// <summary>
    /// Subscribes to the previous delegate event and unsubscribes again in the same order.
    /// </summary>
    /// <returns>The event, so that nothing is optimized away.</returns>
    [Benchmark]
    [BenchmarkCategory("SubscribeAndUnsubscribe")]
    public PreviousDelegateEvent<object> PreviousDelegateEventUnsubscribe()
    {
        var delegateEvent = new PreviousDelegateEvent<object>();
        var owners = new Owner[this.Subscribers];
        for (var i = 0; i < owners.Length; i++)
        {
            owners[i] = new Owner(delegateEvent);
        }

        for (var i = 0; i < owners.Length; i++)
        {
            owners[i].Subscription.Unsubscribe();
        }

        return delegateEvent;
    }

    /// <summary>
    /// A source with a plain .NET event.
    /// </summary>
    public sealed class PlainEventSource
    {
        /// <summary>
        /// Occurs when the event is raised.
        /// </summary>
        public event Action<object>? Raised;

        /// <summary>
        /// Raises the event.
        /// </summary>
        /// <param name="event">The event.</param>
        public void Raise(object @event)
        {
            this.Raised?.Invoke(@event);
        }
    }

    /// <summary>
    /// A subscriber to the plain .NET event.
    /// </summary>
    public sealed class PlainSubscriber
    {
        /// <summary>
        /// Gets the number of events received.
        /// </summary>
        public int Received { get; private set; }

        /// <summary>
        /// Handles the event.
        /// </summary>
        /// <param name="event">The event.</param>
        public void OnRaised(object @event)
        {
            this.Received++;
        }
    }

    /// <summary>
    /// A subscriber to the delegate event that owns its subscription.
    /// </summary>
    public sealed class Owner : INotificationOwner
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="Owner"/> class.
        /// </summary>
        /// <param name="delegateEvent">The event to subscribe to.</param>
        public Owner(DelegateEvent<object> delegateEvent)
        {
            this.Subscription = delegateEvent.Subscribe(this.OnRaised, this);
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="Owner"/> class.
        /// </summary>
        /// <param name="delegateEvent">The previous delegate event to subscribe to.</param>
        public Owner(PreviousDelegateEvent<object> delegateEvent)
        {
            this.Subscription = delegateEvent.Subscribe(this.OnRaised, this);
        }

        /// <summary>
        /// Gets the subscription.
        /// </summary>
        public Subscription Subscription { get; }

        /// <summary>
        /// Gets the number of events received.
        /// </summary>
        public int Received { get; private set; }

        /// <inheritdoc/>
        public Subscriptions TargetSubscriptions { get; } = new Subscriptions();

        private ValueTask OnRaised(object @event, Subscription subscription, CancellationToken cancellationToken)
        {
            this.Received++;
            return default;
        }
    }
}
