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
public class SignatureController : ApiControllerBase
{
    private readonly SignatureService _signatureService;

    private readonly IOperationalRestrictionService _operationalRestrictionService;

    public SignatureController(
        SignatureService signatureService,
        IOperationalRestrictionService operationalRestrictionService)
    {
        _signatureService = signatureService;
        _operationalRestrictionService = operationalRestrictionService;
    }

    [HttpGet("required/me")]
    [Authorize]
    public async Task<ActionResult<List<RequiredSignatureDto>>> GetMyPendingRequiredSignatures()
    {
        return Ok(await _signatureService.GetPendingRequiredSignaturesAsync(CurrentUserId));
    }

    [HttpPost("required/{requiresSignatureId:guid}/open")]
    [Authorize]
    public async Task<ActionResult<OperationalRestrictionDto>> OpenRequiredRestriction(
        Guid requiresSignatureId)
    {
        try
        {
            return Ok(await _signatureService.GetRequiredRestrictionForReviewAsync(
                requiresSignatureId, CurrentUserId));
        }
        catch (RequiresSignatureNotFoundException exception)
        {
            return NotFound(new { error = exception.Message });
        }
        catch (NotRequiredSignerException exception)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = exception.Message });
        }
        catch (NotOperatorException exception)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = exception.Message });
        }
        catch (RequiresSignatureNotSignableException exception)
        {
            return Conflict(new { error = exception.Message });
        }
    }

    [HttpPost("required/sign/{requiresSignatureId:guid}")]
    [Authorize]
    public async Task<ActionResult<SignatureDto>> SignRequiredSignature(Guid requiresSignatureId)
    {
        try
        {
            var signature = await _signatureService.SignRequiredSignatureAsync(requiresSignatureId, CurrentUserId);
            return Ok(SignatureDto.FromDalEntity(signature));
        }
        catch (RequiresSignatureNotFoundException exception)
        {
            return NotFound(new { error = exception.Message });
        }
        catch (NotRequiredSignerException exception)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = exception.Message });
        }
        catch (NotOperatorException exception)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = exception.Message });
        }
        catch (RequiresSignatureNotSignableException exception)
        {
            return Conflict(new { error = exception.Message });
        }
    }

    [HttpPost("required/override")]
    [Authorize]
    public async Task<ActionResult<RequiredSignatureOverrideEventDto>> OverrideRequiredSignatures(
        RequiredSignatureOverrideRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
            return BadRequest(new { error = "An emergency override reason is required." });

        try
        {
            return Ok(await _signatureService.RecordRequiredSignatureOverrideAsync(
                CurrentUserId, request.Reason));
        }
        catch (InvalidOperationException exception)
        {
            return Conflict(new { error = exception.Message });
        }
        catch (NotOperatorException exception)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = exception.Message });
        }
    }

    [HttpGet("required/overrides")]
    [Authorize]
    [RequiresPermission(Permissions.OperationalRestrictionSign)]
    public async Task<ActionResult<List<RequiredSignatureOverrideEventDto>>> GetRequiredSignatureOverrides()
    {
        return Ok(await _signatureService.GetRequiredSignatureOverridesAsync());
    }

    /// <summary>
    /// Signs the required signature with the given ID.
    /// </summary>
    /// <response code="200">Returns the created signature</response>
    /// <response code="403">The logged-in user is not the required signer</response>
    /// <response code="404">The required signature was not found</response>
    /// <response code="409">The required signature is already signed or has been invalidated</response>
    [HttpPost("sign/{requiresSignatureId:guid}")]
    [Authorize]
    public ActionResult<SignatureDto> Sign(Guid requiresSignatureId)
    {
        if (!TryGetSigningContext(out var signingContext))
        {
            return InvalidAttemptKeyResult();
        }

        try
        {
            var signature = _signatureService.Sign(requiresSignatureId, CurrentUserId, signingContext);

            return Ok(SignatureDto.FromDalEntity(signature));
        }
        catch (RequiresSignatureNotFoundException exception)
        {
            return NotFound(new { error = exception.Message });
        }
        catch (NotRequiredSignerException exception)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = exception.Message });
        }
        catch (RequiresSignatureNotSignableException exception)
        {
            return Conflict(new { error = exception.Message });
        }
        catch (AttemptKeyReusedException exception)
        {
            return Conflict(new { error = exception.Message });
        }
    }

    /// <summary>
    /// Tells the logged-in user whether a signing attempt left a signature, so the client can
    /// recover after losing the connection mid-signature. Works for every signing action.
    /// </summary>
    /// <response code="200">Signed with the committed signature, or NotSigned</response>
    [HttpGet("attempts/{attemptKey:guid}")]
    [Authorize]
    public async Task<ActionResult<SigningAttemptStatusDto>> GetAttemptStatus(Guid attemptKey)
    {
        var signature = await _signatureService.FindCommittedSignatureAsync(
            attemptKey, CurrentUserId, RequestCancellationToken);

        return Ok(new SigningAttemptStatusDto
        {
            AttemptKey = attemptKey,
            Status = signature is null ? SigningAttemptStatusDto.NotSignedStatus : SigningAttemptStatusDto.SignedStatus,
            Signature = signature is null ? null : SignatureDto.FromDalEntity(signature)
        });
    }


    /// <summary>
    /// Gets the signature statuses for an Operational Restriction.
    /// </summary>
    /// <response code="200">Returns required signature statuses</response>
    /// <response code="404">The restriction does not exist</response>
    [HttpGet("restriction/{restrictionId:guid}/status")]
    [Authorize]
    [RequiresPermission(Permissions.OperationalRestrictionRead)]
    public async Task<ActionResult<List<SignatureStatusDto>>> GetSignatureStatuses(
        Guid restrictionId)
    {
        try
        {
            // Check that the restriction exists and the user can access it.
            await _operationalRestrictionService.GetByIdAsync(
                restrictionId, CurrentUserId);

            var statuses = _signatureService.GetSignatureStatuses(restrictionId);

            return Ok(statuses);
        }
        catch (OperationalRestrictionNotFoundException exception)
        {
            return NotFound(new { error = exception.Message });
        }
    }

}
