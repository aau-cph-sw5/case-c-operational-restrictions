using System.Reflection;
using System.Runtime.CompilerServices;

using Backend.Authorization;
using Backend.Data;
using Backend.Exceptions;
using Backend.Models.DTOs;
using Backend.Models.Entities;
using Backend.Models.Enums;
using Backend.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Backend.Tests;

[Collection("SignatureService")]
public class SignatureServiceTests
{
    // Users come from a seeded in-memory database, but required signatures and signatures are still kept
    // in static lists, so every test uses its own restriction id.
    // xUnit creates a new test class instance per test, so each test gets a fresh service and database.
    private readonly AppDbContext _appDbContext;
    private readonly SignatureService _service;

    public SignatureServiceTests()
    {
        _appDbContext = TestDatabase.CreateSeededContext();
        _service = new SignatureService(_appDbContext);
    }

    private Guid CreateTestRestriction(int version = 0)
    {
        var template = _appDbContext.OperationalRestrictions.First();
        var restriction = new OperationalRestriction
        {
            RestrictionId = Guid.NewGuid(),
            OriginatorUserId = template.OriginatorUserId,
            CreatedBy = template.CreatedBy,
            State = RestrictionState.Draft,
            StartDate = template.StartDate,
            EndDate = template.EndDate,
            CreatedAt = DateTime.UtcNow,
            Title = template.Title,
            SituationDescription = template.SituationDescription,
            RestrictionDescription = template.RestrictionDescription,
            CancellationDescription = template.CancellationDescription,
            Version = version
        };
        _appDbContext.OperationalRestrictions.Add(restriction);
        _appDbContext.SaveChanges();
        return restriction.RestrictionId;
    }

    [Fact]
    public void SignatureHasNoPublicSetters()
    {
        var mutableProperties = typeof(Signature)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.SetMethod is { IsPublic: true }
                && !property.SetMethod.ReturnParameter
                    .GetRequiredCustomModifiers()
                    .Contains(typeof(IsExternalInit)))
            .Select(property => property.Name)
            .ToList();

