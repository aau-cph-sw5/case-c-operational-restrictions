using System.Text.Json;

using Backend.Authorization;
using Backend.Exceptions;
using Backend.Models.DTOs;
using Backend.Models.Requests;
using Backend.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Backend.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class RestrictionsController : ApiControllerBase
{
    private static readonly Action<ILogger, Exception?> LogUnexpectedError =
        LoggerMessage.Define(LogLevel.Error, new EventId(0, nameof(LogUnexpectedError)), "Unexpected error");

    private static readonly JsonSerializerOptions EventJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IOperationalRestrictionService _operationalRestrictionService;
    private readonly ILogger<RestrictionsController> _logger;
    private readonly IRestrictionEventBroadcaster? _eventBroadcaster;

    public RestrictionsController(
        IOperationalRestrictionService operationalRestrictionService,
        ILogger<RestrictionsController> logger,
        IRestrictionEventBroadcaster? eventBroadcaster = null)
    {
        _operationalRestrictionService = operationalRestrictionService;
        _logger = logger;
        _eventBroadcaster = eventBroadcaster;
    }

    /// <summary>
    /// Creates a new restriction in Draft state. The logged-in user is recorded as the originator.
    /// </summary>
    /// <response code="201">Returns the created restriction</response>
    /// <response code="400">The end date is not after the start date</response>
    /// <response code="403">The user has no role granting OperationalRestriction:Create</response>
    [HttpPost]
    [RequiresPermission(Permissions.OperationalRestrictionCreate)]
    public async Task<ActionResult<OperationalRestrictionDto>> Create(CreateRestrictionRequest request)
    {
        try
        {
            var restriction = await _operationalRestrictionService.CreateRestrictionAsync(
                request with { CreatedBy = CurrentUserId });

            return CreatedAtAction(nameof(GetById), new { id = restriction.Id }, restriction);
        }
        catch (InvalidRestrictionPeriodException exception)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Invalid restriction period",
                Detail = exception.Message,
                Status = StatusCodes.Status400BadRequest
            });
        }
        catch (MissingRequiredRestrictionFieldException exception)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Missing required field",
                Detail = exception.Message,
                Status = StatusCodes.Status400BadRequest
            });
        }
    }

    /// <summary>
    /// Updates a draft restriction. Only the originator may edit, and only while the
    /// restriction is in Draft or ReturnedForChanges state. The edit is stored as a
    /// new version (MET-C-021), so the previous version row is left untouched and the
    /// overview still shows a single restriction.
    /// </summary>
    /// <response code="200">Returns the updated restriction (the new version)</response>
    /// <response code="400">A required field is missing, or the end date is not after the start date</response>
    /// <response code="403">The user is not the restriction originator, or has no role granting OperationalRestriction:Create</response>
    /// <response code="404">The restriction was not found</response>
    /// <response code="409">The restriction is not in Draft or ReturnedForChanges state</response>
    [HttpPut("{id:guid}")]
    [RequiresPermission(Permissions.OperationalRestrictionCreate)]
    public async Task<ActionResult<OperationalRestrictionDto>> Update(Guid id, UpdateRestrictionRequest request)
    {
        try
        {
            var updated = await _operationalRestrictionService.EditRestrictionAsync(id, request, CurrentUserId);

            return Ok(updated);
        }
        catch (OperationalRestrictionNotFoundException exception)
        {
            return NotFound(new { error = exception.Message });
        }
        catch (NotOriginatorException exception)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new { error = exception.Message });
        }
        catch (OperationalRestrictionNotSignableException exception)
        {
            return Conflict(new { error = exception.Message });
        }
        catch (InvalidRestrictionPeriodException exception)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Invalid restriction period",
                Detail = exception.Message,
                Status = StatusCodes.Status400BadRequest
            });
        }
        catch (MissingRequiredRestrictionFieldException exception)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Missing required field",
                Detail = exception.Message,
                Status = StatusCodes.Status400BadRequest
            });
        }
    }

    /// <summary>
    /// Retrieves a restriction by its ID. Drafts can only be retrieved by their originator.
    /// </summary>
    /// <response code="200">Returns the restriction</response>
    /// <response code="404">The restriction was not found, or it is a draft owned by another user</response>
    /// <response code="403">The user has no role granting OperationalRestriction:Read</response>
    [HttpGet("{id:guid}")]
    [RequiresPermission(Permissions.OperationalRestrictionRead)]
    public async Task<ActionResult<OperationalRestrictionDto>> GetById(Guid id)
    {
        try
        {
            var restriction = await _operationalRestrictionService.GetByIdAsync(id, CurrentUserId);

            return Ok(restriction);
        }
        catch (OperationalRestrictionNotFoundException exception)
        {
            return NotFound(new { error = exception.Message });
        }
    }

    /// <summary>
    /// Retrieves all non-draft restrictions plus the logged-in user's own drafts.
    /// </summary>
    /// <response code="200">Returns the restrictions</response>
    /// <response code="403">The user has no role granting OperationalRestriction:Read</response>
    [HttpGet]
    [RequiresPermission(Permissions.OperationalRestrictionRead)]
    public async Task<ActionResult<List<OperationalRestrictionDto>>> GetAll()
    {
        var restrictions = await _operationalRestrictionService.GetAllAsync(CurrentUserId);

        return Ok(restrictions);
    }

    /// <summary>
    /// Streams server-sent events whenever restrictions are created, transitioned, or signed.
    /// </summary>
    /// <response code="200">Opens a text/event-stream connection</response>
    /// <response code="403">The user has no role granting OperationalRestriction:Read</response>
    [HttpGet("events")]
    [RequiresPermission(Permissions.OperationalRestrictionRead)]
    public async Task StreamEvents(CancellationToken cancellationToken)
    {
        if (_eventBroadcaster is null)
        {
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        Response.Headers.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";

        await Response.WriteAsync(": connected\n\n", cancellationToken);
        await Response.Body.FlushAsync(cancellationToken);

        try
        {
            await foreach (var restrictionEvent in _eventBroadcaster.SubscribeAsync(cancellationToken))
            {
                var payload = JsonSerializer.Serialize(restrictionEvent, EventJsonOptions);
                await Response.WriteAsync($"event: restriction-updated\ndata: {payload}\n\n", cancellationToken);
                await Response.Body.FlushAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Client disconnected.
        }
    }

    /// <summary>
    /// Signs an operational restriction as its originator.
    /// </summary>
    /// <response code="403">The authenticated user is not the restriction originator</response>
    /// <response code="404">The operational restriction was not found</response>
    /// <response code="400">The restriction is missing required information</response>
    /// <response code="409">The operational restriction is not in Draft or ReturnedForChanges state</response>
    /// <response code="200">Returns the created immutable signature</response>
    /// <response code="403">The user has no role granting OperationalRestriction:Sign</response>
    [HttpPost("{id:guid}/sign")]
    [RequiresPermission(Permissions.OperationalRestrictionSign)]
    public async Task<IActionResult> Sign(Guid id)
    {
        if (!TryGetSigningContext(out var signingContext))
        {
            return InvalidAttemptKeyResult();
        }

        OperationalRestrictionDto restriction;
        try
        {
            restriction = await _operationalRestrictionService.GetByIdAsync(id);
        }
        catch (OperationalRestrictionNotFoundException exception)
        {
            return NotFound(new { error = exception.Message });
        }

        var validationResult = ValidateSigningRequirements(restriction);
        if (validationResult is not null)
        {
            return validationResult;
        }

        return await SignRestrictionAsync(restriction.Id, signingContext);
    }

    [HttpPost("{id:guid}/request-changes")]
    [RequiresPermission(Permissions.OperationalRestrictionRequestChanges)]
    public async Task<ActionResult<OperationalRestrictionDto>> RequestChanges(
        Guid id,
        RequestChangesRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Comment))
        {
            return BadRequest(new { error = "A review comment is required." });
        }

        try
        {
            var restriction = await _operationalRestrictionService.ReturnForChangesAsync(
                id,
                CurrentUserId,
                request.Comment.Trim());

            return Ok(restriction);
        }
        catch (OperationalRestrictionNotFoundException exception)
        {
            return NotFound(new { error = exception.Message });
        }
        catch (InvalidOperationException exception)
        {
            return Conflict(new { error = exception.Message });
        }
    }

    /// <summary>
    /// Approves a restriction that is pending duty operations manager approval.
    /// The originator of a restriction can never approve it themselves, even if their role grants the approval permission.
    /// </summary>
    /// <response code="200">Returns the signed restriction awaiting implementation approval</response>
    /// <response code="403">The user has no role granting OperationalRestriction:Approve, or they created the restriction themselves</response>
    /// <response code="404">The operational restriction was not found</response>
    /// <response code="409">The operational restriction is not pending approval</response>
    [HttpPost("{id:guid}/approve")]
    [RequiresPermission(Permissions.OperationalRestrictionApprove)]
    public async Task<IActionResult> Approve(Guid id)
    {
        try
        {
            var approved = await _operationalRestrictionService.ApproveRestrictionAsync(id, CurrentUserId);
            return Ok(approved);
        }
        catch (OperationalRestrictionNotFoundException exception)
        {
            return NotFound(new { error = exception.Message });
        }
        catch (SelfApprovalNotAllowedException exception)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new { error = exception.Message });
        }
        catch (NotDutyOperationsManagerException exception)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new { error = exception.Message });
        }
        catch (InvalidOperationException exception)
        {
            return Conflict(new { error = exception.Message });
        }
        catch (Exception exception)
        {
            LogUnexpectedError(_logger, exception);
            return StatusCode(StatusCodes.Status500InternalServerError);
        }
    }

    /// <summary>
    /// Signs an operational restriction for implementation as the control room
    /// supervisor, moving it from PendingControlRoomSupervisorApproval to Active.
    /// </summary>
    /// <response code="403">The authenticated user is not a control room supervisor</response>
    /// <response code="404">The operational restriction was not found</response>
    /// <response code="409">The operational restriction is not awaiting control room supervisor approval</response>
    /// <response code="200">Returns the created immutable signature</response>

    [HttpPost("{id:guid}/sign-for-implementation")]
    public async Task<IActionResult> SignForImplementation(Guid id)
    {
        if (!TryGetSigningContext(out var signingContext))
        {
            return InvalidAttemptKeyResult();
        }

        OperationalRestrictionDto restriction;
        try
        {
            restriction = await _operationalRestrictionService.GetByIdAsync(id);

        }
        catch (OperationalRestrictionNotFoundException exception)
        {
            return NotFound(new { error = exception.Message });
        }

        // The service works on a specific version, so it gets the latest one, not the route id.
        // It also checks the state and answers a retry of an attempt that already signed.
        try
        {
            var signature =
                await _operationalRestrictionService.SignControlRoomSupervisorApprovalAsync(
                    restriction.Id, CurrentUserId, signingContext, RequestCancellationToken);
            return Ok(SignatureDto.FromDalEntity(signature));
        }
        catch (OperationalRestrictionNotFoundException exception)
        {
            return NotFound(new { error = exception.Message });
        }
        catch (NotControlRoomSupervisorException exception)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = exception.Message });
        }
        catch (OperationalRestrictionNotSignableException exception)
        {
            return Conflict(new { error = exception.Message });
        }
        catch (RequiresSignatureNotSignableException exception)
        {
            return Conflict(new { error = exception.Message });
        }
        catch (AttemptKeyReusedException exception)
        {
            return Conflict(new { error = exception.Message });
        }
        catch (InvalidOperationException exception)
        {
            return Conflict(new { error = exception.Message });
        }

    }

    // Checks who may sign and that the restriction is complete. Whether the restriction is still a draft,
    // and whether this is a retry of an attempt that already signed it, is decided by the service while it
    // holds the signing gate.
    private IActionResult? ValidateSigningRequirements(OperationalRestrictionDto restriction)
    {
        if (CurrentUserId == Guid.Empty || restriction.OriginatorUserId != CurrentUserId)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new { error = "Only the restriction originator can provide the initial signature." });
        }

        if (IsMissingRequiredSignatureData(restriction))
        {
            return BadRequest(new { error = "StartDate and RestrictionDescription must be populated before signing." });
        }

        return null;
    }

    private static bool IsMissingRequiredSignatureData(OperationalRestrictionDto restriction)
    {
        return restriction.StartDate == default
            || string.IsNullOrWhiteSpace(restriction.RestrictionDescription);
    }

    private async Task<IActionResult> SignRestrictionAsync(Guid id, SigningContext signingContext)
    {
        try
        {
            var signature = await _operationalRestrictionService
                .SignOriginatorAndAdvanceToPendingApprovalAsync(id, CurrentUserId, signingContext, RequestCancellationToken);
            return Ok(SignatureDto.FromDalEntity(signature));
        }
        catch (OperationalRestrictionNotFoundException exception)
        {
            return NotFound(new { error = exception.Message });
        }
        catch (OperationalRestrictionNotSignableException exception)
        {
            return Conflict(new { error = exception.Message });
        }
        catch (RequiresSignatureNotSignableException exception)
        {
            return Conflict(new { error = exception.Message });
        }
        catch (AttemptKeyReusedException exception)
        {
            return Conflict(new { error = exception.Message });
        }
        catch (InvalidOperationException exception)
        {
            return Conflict(new { error = exception.Message });
        }
        catch (Exception exception)
        {
            LogUnexpectedError(_logger, exception);
            return StatusCode(StatusCodes.Status500InternalServerError);
        }
    }
}
