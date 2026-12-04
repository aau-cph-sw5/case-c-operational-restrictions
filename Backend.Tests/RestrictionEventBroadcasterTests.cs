using System.Runtime.CompilerServices;
using System.Text;

using Backend.Controllers;
using Backend.Data;
using Backend.Lifecycle;
using Backend.Models.DTOs;
using Backend.Models.Requests;
using Backend.Services;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Backend.Tests;

[Collection("SignatureService")]
public class RestrictionEventBroadcasterTests
{
    [Fact]
    public async Task PublishDeliversEventToActiveSubscriber()
    {
        var broadcaster = new RestrictionEventBroadcaster();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var expected = new RestrictionEventDto("created", Guid.NewGuid(), DateTime.UtcNow);

        var enumerator = broadcaster.SubscribeAsync(cts.Token).GetAsyncEnumerator(cts.Token);
        var moveNextTask = enumerator.MoveNextAsync().AsTask();

        broadcaster.Publish(expected);

        Assert.True(await moveNextTask);
        Assert.Equal(expected, enumerator.Current);

        cts.Cancel();
        await enumerator.DisposeAsync();
    }

    [Fact]
    public async Task PublishDeliversEventToAllActiveSubscribers()
    {
        const int subscriberCount = 3;
        var broadcaster = new RestrictionEventBroadcaster();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var expected = new RestrictionEventDto("updated", Guid.NewGuid(), DateTime.UtcNow);

        var enumerators = Enumerable.Range(0, subscriberCount)
            .Select(_ => broadcaster.SubscribeAsync(cts.Token).GetAsyncEnumerator(cts.Token))
            .ToList();
        var moveNextTasks = enumerators
            .Select(enumerator => enumerator.MoveNextAsync().AsTask())
            .ToList();

        broadcaster.Publish(expected);

        var results = await Task.WhenAll(moveNextTasks);

        Assert.All(results, Assert.True);
        Assert.All(enumerators, enumerator => Assert.Equal(expected, enumerator.Current));

        cts.Cancel();
        foreach (var enumerator in enumerators)
        {
            await enumerator.DisposeAsync();
        }
    }

    [Fact]
    public async Task CreateAndTransitionEmitRestrictionEvents()
    {
        var dbContext = TestDatabase.CreateSeededContext();
        var broadcaster = new RestrictionEventBroadcaster();
        var signatureService = new SignatureService(dbContext, broadcaster);
        var lifecycle = new RestrictionLifecycleService(
            new IRestrictionGuard[]
            {
                new StartDateIsFoundGuard(),
                new OperationalRestrictionIdIsFound(),
                new DescriptionTextIsFound(),
                new OriginatorSignatureIsFound(),
                new DutyOperationsManagerSignatureIsFound(),
                new ControlRoomSupervisorSignatureIsFound(),
                new OperatorsAreAssigned(),
                new ReturnedForChanges(),
                new CancelledRefused()
            });

        var restrictionService = new OperationalRestrictionService(
            lifecycle,
            new OperationalRestrictionRepository(dbContext),
            new RestrictionTransitionEventRepository(dbContext),
            new UnitOfWork(dbContext),
            signatureService,
            eventBroadcaster: broadcaster);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var received = new List<RestrictionEventDto>();
        var subscriberReady = new TaskCompletionSource();

        var listenTask = Task.Run(async () =>
        {
            await using var enumerator = broadcaster.SubscribeAsync(cts.Token).GetAsyncEnumerator(cts.Token);
            var nextTask = enumerator.MoveNextAsync().AsTask();
            subscriberReady.SetResult();

            if (await nextTask)
            {
                received.Add(enumerator.Current);
            }

            if (await enumerator.MoveNextAsync())
            {
                received.Add(enumerator.Current);
            }
        }, TestContext.Current.CancellationToken);

        await subscriberReady.Task;

        var created = await restrictionService.CreateRestrictionAsync(new CreateRestrictionRequest(
            CreatedBy: DbSeeder.AnnaId,
            Title: "SSE Test Restriction",
            Reference: "REF-SSE",
            StartDate: DateTime.UtcNow.AddHours(1),
            EndDate: DateTime.UtcNow.AddHours(2),
            SituationDescription: "Situation",
            RestrictionDescription: "Restriction",
            CancellationDescription: "Cancellation"));

        await restrictionService.SignOriginatorAndAdvanceToPendingApprovalAsync(created.Id, DbSeeder.AnnaId);

        await listenTask;

        Assert.Equal(2, received.Count);
        Assert.Equal("created", received[0].EventType);
        Assert.Equal(created.Id, received[0].RestrictionId);
        Assert.Equal("updated", received[1].EventType);
    }

