
using Backend.Data;
using Backend.Exceptions;
using Backend.Lifecycle;
using Backend.Models.DTOs;
using Backend.Models.Enums;
using Backend.Models.Requests;
using Backend.Services;

using Microsoft.EntityFrameworkCore;

namespace Backend.Tests;

public class OperationalRestrictionCreationTests
{
    private readonly AppDbContext _appDbContext;
    private readonly OperationalRestrictionService _service;

    public OperationalRestrictionCreationTests()
    {
        _appDbContext = TestDatabase.CreateSeededContext();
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

        _service = new OperationalRestrictionService(
            lifecycle,
            new OperationalRestrictionRepository(_appDbContext),
            new RestrictionTransitionEventRepository(_appDbContext),
            new UnitOfWork(_appDbContext),
            new SignatureService(_appDbContext));
    }

    [Fact]
    public async Task CreateRestrictionPersistsDraftWithCreatorAsOriginator()
    {
        var created = await CreateDraftAsync(DbSeeder.AnnaId);

        var stored = await _appDbContext.OperationalRestrictions.AsNoTracking().SingleAsync(x => x.RestrictionId == created.Id, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(RestrictionState.Draft, stored.State);
        Assert.Equal(DbSeeder.AnnaId, stored.OriginatorUserId);
        Assert.Equal(DbSeeder.AnnaId, stored.CreatedBy);
    }

    [Fact]
    public async Task CreateRestrictionPersistsTextDescriptionsAndReference()
    {
        var request = new CreateRestrictionRequest(
            CreatedBy: DbSeeder.AnnaId,
            Title: "SporafspÃ¦rring M3",
            Reference: "REF-99",
            StartDate: DateTime.UtcNow.AddDays(1),
            EndDate: DateTime.UtcNow.AddDays(2),
            SituationDescription: "Situation details",
            RestrictionDescription: "Restriction details",
            CancellationDescription: "Cancellation details"
        );

        var created = await _service.CreateRestrictionAsync(request);

        var stored = await _appDbContext.OperationalRestrictions.AsNoTracking().SingleAsync(x => x.RestrictionId == created.Id, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("SporafspÃ¦rring M3", stored.Title);
        Assert.Equal("REF-99", stored.Reference);
        Assert.Equal("Situation details", stored.SituationDescription);
        Assert.Equal("Restriction details", stored.RestrictionDescription);
        Assert.Equal("Cancellation details", stored.CancellationDescription);

        Assert.Equal("SporafspÃ¦rring M3", created.Title);
        Assert.Equal("REF-99", created.Reference);
        Assert.Equal("Situation details", created.SituationDescription);
        Assert.Equal("Restriction details", created.RestrictionDescription);
        Assert.Equal("Cancellation details", created.CancellationDescription);
    }

    [Fact]
    public async Task CreateRestrictionAllowsNullEndDate()
    {
        var request = new CreateRestrictionRequest(
            CreatedBy: DbSeeder.AnnaId,
            Title: "SporafspÃ¦rring M3",
            StartDate: DateTime.UtcNow.AddDays(1),
            EndDate: null,
            SituationDescription: "Situation details",
            RestrictionDescription: "Restriction details",
            CancellationDescription: "Cancellation details"
        );

        var created = await _service.CreateRestrictionAsync(request);

        var stored = await _appDbContext.OperationalRestrictions.AsNoTracking().SingleAsync(x => x.RestrictionId == created.Id, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Null(stored.EndDate);
        Assert.Null(created.EndDate);
    }

    [Fact]
    public async Task CreateRestrictionWithEndDateBeforeStartDateThrows()
    {
        var request = new CreateRestrictionRequest(
            CreatedBy: DbSeeder.AnnaId,
            Title: "SporafspÃ¦rring M3",
            StartDate: DateTime.UtcNow.AddDays(2),
            EndDate: DateTime.UtcNow.AddDays(1),
            SituationDescription: "Situation details",
            RestrictionDescription: "Restriction details",
            CancellationDescription: "Cancellation details"
        );

        await Assert.ThrowsAsync<InvalidRestrictionPeriodException>(() => _service.CreateRestrictionAsync(request));
    }

    [Fact]
    public async Task CreateRestrictionWithEndDateEqualToStartDateThrows()
    {
        var date = DateTime.UtcNow.AddDays(1);
        var request = new CreateRestrictionRequest(
            CreatedBy: DbSeeder.AnnaId,
            Title: "SporafspÃ¦rring M3",
            StartDate: date,
            EndDate: date,
            SituationDescription: "Situation details",
            RestrictionDescription: "Restriction details",
            CancellationDescription: "Cancellation details"
        );

        await Assert.ThrowsAsync<InvalidRestrictionPeriodException>(() => _service.CreateRestrictionAsync(request));
    }

    [Fact]
    public async Task CreateRestrictionWithoutStartDateThrows()
    {
        var request = new CreateRestrictionRequest(
            CreatedBy: DbSeeder.AnnaId,
            Title: "SporafspÃ¦rring M3",
            StartDate: null,
            SituationDescription: "Situation details",
            RestrictionDescription: "Restriction details",
            CancellationDescription: "Cancellation details"
        );

        await Assert.ThrowsAsync<MissingRequiredRestrictionFieldException>(() => _service.CreateRestrictionAsync(request));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task CreateRestrictionWithEmptyOrWhitespaceTitleThrows(string? title)
    {
        var request = new CreateRestrictionRequest(
            CreatedBy: DbSeeder.AnnaId,
            Title: title!,
            StartDate: DateTime.UtcNow.AddDays(1),
            EndDate: DateTime.UtcNow.AddDays(2),
            SituationDescription: "Situation details",
            RestrictionDescription: "Restriction details",
            CancellationDescription: "Cancellation details"
        );

        await Assert.ThrowsAsync<MissingRequiredRestrictionFieldException>(() => _service.CreateRestrictionAsync(request));
    }

    [Theory]
    [InlineData("", "Restriction details", "Cancellation details")]
    [InlineData("   ", "Restriction details", "Cancellation details")]
    [InlineData("Situation details", "", "Cancellation details")]
    [InlineData("Situation details", "   ", "Cancellation details")]
    [InlineData("Situation details", "Restriction details", "")]
    [InlineData("Situation details", "Restriction details", "   ")]
    public async Task CreateRestrictionWithEmptyOrWhitespaceDescriptionThrows(
        string situation,
        string restriction,
        string cancellation)
    {
        var request = new CreateRestrictionRequest(
            CreatedBy: DbSeeder.AnnaId,
            Title: "SporafspÃ¦rring M3",
            StartDate: DateTime.UtcNow.AddDays(1),
            SituationDescription: situation,
            RestrictionDescription: restriction,
            CancellationDescription: cancellation
        );

        await Assert.ThrowsAsync<MissingRequiredRestrictionFieldException>(() => _service.CreateRestrictionAsync(request));
    }

    [Fact]
    public async Task CreateRestrictionAllowsNullReference()
    {
        var request = new CreateRestrictionRequest(
            CreatedBy: DbSeeder.AnnaId,
            Title: "SporafspÃ¦rring M3",
            Reference: null,
            StartDate: DateTime.UtcNow.AddDays(1),
            EndDate: DateTime.UtcNow.AddDays(2),
            SituationDescription: "Situation details",
            RestrictionDescription: "Restriction details",
            CancellationDescription: "Cancellation details"
        );

        var created = await _service.CreateRestrictionAsync(request);
        Assert.Null(created.Reference);
    }

    [Fact]
    public async Task GetByIdReturnsOwnDraft()
    {
        var draft = await CreateDraftAsync(DbSeeder.AnnaId);

        var restriction = await _service.GetByIdAsync(draft.Id, DbSeeder.AnnaId);

        Assert.Equal(draft.Id, restriction.Id);
    }

    [Fact]
    public async Task GetByIdHidesDraftFromOtherUsers()
    {
        var draft = await CreateDraftAsync(DbSeeder.AnnaId);

        await Assert.ThrowsAsync<OperationalRestrictionNotFoundException>(() =>
            _service.GetByIdAsync(draft.Id, DbSeeder.LarsId));
    }

    [Fact]
    public async Task GetByIdReturnsNonDraftToAnyUser()
    {
        var nonDraft = await _appDbContext.OperationalRestrictions
            .FirstAsync(x => x.State != RestrictionState.Draft && x.OriginatorUserId != DbSeeder.LarsId, cancellationToken: TestContext.Current.CancellationToken);

        var restriction = await _service.GetByIdAsync(nonDraft.RestrictionId, DbSeeder.LarsId);

        Assert.Equal(nonDraft.RestrictionId, restriction.Id);
    }

    [Fact]
    public async Task GetByIdWithUnknownIdThrows()
    {
        await Assert.ThrowsAsync<OperationalRestrictionNotFoundException>(() =>
            _service.GetByIdAsync(Guid.NewGuid(), DbSeeder.AnnaId));
    }

    [Fact]
    public async Task GetAllReturnsAllNonDraftsAndOnlyOwnDrafts()
    {
        var nonDraftCount = await _appDbContext.OperationalRestrictions.CountAsync(x => x.State != RestrictionState.Draft, cancellationToken: TestContext.Current.CancellationToken);
        var ownDraftCount = await _appDbContext.OperationalRestrictions
            .CountAsync(x => x.State == RestrictionState.Draft && x.OriginatorUserId == DbSeeder.AnnaId, cancellationToken: TestContext.Current.CancellationToken);

        var restrictions = await _service.GetAllAsync(DbSeeder.AnnaId);

        Assert.Equal(nonDraftCount + ownDraftCount, restrictions.Count);
        Assert.All(
            restrictions.Where(x => x.State == RestrictionState.Draft),
            x => Assert.Equal(DbSeeder.AnnaId, x.OriginatorUserId));
    }

    [Fact]
    public async Task GetAllReturnsOnlyTheLatestVersionOfEachRestriction()
    {
        var draft = await CreateDraftAsync(DbSeeder.AnnaId);
        await _service.SignOriginatorAndAdvanceToPendingApprovalAsync(draft.Id, DbSeeder.AnnaId);

        var restrictions = await _service.GetAllAsync(DbSeeder.AnnaId);

        var listed = Assert.Single(restrictions, x => (x.OriginalOperationalRestrictionId ?? x.Id) == draft.Id);
        Assert.Equal(RestrictionState.PendingDutyOperationsManagerApproval, listed.State);
    }

    private Task<OperationalRestrictionDto> CreateDraftAsync(Guid createdBy)
    {
        var request = new CreateRestrictionRequest(
            CreatedBy: createdBy,
            Title: "Draft Title",
            StartDate: DateTime.UtcNow.AddDays(1),
            EndDate: DateTime.UtcNow.AddDays(2),
            SituationDescription: "Situation details",
            RestrictionDescription: "Restriction details",
            CancellationDescription: "Cancellation details"
        );

        return _service.CreateRestrictionAsync(request);
    }
}