        Assert.Empty(mutableProperties);
    }

    [Fact]
    public void SignRecordsSignerRoleVersionAndServerTimestamp()
    {
        var restrictionVersionId = CreateTestRestriction(version: 3);
        var required = _service.CreateRequiredSignatures(restrictionVersionId).First();
        var before = DateTime.UtcNow;

        var signature = _service.Sign(required.Id, required.SigneeId);

        Assert.Equal(required.SigneeId, signature.SigneeId);
        Assert.Equal(restrictionVersionId, signature.OperationalRestrictionId);
        Assert.Equal(3, signature.RestrictionVersion);
        var expectedRoles = _appDbContext.UserRoleAssignments
            .Where(a => a.UserId == required.SigneeId)
            .Join(_appDbContext.Roles, a => a.RoleId, r => r.Id, (a, r) => r.Name)
            .OrderBy(name => name)
            .ToList();
        Assert.Equal(string.Join(", ", expectedRoles), signature.SigneeRole);
        Assert.True(signature.SignedAt >= before);
    }

    [Fact]
    public void SignOriginatorCreatesImmutableSignatureForRestriction()
    {
        var restrictionId = CreateTestRestriction();
        var originatorId = Guid.NewGuid();
        var before = DateTime.UtcNow;

        var signature = _service.SignOriginator(restrictionId, originatorId);

        Assert.Equal(originatorId, signature.SigneeId);
        Assert.Equal(RoleNames.Originator, signature.SigneeRole);
        Assert.Equal(restrictionId, signature.OperationalRestrictionId);
        Assert.True(signature.SignedAt >= before);
        Assert.True(_service.IsSignatureValid(signature.Id));
        Assert.Same(signature, _service.GetOriginatorSignature(restrictionId));
    }

    [Fact]
    public void GetOriginatorSignatureReturnsNullBeforeSigning()
    {
        Assert.Null(_service.GetOriginatorSignature(Guid.NewGuid()));
    }

    [Fact]
    public void SignOriginatorTwiceThrows()
    {
        var restrictionId = CreateTestRestriction();
        var originatorId = Guid.NewGuid();
        _service.SignOriginator(restrictionId, originatorId);

        Assert.Throws<RequiresSignatureNotSignableException>(
            () => _service.SignOriginator(restrictionId, originatorId));
    }

    [Fact]
    public void SignByAnotherUserThrows()
    {
        var required = _service.CreateRequiredSignatures(CreateTestRestriction()).First();

        Assert.Throws<NotRequiredSignerException>(() => _service.Sign(required.Id, Guid.NewGuid()));
    }

    [Fact]
    public void SignTwiceThrows()
    {
        var required = _service.CreateRequiredSignatures(CreateTestRestriction()).First();
        _service.Sign(required.Id, required.SigneeId);

        Assert.Throws<RequiresSignatureNotSignableException>(() => _service.Sign(required.Id, required.SigneeId));
    }

    [Fact]
    public void InvalidateRequiredSignaturesInvalidatesSignedAndBlocksFurtherSigning()
    {
        var restrictionVersionId = CreateTestRestriction();
        var requiredSignatures = _service.CreateRequiredSignatures(restrictionVersionId);
        var signature = _service.Sign(requiredSignatures[0].Id, requiredSignatures[0].SigneeId);
        Assert.True(_service.IsSignatureValid(signature.Id));

        _service.InvalidateRequiredSignatures(restrictionVersionId);

        Assert.False(_service.IsSignatureValid(signature.Id));
        Assert.Throws<RequiresSignatureNotSignableException>(() =>
            _service.Sign(requiredSignatures[1].Id, requiredSignatures[1].SigneeId));
    }

    [Fact]
    public void CreateRequiredSignaturesSkipsUsersOnHolidayAndStartsUnsigned()
    {
        var usersNotOnHoliday = _appDbContext.Users.Count(x => x.WorkingStatus != UserWorkingStatus.OnHoliday);

        var required = _service.CreateRequiredSignatures(Guid.NewGuid());

        Assert.Equal(usersNotOnHoliday, required.Count);
        Assert.DoesNotContain(required, x => x.SigneeId == DbSeeder.MikkelId);
        Assert.All(required, x => Assert.Equal(RequiresSignatureStatus.PendingSignature, x.RequiresSignatureStatus));
    }

    [Fact]
    public async Task PendingRestrictionsAreCreatedIdempotentlyAndMustBeOpenedBeforeSigning()
    {
        var restriction = new OperationalRestriction
        {
            RestrictionId = Guid.NewGuid(),
            State = RestrictionState.Active,
            Version = 3,
            Title = "Current operational restriction",
            StartDate = DateTime.UtcNow.AddMinutes(-1),
            EndDate = DateTime.UtcNow.AddHours(1)
        };
        _appDbContext.OperationalRestrictions.Add(restriction);
        _appDbContext.SaveChanges();

        var pending = await _service.GetPendingRequiredSignaturesAsync(DbSeeder.OscarId);
        var required = Assert.Single(pending, item => item.RestrictionId == restriction.RestrictionId);
        Assert.Equal(3, required.RestrictionVersion);

        var repeatedLoad = await _service.GetPendingRequiredSignaturesAsync(DbSeeder.OscarId);
        Assert.Equal(required.RequiresSignatureId,
            Assert.Single(repeatedLoad, item => item.RestrictionId == restriction.RestrictionId)
                .RequiresSignatureId);

        await Assert.ThrowsAsync<RequiresSignatureNotSignableException>(() =>
            _service.SignRequiredSignatureAsync(required.RequiresSignatureId, DbSeeder.OscarId));

        await _service.GetRequiredRestrictionForReviewAsync(
            required.RequiresSignatureId, DbSeeder.OscarId);
        var beforeSigning = DateTime.UtcNow;
        var signature = await _service.SignRequiredSignatureAsync(
            required.RequiresSignatureId, DbSeeder.OscarId);

        Assert.Equal(DbSeeder.OscarId, signature.SigneeId);
        Assert.Equal(3, signature.RestrictionVersion);
        Assert.True(signature.SignedAt >= beforeSigning);
        Assert.DoesNotContain(
            await _service.GetPendingRequiredSignaturesAsync(DbSeeder.OscarId),
            item => item.RestrictionId == restriction.RestrictionId);
    }

    [Fact]
    public async Task NonOperatorDoesNotReceiveRequiredSignatures()
    {
        var restriction = new OperationalRestriction
        {
            RestrictionId = Guid.NewGuid(),
            State = RestrictionState.Active,
            Version = 1,
            Title = "Current operational restriction",
            StartDate = DateTime.UtcNow.AddMinutes(-1),
            EndDate = DateTime.UtcNow.AddHours(1)
        };
        _appDbContext.OperationalRestrictions.Add(restriction);
        _appDbContext.SaveChanges();

        var pending = await _service.GetPendingRequiredSignaturesAsync(DbSeeder.PlaceholderUserId);

        Assert.Empty(pending);
        Assert.DoesNotContain(
            _appDbContext.RequiresSignatures,
            required => required.SigneeId == DbSeeder.PlaceholderUserId
                        && required.OperationalRestrictionId == restriction.RestrictionId);
        await Assert.ThrowsAsync<NotOperatorException>(() =>
            _service.GetRequiredRestrictionForReviewAsync(Guid.NewGuid(), DbSeeder.PlaceholderUserId));
    }

    [Fact]
    public async Task PendingRestrictionsIncludeOnlyLatestVersionOfEachActiveRestriction()
    {
        var originalId = Guid.NewGuid();
        var versions = Enumerable.Range(1, 3)
            .Select(version => new OperationalRestriction
            {
                RestrictionId = Guid.NewGuid(),
                OriginalOperationalRestrictionId = originalId,
                Version = version,
                State = RestrictionState.Active,
                Title = "Versioned restriction",
                StartDate = DateTime.UtcNow.AddHours(-1),
                EndDate = DateTime.UtcNow.AddHours(1)
            })
            .ToList();
        _appDbContext.OperationalRestrictions.AddRange(versions);
        _appDbContext.SaveChanges();

        var pending = await _service.GetPendingRequiredSignaturesAsync(DbSeeder.OscarId);

        var onlyVersion = Assert.Single(pending, item =>
            versions.Any(version => version.RestrictionId == item.RestrictionId));
        Assert.Equal(versions[2].RestrictionId, onlyVersion.RestrictionId);
        Assert.Equal(3, onlyVersion.RestrictionVersion);
    }

    [Fact]
    public async Task EmergencyOverrideIsRecordedForReporting()
    {
        var restriction = new OperationalRestriction
        {
            RestrictionId = Guid.NewGuid(),
            State = RestrictionState.Active,
            Version = 1,
            Title = "Urgent restriction",
            StartDate = DateTime.UtcNow.AddMinutes(-1),
            EndDate = DateTime.UtcNow.AddHours(1)
        };
        _appDbContext.OperationalRestrictions.Add(restriction);
        _appDbContext.SaveChanges();

        var created = await _service.RecordRequiredSignatureOverrideAsync(
            DbSeeder.OscarId, "Urgent desk takeover");
        var reported = await _service.GetRequiredSignatureOverridesAsync();

        var audit = Assert.Single(reported);
        Assert.Equal(created.Id, audit.Id);
        Assert.Equal(DbSeeder.OscarId, audit.ActorId);
        Assert.Contains("Urgent desk takeover", audit.Reason);
        Assert.Contains(restriction.RestrictionId, audit.PendingRestrictionIds);
    }

    [Fact]
    public void GetRequiredSignaturesByRestrictionIdReturnsOnlyMatchingSignatures()
    {
        var restrictionId = CreateTestRestriction();
        var otherRestrictionId = Guid.NewGuid();

        var expected = _service.CreateRequiredSignatures(restrictionId);
        _service.CreateRequiredSignatures(otherRestrictionId);

        var result = _service.GetRequiredSignaturesByRestrictionId(restrictionId);

        Assert.Equal(expected.Count, result.Count);
        Assert.All(result, signature =>
            Assert.Equal(restrictionId, signature.OperationalRestrictionId));
    }

    [Fact]
    public void GetSignatureStatusesReturnsCorrectSignerInformationAndStatus()
    {
        var restrictionId = CreateTestRestriction();
        var required = _service.CreateRequiredSignatures(restrictionId);
        var signer = required.First();

        _service.Sign(signer.Id, signer.SigneeId);

        var result = _service.GetSignatureStatuses(restrictionId);

        var signedStatus = Assert.Single(result,
            status => status.RequiresSignatureId == signer.Id);

        var user = _appDbContext.Users.Single(u => u.Id == signer.SigneeId);

        var expectedRoles = _appDbContext.UserRoleAssignments
            .Where(a => a.UserId == signer.SigneeId)
            .Join(_appDbContext.Roles,
                a => a.RoleId,
                r => r.Id,
                (a, r) => r.Name)
            .OrderBy(name => name)
            .ToList();

        Assert.Equal(signer.SigneeId, signedStatus.SigneeId);
        Assert.Equal(user.Name, signedStatus.SigneeName);
        Assert.Equal(string.Join(", ", expectedRoles), signedStatus.SigneeRole);
        Assert.Equal("CompletedSignature", signedStatus.Status);

        Assert.Contains(result, status => status.Status == "PendingSignature");
    }

    [Fact]
    public void GetSignatureStatusesReturnsEmptyWhenNoSignaturesExist()
    {
        var result = _service.GetSignatureStatuses(Guid.NewGuid());

        Assert.Empty(result);
    }

    [Fact]
    public void GetSignatureStatusesResolvesTheWholeVersionChain()
    {
        // Required signatures are keyed to the version that was in force when
        // they were created; querying by a newer version id must still find them.
        var originalId = CreateTestRestriction(version: 0);
        var newerVersionId = Guid.NewGuid();
        var template = _appDbContext.OperationalRestrictions.First(r => r.RestrictionId == originalId);
        _appDbContext.OperationalRestrictions.Add(new OperationalRestriction
        {
            RestrictionId = newerVersionId,
            OriginatorUserId = template.OriginatorUserId,
            CreatedBy = template.CreatedBy,
            State = RestrictionState.PendingCancellation,
            StartDate = template.StartDate,
            EndDate = template.EndDate,
            CreatedAt = DateTime.UtcNow,
            Title = template.Title,
            SituationDescription = template.SituationDescription,
            RestrictionDescription = template.RestrictionDescription,
            CancellationDescription = template.CancellationDescription,
            Version = 1,
            OriginalOperationalRestrictionId = originalId
        });
        _appDbContext.SaveChanges();

        var required = _service.CreateRequiredSignatures(originalId);

        var result = _service.GetSignatureStatuses(newerVersionId);

        Assert.Equal(required.Count, result.Count);
        Assert.All(result, status => Assert.Equal("PendingSignature", status.Status));
    }

    [Fact]
    public async Task GetPendingRequiredSignaturesRecoversIdempotentlyFromConcurrentInsertRace()
    {
        var dbName = Guid.NewGuid().ToString();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var setupContext = new AppDbContext(options);
        await DbSeeder.SeedAsync(setupContext);

        var restriction = new OperationalRestriction
        {
            RestrictionId = Guid.NewGuid(),
            State = RestrictionState.Active,
            Version = 1,
            Title = "Race condition restriction",
            StartDate = DateTime.UtcNow.AddMinutes(-5),
            EndDate = DateTime.UtcNow.AddHours(1)
        };
        setupContext.OperationalRestrictions.Add(restriction);
        await setupContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        Guid? winningRequiredId = null;
        await using var racingContext = new ConcurrentInsertSimulatingDbContext(
            options,
            async ct =>
            {
                await using var peerContext = new AppDbContext(options);
                var peerRow = new RequiresSignature
                {
                    Id = Guid.NewGuid(),
                    OperationalRestrictionId = restriction.RestrictionId,
                    SigneeId = DbSeeder.OscarId,
                    CreatedAt = DateTime.UtcNow,
                    RequiresSignatureStatus = RequiresSignatureStatus.PendingSignature
                };
                winningRequiredId = peerRow.Id;
                peerContext.RequiresSignatures.Add(peerRow);
                await peerContext.SaveChangesAsync(ct);
            });

        var service = new SignatureService(racingContext);
        var pending = await service.GetPendingRequiredSignaturesAsync(DbSeeder.OscarId);

        var matched = Assert.Single(pending, item => item.RestrictionId == restriction.RestrictionId);
        Assert.Equal(winningRequiredId, matched.RequiresSignatureId);
    }

    [Fact]
    public async Task SignRequiredSignaturePublishesSignedRestrictionEvent()
    {
        var broadcaster = new RecordingEventBroadcaster();
        var service = new SignatureService(_appDbContext, broadcaster);

        var restriction = new OperationalRestriction
        {
            RestrictionId = Guid.NewGuid(),
            State = RestrictionState.Active,
            Version = 1,
            Title = "Active restriction for SSE test",
            StartDate = DateTime.UtcNow.AddMinutes(-5),
            EndDate = DateTime.UtcNow.AddHours(1)
        };
        _appDbContext.OperationalRestrictions.Add(restriction);
        await _appDbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        var pending = await service.GetPendingRequiredSignaturesAsync(DbSeeder.OscarId);
        var required = Assert.Single(pending, item => item.RestrictionId == restriction.RestrictionId);

        await service.GetRequiredRestrictionForReviewAsync(required.RequiresSignatureId, DbSeeder.OscarId);
        var signature = await service.SignRequiredSignatureAsync(required.RequiresSignatureId, DbSeeder.OscarId);

        var published = Assert.Single(broadcaster.Events);
        Assert.Equal("signed", published.EventType);
        Assert.Equal(restriction.RestrictionId, published.RestrictionId);
        Assert.Equal(signature.SignedAt, published.OccurredAt);
    }

    private sealed class RecordingEventBroadcaster : IRestrictionEventBroadcaster
    {
        public List<RestrictionEventDto> Events { get; } = [];

        public void Publish(RestrictionEventDto restrictionEvent) => Events.Add(restrictionEvent);

        public IAsyncEnumerable<RestrictionEventDto> SubscribeAsync(CancellationToken cancellationToken) =>
            AsyncEnumerable.Empty<RestrictionEventDto>();
    }

    private sealed class ConcurrentInsertSimulatingDbContext(
        DbContextOptions<AppDbContext> options,
        Func<CancellationToken, Task> simulateConcurrentInsert) : AppDbContext(options)
    {
        private bool _simulated;

        public override async Task<int> SaveChangesAsync(
            bool acceptAllChangesOnSuccess,
            CancellationToken cancellationToken = default)
        {
            if (!_simulated && ChangeTracker.Entries<RequiresSignature>().Any(e => e.State == EntityState.Added))
            {
                _simulated = true;
                await simulateConcurrentInsert(cancellationToken);
                throw new DbUpdateException("Simulated unique constraint violation on RequiresSignatures.");
            }

            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
    }
}
