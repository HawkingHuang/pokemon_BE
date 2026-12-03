using api.Data;
using api.Interfaces;
using api.Models;
using Microsoft.EntityFrameworkCore;

namespace api.Repository;

public class RefreshTokenRepository : IRefreshTokenRepository
{
    private readonly ApplicationDBContext _context;

    public RefreshTokenRepository(ApplicationDBContext context)
    {
        _context = context;
    }

    public async Task<RefreshToken?> GetByHashAsync(string tokenHash)
    {
        return await _context.RefreshTokens.FirstOrDefaultAsync(r => r.TokenHash == tokenHash);
    }

    public async Task CreateAsync(RefreshToken refreshToken)
    {
        await RemoveExpiredAsync(refreshToken.AppUserId, refreshToken.CreatedAt);
        _context.RefreshTokens.Add(refreshToken);
        await _context.SaveChangesAsync();
    }

    // returns false when a parallel request already rotated or deleted the token
    public async Task<bool> RotateAsync(RefreshToken current, RefreshToken replacement)
    {
        await RemoveExpiredAsync(replacement.AppUserId, replacement.CreatedAt);

        // revoking and inserting succeed or fail together; otherwise the user could keep a revoked token
        // with no replacement, and the next refresh would look like a leaked token
        await using var transaction = await _context.Database.BeginTransactionAsync();

        // the database checks "not revoked yet" while writing, so only one request can revoke the token
        var revokedCount = await _context.RefreshTokens
            .Where(r => r.Id == current.Id && r.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(r => r.RevokedAt, replacement.CreatedAt));
        if (revokedCount == 0) return false;

        _context.RefreshTokens.Add(replacement);
        await _context.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    // deletes here run as one DELETE statement: a row another request already removed is simply not matched,
    // so they never fail the way loading rows and removing them one by one can
    public async Task DeleteAsync(RefreshToken refreshToken)
    {
        await _context.RefreshTokens.Where(r => r.Id == refreshToken.Id).ExecuteDeleteAsync();
    }

    public async Task DeleteAllAsync(string appUserId)
    {
        await _context.RefreshTokens.Where(r => r.AppUserId == appUserId).ExecuteDeleteAsync();
    }

    // only expired rows are removed; rotated rows stay until expiry so reuse can still be detected
    private async Task RemoveExpiredAsync(string appUserId, DateTime now)
    {
        await _context.RefreshTokens
            .Where(r => r.AppUserId == appUserId && r.ExpiresAt <= now)
            .ExecuteDeleteAsync();
    }
}
