using api.Constants;
using api.Dtos.Account;
using api.Extensions;
using api.Interfaces;
using api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace api.Controllers;

[Route("api/account")]
[ApiController]
public class AccountController : ApiControllerBase
{
    private const string RefreshTokenCookie = "refreshToken";
    private static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(7);
    private static readonly TimeSpan ReuseGracePeriod = TimeSpan.FromSeconds(10);

    private readonly UserManager<AppUser> _userManager;
    private readonly SignInManager<AppUser> _signInManager;
    private readonly ITokenService _tokenService;
    private readonly IRefreshTokenRepository _refreshTokenRepo;

    public AccountController(
        UserManager<AppUser> userManager,
        SignInManager<AppUser> signInManager,
        ITokenService tokenService,
        IRefreshTokenRepository refreshTokenRepo)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _tokenService = tokenService;
        _refreshTokenRepo = refreshTokenRepo;
    }

    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterDto registerDto)
    {
        var appUser = new AppUser
        {
            UserName = registerDto.UserName,
            // spaces around the email would let the same address pass the duplicate check
            Email = registerDto.Email.Trim()
        };

        var result = await CreateUserAsync(appUser, registerDto.Password);
        if (!result.Succeeded) return IdentityErrorsProblem(result.Errors);

        var authResponseDto = await SignInAsync(appUser);
        return Ok(authResponseDto);
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginDto loginDto)
    {
        var user = await _userManager.FindByNameAsync(loginDto.UserName);
        if (user == null) return UnauthorizedProblem(ErrorMessages.InvalidCredentials);

        var result = await _signInManager.CheckPasswordSignInAsync(user, loginDto.Password, lockoutOnFailure: true);
        if (result.IsLockedOut) return UnauthorizedProblem(ErrorMessages.LockedOut);
        if (!result.Succeeded) return UnauthorizedProblem(ErrorMessages.InvalidCredentials);

        var authResponseDto = await SignInAsync(user);
        return Ok(authResponseDto);
    }

    [Authorize]
    [HttpGet("me")]
    public IActionResult Me()
    {
        var currentUserDto = new CurrentUserDto
        {
            Id = User.GetUserId(),
            UserName = User.GetUserName()
        };
        return Ok(currentUserDto);
    }

    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh()
    {
        var token = Request.Cookies[RefreshTokenCookie];
        if (string.IsNullOrEmpty(token)) return UnauthorizedProblem(ErrorMessages.LoginRequired);

        var stored = await _refreshTokenRepo.GetByHashAsync(_tokenService.HashRefreshToken(token));
        if (stored == null || stored.ExpiresAt <= DateTime.UtcNow) return UnauthorizedProblem(ErrorMessages.LoginRequired);

        if (stored.RevokedAt != null)
        {
            // rotated moments ago by a parallel request: the client retries with the newer cookie
            if (DateTime.UtcNow - stored.RevokedAt.Value < ReuseGracePeriod) return ConflictProblem(ErrorMessages.RefreshTokenRotated);

            // an old rotated token came back, so it leaked: end every session of this user
            await _refreshTokenRepo.DeleteAllAsync(stored.AppUserId);
            DeleteRefreshTokenCookie();
            return UnauthorizedProblem(ErrorMessages.LoginRequired);
        }

        var user = await _userManager.FindByIdAsync(stored.AppUserId);
        if (user == null) return UnauthorizedProblem(ErrorMessages.LoginRequired);

        var newToken = _tokenService.CreateRefreshToken();
        var replacement = BuildRefreshToken(user.Id, newToken);
        // a parallel request rotated the same token first: same as the 409 above
        if (!await _refreshTokenRepo.RotateAsync(stored, replacement)) return ConflictProblem(ErrorMessages.RefreshTokenRotated);

        SetRefreshTokenCookie(newToken, replacement.ExpiresAt);

        var authResponseDto = BuildAuthResponse(user);
        return Ok(authResponseDto);
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        var token = Request.Cookies[RefreshTokenCookie];
        if (!string.IsNullOrEmpty(token))
        {
            var stored = await _refreshTokenRepo.GetByHashAsync(_tokenService.HashRefreshToken(token));
            if (stored != null) await _refreshTokenRepo.DeleteAsync(stored);
        }

        DeleteRefreshTokenCookie();
        return NoContent();
    }

    // Identity checks for a taken username or email before inserting, but two registrations sent at the same time
    // can both pass that check; the unique index then rejects the second insert, reported here as Identity would
    private async Task<IdentityResult> CreateUserAsync(AppUser user, string password)
    {
        try
        {
            return await _userManager.CreateAsync(user, password);
        }
        catch (DbUpdateException)
        {
            var errors = new List<IdentityError>();
            var describer = _userManager.ErrorDescriber;
            if (await _userManager.FindByNameAsync(user.UserName!) != null) errors.Add(describer.DuplicateUserName(user.UserName!));
            if (await _userManager.FindByEmailAsync(user.Email!) != null) errors.Add(describer.DuplicateEmail(user.Email!));
            if (errors.Count == 0) throw;

            return IdentityResult.Failed(errors.ToArray());
        }
    }

    // same format as the automatic DTO validation errors: each message is listed under its field
    private IActionResult IdentityErrorsProblem(IEnumerable<IdentityError> errors)
    {
        foreach (var error in errors) ModelState.AddModelError(FieldOf(error), error.Description);
        return ValidationProblem();
    }

    // Identity's error codes name the field they belong to, e.g. DuplicateEmail, PasswordTooShort
    private static string FieldOf(IdentityError error) => error.Code switch
    {
        nameof(IdentityErrorDescriber.DuplicateUserName) or nameof(IdentityErrorDescriber.InvalidUserName) => nameof(RegisterDto.UserName),
        nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.InvalidEmail) => nameof(RegisterDto.Email),
        _ when error.Code.StartsWith("Password") => nameof(RegisterDto.Password),
        _ => string.Empty
    };

    private async Task<AuthResponseDto> SignInAsync(AppUser user)
    {
        var token = _tokenService.CreateRefreshToken();
        var refreshToken = BuildRefreshToken(user.Id, token);
        await _refreshTokenRepo.CreateAsync(refreshToken);
        SetRefreshTokenCookie(token, refreshToken.ExpiresAt);

        return BuildAuthResponse(user);
    }

    private AuthResponseDto BuildAuthResponse(AppUser user) => new()
    {
        UserName = user.UserName ?? string.Empty,
        AccessToken = _tokenService.CreateAccessToken(user)
    };

    private RefreshToken BuildRefreshToken(string appUserId, string token)
    {
        var now = DateTime.UtcNow;
        return new RefreshToken
        {
            TokenHash = _tokenService.HashRefreshToken(token),
            AppUserId = appUserId,
            CreatedAt = now,
            ExpiresAt = now.Add(RefreshTokenLifetime)
        };
    }

    private static CookieOptions RefreshTokenCookieOptions(DateTime? expires = null) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = "/api/account",
        Expires = expires
    };

    private void SetRefreshTokenCookie(string token, DateTime expiresAt) =>
        Response.Cookies.Append(RefreshTokenCookie, token, RefreshTokenCookieOptions(expiresAt));

    private void DeleteRefreshTokenCookie() =>
        Response.Cookies.Delete(RefreshTokenCookie, RefreshTokenCookieOptions());
}
