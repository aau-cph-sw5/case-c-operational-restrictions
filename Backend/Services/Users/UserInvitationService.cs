using System.Data.Common;
using System.IdentityModel.Tokens.Jwt;

using Backend.Configuration;
using Backend.Data;
using Backend.Exceptions;
using Backend.Models.DTOs;
using Backend.Models.Entities;
using Backend.Services.Auth;
using Backend.Services.Email;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using Nelibur.ObjectMapper;

using Npgsql;

namespace Backend.Services.Users;

public class UserInvitationService : IUserInvitationService
{
    private static readonly Action<ILogger, string, Exception?> LogCreateInvitedUserFailed =
        LoggerMessage.Define<string>(LogLevel.Error, new EventId(1, nameof(LogCreateInvitedUserFailed)),
            "Failed to create invited user {Email}");

    private static readonly Action<ILogger, Guid, Exception?> LogSetPasswordFailed =
        LoggerMessage.Define<Guid>(LogLevel.Error, new EventId(2, nameof(LogSetPasswordFailed)),
            "Failed to set password for invited user {UserId}");

    private readonly IUserRepository _userRepository;
    private readonly JwtService _jwtService;
    private readonly PasswordHasher _passwordHasher;
    private readonly IEmailService _emailService;
    private readonly InviteOptions _inviteOptions;
    private readonly ILogger<UserInvitationService> _logger;

    public UserInvitationService(
        IUserRepository userRepository,
        JwtService jwtService,
        PasswordHasher passwordHasher,
        IEmailService emailService,
        IOptions<InviteOptions> inviteOptions,
        ILogger<UserInvitationService> logger)
    {
        _userRepository = userRepository;
        _jwtService = jwtService;
        _passwordHasher = passwordHasher;
        _emailService = emailService;
        _inviteOptions = inviteOptions.Value;
        _logger = logger;
    }

    public async Task<UserDto> InviteAsync(InviteUserDto request, CancellationToken cancellationToken = default)
    {
        var email = request.Email.Trim().ToLowerInvariant();

        if (await _userRepository.EmailExistsAsync(email))
        {
            throw new UserAlreadyExistsException(email);
        }

        var roleName = request.Role.ToString();
        var user = new User
        {
            Id = Guid.NewGuid(),
            Name = $"{request.FirstName.Trim()} {request.LastName.Trim()}",
            Email = email,
            PasswordHash = string.Empty
        };

        try
        {
            await _userRepository.AddWithRoleAsync(user, roleName);
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another request created a user with the same email between the check above and the insert.
            throw new UserAlreadyExistsException(email, exception);
        }
        catch (DbUpdateException exception)
        {
            LogCreateInvitedUserFailed(_logger, email, exception);
            throw;
        }

        var inviteToken = _jwtService.MintInviteToken(user, TimeSpan.FromHours(_inviteOptions.TokenLifetimeHours));
        var inviteLink = $"{_inviteOptions.FrontendBaseUrl.TrimEnd('/')}/set-password?token={Uri.EscapeDataString(inviteToken.AccessToken)}";
        var body = InviteEmailTemplate.Build(user.Name, inviteLink, inviteToken.ExpiresAtUtc);

        try
        {
            await _emailService.SendAsync(user.Email, InviteEmailTemplate.Subject, body, cancellationToken);
        }
        catch
        {
            await _userRepository.DeleteAsync(user);
            throw;
        }

        var userDto = TinyMapper.Map<UserDto>(user);
        userDto.Roles = [roleName];
        return userDto;
    }

    public async Task<UserDto?> VerifyAsync(string token)
    {
        var user = await GetPendingUserFromTokenAsync(token);
        return user is null ? null : TinyMapper.Map<UserDto>(user);
    }

    public async Task<bool> AcceptAsync(AcceptInviteDto request)
    {
        var user = await GetPendingUserFromTokenAsync(request.Token);
        if (user is null)
        {
            return false;
        }

        try
        {
            var passwordHash = _passwordHasher.Hash(request.Password);
            return await _userRepository.SetPasswordIfUnsetAsync(user.Id, passwordHash);
        }
        catch (DbException exception)
        {
            LogSetPasswordFailed(_logger, user.Id, exception);
            throw;
        }
    }

    private async Task<User?> GetPendingUserFromTokenAsync(string token)
    {
        var principal = _jwtService.ValidateInviteToken(token);
        if (principal is null)
        {
            return null;
        }

        var subject = principal.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
        var email = principal.FindFirst(JwtRegisteredClaimNames.Email)?.Value;
        if (!Guid.TryParse(subject, out var userId))
        {
            return null;
        }

        var user = await _userRepository.GetByIdAsync(userId);
        return IsPendingInvitedUser(user, email) ? user : null;
    }

    // A user is still a pending invite when they exist, the token was issued for their
    // current email, and they have not set a password yet (the invite is single-use).
    private static bool IsPendingInvitedUser(User? user, string? tokenEmail)
    {
        return user is not null
               && user.Email == tokenEmail
               && string.IsNullOrEmpty(user.PasswordHash);
    }
}