    [Fact]
    public async Task SignatureServiceSignEmitsSignedEvent()
    {
        var dbContext = TestDatabase.CreateSeededContext();
        var broadcaster = new RestrictionEventBroadcaster();
        var signatureService = new SignatureService(dbContext, broadcaster);

        var restrictionId = dbContext.OperationalRestrictions.Select(restriction => restriction.RestrictionId).First();
        var requiredSignatures = signatureService.CreateRequiredSignatures(restrictionId);
        var required = requiredSignatures.First();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var enumerator = broadcaster.SubscribeAsync(cts.Token).GetAsyncEnumerator(cts.Token);
        var moveNextTask = enumerator.MoveNextAsync().AsTask();

        signatureService.Sign(required.Id, required.SigneeId);

        Assert.True(await moveNextTask);
        Assert.Equal("signed", enumerator.Current.EventType);
        Assert.Equal(restrictionId, enumerator.Current.RestrictionId);
    }

    [Fact]
    public async Task StreamEventsWritesSseHeadersAndPublishedEvent()
    {
        var dbContext = TestDatabase.CreateSeededContext();
        var broadcaster = new FakeSignalingRestrictionEventBroadcaster();
        var logger = new LoggerFactory().CreateLogger<RestrictionsController>();
        var lifecycle = new RestrictionLifecycleService(Array.Empty<IRestrictionGuard>());
        var restrictionService = new OperationalRestrictionService(
            lifecycle,
            new OperationalRestrictionRepository(dbContext),
            new RestrictionTransitionEventRepository(dbContext),
            new UnitOfWork(dbContext),
            new SignatureService(dbContext, broadcaster),
            eventBroadcaster: broadcaster);

        var responseBody = new MemoryStream();
        var httpContext = new DefaultHttpContext();
        httpContext.Response.Body = responseBody;

        var controller = new RestrictionsController(restrictionService, logger, broadcaster)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var streamTask = controller.StreamEvents(cts.Token);

        await broadcaster.Subscribed.Task.WaitAsync(cts.Token);
        var restrictionId = Guid.NewGuid();
        broadcaster.Publish(new RestrictionEventDto("created", restrictionId, DateTime.UtcNow));

        await broadcaster.FirstEventProcessed.Task.WaitAsync(cts.Token);
        cts.Cancel();
        await streamTask;

        Assert.Equal("text/event-stream", httpContext.Response.Headers.ContentType.ToString());
        var bodyText = Encoding.UTF8.GetString(responseBody.ToArray());
        Assert.Contains(": connected", bodyText);
        Assert.Contains("event: restriction-updated", bodyText);
        Assert.Contains(restrictionId.ToString(), bodyText);
    }


    private sealed class FakeSignalingRestrictionEventBroadcaster : IRestrictionEventBroadcaster
    {
        private readonly RestrictionEventBroadcaster _innerBroadcaster = new();

        public TaskCompletionSource Subscribed { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);


        public TaskCompletionSource FirstEventProcessed { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Publish(RestrictionEventDto restrictionEvent) =>
            _innerBroadcaster.Publish(restrictionEvent);

        public async IAsyncEnumerable<RestrictionEventDto> SubscribeAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await using var enumerator = _innerBroadcaster
                .SubscribeAsync(cancellationToken)
                .GetAsyncEnumerator(cancellationToken);

            // The inner iterator registers the subscriber synchronously on the first MoveNextAsync call.
            var moveNextTask = enumerator.MoveNextAsync();
            Subscribed.TrySetResult();

            while (await moveNextTask)
            {
                yield return enumerator.Current;
                FirstEventProcessed.TrySetResult();
                moveNextTask = enumerator.MoveNextAsync();
            }
        }
    }
}
