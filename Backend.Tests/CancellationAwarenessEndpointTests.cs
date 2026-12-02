using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Backend.Data;
using Backend.Lifecycle;
using Backend.Models.DTOs;
using Backend.Models.Entities;
using Backend.Models.Enums;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Backend.Tests;

public sealed class CancellationAwarenessEndpointTests : IAsyncLifetime, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly TestWebApplicationFactory _factory = new();

    public async ValueTask InitializeAsync()
    {
        await _factory.SeedAsync();
    }

    [Fact]
    public void CancellationAwarenessMigrationIsDiscoverable()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=migration_metadata")
            .Options;
        using var dbContext = new AppDbContext(options);

        Assert.Contains(
            dbContext.Database.GetMigrations(),
            migration => migration.EndsWith("_AddCancellationAwarenessRecords", StringComparison.Ordinal));
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    public void Dispose()
    {
        _factory.Dispose();
    }

    [Fact]
    public async Task FinalCancellationReturnsNotFoundForNonexistentRestriction()
    {
        var response = await CreateClientFor(DbSeeder.MikkelId).PostAsync(
            $"/api/restrictions/{Guid.NewGuid()}/cancel/sign",
            content: null,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task FinalCancellationIsBlockedUntilEveryImplementationSignerConfirms()
    {
        var restrictionId = await SeedCancellationApprovedRestrictionAsync();
        var supervisor = CreateClientFor(DbSeeder.MikkelId);

        await AssertFinalCancellationAsync(restrictionId, HttpStatusCode.Conflict);

        var confirmationResponse = await supervisor.PostAsync(
            $"/api/restrictions/{restrictionId}/cancellation-awareness/confirm",
            content: null,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, confirmationResponse.StatusCode);
        var awareness = await ReadAsync<List<CancellationAwarenessStatusDto>>(confirmationResponse);
        Assert.Equal(ImplementationSignerIds.Length, awareness.Count);
        var signerStatus = Assert.Single(awareness, status => status.SignerId == DbSeeder.MikkelId);
        Assert.Equal("Confirmed", signerStatus.Status);
        Assert.Equal(DbSeeder.MikkelId, signerStatus.RecordedByUserId);

        var duplicateResponse = await supervisor.PostAsync(
            $"/api/restrictions/{restrictionId}/cancellation-awareness/confirm",
            content: null,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);

        // One or two of three confirmations is still partial completion.
        await AssertFinalCancellationAsync(restrictionId, HttpStatusCode.Conflict);
        await ConfirmAsync(DbSeeder.AnnaId, restrictionId);
        await AssertFinalCancellationAsync(restrictionId, HttpStatusCode.Conflict);
        await ConfirmAsync(DbSeeder.PlaceholderUserId, restrictionId);

        var cancellationResponse = await supervisor.PostAsync(
            $"/api/restrictions/{restrictionId}/cancel/sign",
            content: null,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, cancellationResponse.StatusCode);
        var restriction = await ReadAsync<OperationalRestrictionDto>(cancellationResponse);
        // MET-C-023: a completed cancellation is archived automatically.
        Assert.Equal(RestrictionState.Archived, restriction.State);
    }

    [Fact]
    public async Task DutyOperationsManagerOverrideAllowsFinalCancellationAndPersistsReason()
    {
        var restrictionId = await SeedCancellationApprovedRestrictionAsync();
        var manager = CreateClientFor(DbSeeder.AnnaId);

        var overrideResponse = await manager.PostAsJsonAsync(
            $"/api/restrictions/{restrictionId}/cancellation-awareness/unobtainable",
            new
            {
                signerId = DbSeeder.PlaceholderUserId,
                reason = "The originator has left the organization."
            },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, overrideResponse.StatusCode);
        var awareness = await ReadAsync<List<CancellationAwarenessStatusDto>>(overrideResponse);
        var signerStatus = Assert.Single(awareness, status => status.SignerId == DbSeeder.PlaceholderUserId);
        Assert.Equal("Unobtainable", signerStatus.Status);
        Assert.Equal("The originator has left the organization.", signerStatus.Reason);
        Assert.Equal(DbSeeder.AnnaId, signerStatus.RecordedByUserId);

        var persistedResponse = await manager.GetAsync(
            $"/api/restrictions/{restrictionId}/cancellation-awareness",
            TestContext.Current.CancellationToken);
        var persisted = await ReadAsync<List<CancellationAwarenessStatusDto>>(persistedResponse);
        Assert.Equal(
            signerStatus.Reason,
            Assert.Single(persisted, status => status.SignerId == DbSeeder.PlaceholderUserId).Reason);

        // The override covers one signer only; the others are still outstanding.
        await AssertFinalCancellationAsync(restrictionId, HttpStatusCode.Conflict);
        await ConfirmAsync(DbSeeder.AnnaId, restrictionId);
        await ConfirmAsync(DbSeeder.MikkelId, restrictionId);

        await AssertFinalCancellationAsync(restrictionId, HttpStatusCode.OK);
    }

    [Fact]
    public async Task ImplementationSignerCanConfirmWhileCancellationIsPending()
    {
        var restrictionId = await SeedCancellationApprovedRestrictionAsync(RestrictionState.PendingCancellation);

        var response = await CreateClientFor(DbSeeder.MikkelId).PostAsync(
            $"/api/restrictions/{restrictionId}/cancellation-awareness/confirm",
            content: null,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var statuses = await ReadAsync<List<CancellationAwarenessStatusDto>>(response);
        Assert.Equal("Confirmed", Assert.Single(statuses, status => status.SignerId == DbSeeder.MikkelId).Status);
    }

    [Fact]
    public async Task NonManagerCannotRecordUnobtainableOverride()
    {
        var restrictionId = await SeedCancellationApprovedRestrictionAsync();

        var response = await CreateClientFor(DbSeeder.MikkelId).PostAsJsonAsync(
            $"/api/restrictions/{restrictionId}/cancellation-awareness/unobtainable",
            new { signerId = DbSeeder.MikkelId, reason = "No response" },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task BlankOverrideReasonIsRejected()
    {
        var restrictionId = await SeedCancellationApprovedRestrictionAsync();

        var response = await CreateClientFor(DbSeeder.AnnaId).PostAsJsonAsync(
            $"/api/restrictions/{restrictionId}/cancellation-awareness/unobtainable",
            new { signerId = DbSeeder.MikkelId, reason = "  " },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ConfirmationFromDifferentUserIsForbidden()
    {
        var restrictionId = await SeedCancellationApprovedRestrictionAsync();

        var response = await CreateClientFor(DbSeeder.LarsId).PostAsync(
            $"/api/restrictions/{restrictionId}/cancellation-awareness/confirm",
            content: null,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AwarenessCannotBeRecordedBeforeCancellationStarts()
    {
        var restrictionId = await SeedCancellationApprovedRestrictionAsync(RestrictionState.Active);

        var response = await CreateClientFor(DbSeeder.MikkelId).PostAsync(
            $"/api/restrictions/{restrictionId}/cancellation-awareness/confirm",
            content: null,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task CompletedCancellationWithoutAwarenessIsReportedAsHistoricalNotTracked()
    {
        var restrictionId = await SeedCancellationApprovedRestrictionAsync(RestrictionState.OutOfForce);

        var response = await CreateClientFor(DbSeeder.MikkelId).GetAsync(
            $"/api/restrictions/{restrictionId}/cancellation-awareness",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var statuses = await ReadAsync<List<CancellationAwarenessStatusDto>>(response);
        Assert.Equal(ImplementationSignerIds.Length, statuses.Count);
        Assert.All(statuses, status => Assert.Equal("NotTracked", status.Status));
    }

    private static readonly Guid[] ImplementationSignerIds =
    [
        DbSeeder.PlaceholderUserId,
        DbSeeder.AnnaId,
        DbSeeder.MikkelId
    ];

    private async Task ConfirmAsync(Guid signerId, Guid restrictionId)
    {
        var response = await CreateClientFor(signerId).PostAsync(
            $"/api/restrictions/{restrictionId}/cancellation-awareness/confirm",
            content: null,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task AssertFinalCancellationAsync(Guid restrictionId, HttpStatusCode expected)
    {
        var response = await CreateClientFor(DbSeeder.MikkelId).PostAsync(
            $"/api/restrictions/{restrictionId}/cancel/sign",
            content: null,
            TestContext.Current.CancellationToken);

        Assert.Equal(expected, response.StatusCode);
    }

    // The Active version carries the implementation signatures; later states
    // are a newer version in the same chain, as in the real lifecycle.
    private async Task<Guid> SeedCancellationApprovedRestrictionAsync(
        RestrictionState state = RestrictionState.CancellationApproved)
    {
        var restrictionId = Guid.NewGuid();
        var currentVersionId = state == RestrictionState.Active ? restrictionId : Guid.NewGuid();
        var now = DateTime.UtcNow;

        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await dbContext.OperationalRestrictions.AddAsync(new OperationalRestriction
        {
            RestrictionId = restrictionId,
            OriginatorUserId = DbSeeder.PlaceholderUserId,
            CreatedBy = DbSeeder.PlaceholderUserId,
            State = RestrictionState.Active,
            StartDate = now,
            CreatedAt = now,
            Title = "Cancellation awareness test",
            RestrictionDescription = "Test restriction",
            CancellationDescription = "Test cancellation",
            Version = 1,
            SignatureSheet = ImplementationSignerIds
                .Select((signerId, index) => new Signature
                {
                    Id = Guid.NewGuid(),
                    RequiresSignatureId = Guid.NewGuid(),
                    OperationalRestrictionId = restrictionId,
                    SigneeId = signerId,
                    SigneeRole = "Test",
                    SignedAt = now.AddMinutes(-10 + index)
                })
                .ToList()
        });

        if (currentVersionId != restrictionId)
        {
            await dbContext.OperationalRestrictions.AddAsync(new OperationalRestriction
            {
                RestrictionId = currentVersionId,
                OriginalOperationalRestrictionId = restrictionId,
                OriginatorUserId = DbSeeder.PlaceholderUserId,
                CreatedBy = DbSeeder.PlaceholderUserId,
                State = state,
                StartDate = now,
                CreatedAt = now,
                Title = "Cancellation awareness test",
                RestrictionDescription = "Test restriction",
                CancellationDescription = "Test cancellation",
                Version = 2
            });
        }

        var events = new List<RestrictionTransitionEvent>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RestrictionVersionId = restrictionId,
                OriginalRestrictionId = restrictionId,
                Action = RestrictionAction.Active,
                FromState = RestrictionState.PendingControlRoomSupervisorApproval,
                ToState = RestrictionState.Active,
                ActorId = DbSeeder.MikkelId,
                OccurredAt = now.AddMinutes(-3)
            }
        };

        if (state is RestrictionState.PendingCancellation
            or RestrictionState.CancellationApproved
            or RestrictionState.OutOfForce)
        {
            events.Add(new RestrictionTransitionEvent
            {
                Id = Guid.NewGuid(),
                RestrictionVersionId = restrictionId,
                OriginalRestrictionId = restrictionId,
                Action = RestrictionAction.OriginatorStartCancellation,
                FromState = RestrictionState.Active,
                ToState = RestrictionState.PendingCancellation,
                ActorId = DbSeeder.PlaceholderUserId,
                OccurredAt = now.AddMinutes(-2)
            });
        }

        if (state is RestrictionState.CancellationApproved or RestrictionState.OutOfForce)
        {
            events.Add(new RestrictionTransitionEvent
            {
                Id = Guid.NewGuid(),
                RestrictionVersionId = restrictionId,
                OriginalRestrictionId = restrictionId,
                Action = RestrictionAction.DutyOperationsManagerApproveCancellation,
                FromState = RestrictionState.PendingCancellation,
                ToState = RestrictionState.CancellationApproved,
                ActorId = DbSeeder.AnnaId,
                OccurredAt = now.AddMinutes(-1)
            });
        }

        if (state == RestrictionState.OutOfForce)
        {
            events.Add(new RestrictionTransitionEvent
            {
                Id = Guid.NewGuid(),
                RestrictionVersionId = restrictionId,
                OriginalRestrictionId = restrictionId,
                Action = RestrictionAction.ControlRoomCancellation,
                FromState = RestrictionState.CancellationApproved,
                ToState = RestrictionState.OutOfForce,
                ActorId = DbSeeder.MikkelId,
                OccurredAt = now
            });
        }

        await dbContext.RestrictionTransitionEvents.AddRangeAsync(events);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        return currentVersionId;
    }

    private HttpClient CreateClientFor(Guid userId)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.CreateTokenFor(userId));
        return client;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
}
