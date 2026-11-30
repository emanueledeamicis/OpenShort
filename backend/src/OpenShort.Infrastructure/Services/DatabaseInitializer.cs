using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenShort.Core;
using OpenShort.Core.Entities;
using OpenShort.Core.Interfaces;
using OpenShort.Infrastructure.Data;

namespace OpenShort.Infrastructure.Services;

public class DatabaseInitializer
{
    public const string AdminUserName = "admin";
    public const string AdminRoleName = "Admin";
    public const string InitialAdminSetupRequiredKey = "InitialAdminSetupRequired";
    public const string CacheDurationSecondsKey = "CacheDurationSeconds";
    private const string DefaultDomain = "localhost";
    private const string DefaultCacheDurationSecondsValue = "600";
    private const string InitialAdminSetupDescription = "Indicates whether the initial admin password setup flow is still required.";
    public const string CacheDurationSecondsDescription = "Duration in seconds for which redirects are cached in memory.";
    private const string AdminPasswordResetEnvironmentVariable = "ADMIN_PASSWORD_RESET";
    private const string AdminTwoFactorResetEnvironmentVariable = "ADMIN_2FA_RESET";
    private const string ApplyingMigrationsMessage = "Applying database migrations...";
    private const string MigrationsAppliedMessage = "Database migrations applied successfully.";
    private const string DatabaseConnectionCheckFailedMessage = "Database connection check failed after migrations. Skipping bootstrap initialization.";
    private const string JwtKeyBootstrapWarningMessage = "Failed to auto-generate or retrieve JWT key during bootstrap initialization.";
    private const string AdminSeedFailedMessage = "Failed to seed admin user: {Errors}";
    private const string AdminRoleSeedFailedMessage = "Failed to seed admin role: {Errors}";
    private const string AdminRoleAssignmentFailedMessage = "Failed to assign admin role to bootstrap user: {Errors}";
    private const string AdminPasswordResetSurroundingSpacesMessage = "{Variable} was not applied because the value starts or ends with a space, the admin account is unchanged. Remove the spaces around the value.";
    private const string AdminPasswordResetRejectedMessage = "{Variable} was not applied because the new password is not valid, the admin account is unchanged: {Errors}";
    private const string AdminPasswordResetFailedMessage = "Failed to apply bootstrap admin password reset, the admin password is unchanged: {Errors}";
    private const string AdminPasswordResetCompletedMessage = "Bootstrap admin password reset completed successfully.";
    private const string AdminTwoFactorResetInvalidValueMessage = "{Variable} was not applied because its value is not valid, the admin account is unchanged. Set it to true to turn off two-factor authentication for the admin account.";
    private const string AdminTwoFactorResetNoAdminMessage = "{Variable} was not applied because there is no admin account.";
    private const string AdminTwoFactorResetNotEnabledMessage = "{Variable} is set, but two-factor authentication is not on for the admin account: nothing was changed. Remove the variable.";
    private const string AdminTwoFactorResetLeftoverRemovedMessage = "{Variable} is set and two-factor authentication is not on for the admin account: the secret and the recovery codes that were still stored were removed. Remove the variable.";
    private const string AdminTwoFactorResetFailedMessage = "Failed to turn off two-factor authentication for the admin account, it is still on: {Errors}";
    private const string AdminTwoFactorResetCleanupFailedMessage = "The secret or the recovery codes of the admin account were not removed: {Errors}. They are removed at the next start, as long as {Variable} is set.";
    private const string AdminTwoFactorResetCompletedMessage = "Two-factor authentication was turned off for the admin account because {Variable} is set. Remove the variable: as long as it is set, this happens at every start.";
    private const string InternationalHostConvertedMessage = "The domain {Host} is now stored as {StoredHost}, the form browsers ask for. Its links were moved with it.";
    private const string InternationalHostMergedMessage = "The domain {Host} is now stored as {StoredHost}, the form browsers ask for. Its links were moved with it. A domain with that host existed too: its links were kept, its settings were replaced by those of the first.";
    private const string InternationalHostNotConvertedMessage = "The domain {Host} has characters outside ASCII and no form a browser can ask for: its links are not reachable. Delete it and add it again.";
    private const string InternationalHostLinkReplacedMessage = "The link {Slug} of the domain {StoredHost}, to {DestinationUrl}, was deleted: the domain {Host} has a link with the same slug, the one visitors reached until now, and takes that host.";
    private const string InternationalHostConversionFailedMessage = "The domain {Host} could not be changed to {StoredHost}, the form browsers ask for, and its links are not reachable. The usual cause is a link that already has the new host and a slug of this domain: delete that link, then restart.";
    private const int DeletedLinksBlockSize = 500;
    private const string AdminUserNotRecreatedMessage = "The default admin user was deleted and is not created again: another administrator can sign in.";

    private readonly AppDbContext _context;
    private readonly UserManager<AppUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly ISettingService _settingService;
    private readonly IConfiguration _configuration;
    private readonly IJwtKeyProvider _jwtKeyProvider;
    private readonly ILogger<DatabaseInitializer> _logger;

    public DatabaseInitializer(
        AppDbContext context,
        UserManager<AppUser> userManager,
        RoleManager<IdentityRole> roleManager,
        ISettingService settingService,
        IConfiguration configuration,
        IJwtKeyProvider jwtKeyProvider,
        ILogger<DatabaseInitializer> logger)
    {
        _context = context;
        _userManager = userManager;
        _roleManager = roleManager;
        _settingService = settingService;
        _configuration = configuration;
        _jwtKeyProvider = jwtKeyProvider;
        _logger = logger;
    }

    public async Task InitializeAsync()
    {
        _logger.LogInformation(ApplyingMigrationsMessage);
        await _context.Database.MigrateAsync();
        _logger.LogInformation(MigrationsAppliedMessage);

        if (!_context.Database.CanConnect())
        {
            _logger.LogWarning(DatabaseConnectionCheckFailedMessage);
            return;
        }

        await _context.Database.EnsureCreatedAsync();
        await EnsureJwtKeyAsync();
        await EnsureDefaultDomainAsync();
        await StoreInternationalHostsInAsciiFormAsync();
        await EnsureDefaultSettingsAsync();
        await EnsureAdminRoleAsync();
        await EnsureAdminUserAsync();
        await ApplyAdminTwoFactorResetAsync();
    }

    private async Task EnsureJwtKeyAsync()
    {
        try
        {
            await _jwtKeyProvider.GetOrGenerateKeyAsync();
        }
        catch (Exception ex) when (ex is not InvalidJwtKeyException)
        {
            _logger.LogWarning(ex, JwtKeyBootstrapWarningMessage);
        }
    }

    private async Task EnsureDefaultDomainAsync()
    {
        if (await _context.Domains.AnyAsync(domain => domain.Host == DefaultDomain))
        {
            return;
        }

        _context.Domains.Add(new Domain
        {
            Host = DefaultDomain,
            IsActive = true
        });
        await _context.SaveChangesAsync();
    }

    // Until 0.4.0 a domain with characters outside ASCII worked only when stored with those characters.
    // Requests are now looked up by the "xn--" form, the only one that can be added: the domains stored
    // the old way are moved to it, with their links
    private async Task StoreInternationalHostsInAsciiFormAsync()
    {
        var domains = await _context.Domains.ToListAsync();

        // When several hosts have the same "xn--" form, the last one moved to it wins: the one 0.4.0
        // looked requests up by goes last
        var toConvert = domains
            .Where(domain => !System.Text.Ascii.IsValid(domain.Host))
            .OrderBy(domain => HostNames.TryGetStoredForm(domain.Host, out var form) && HostNames.GetDisplayForm(form) == domain.Host)
            .ToList();

        foreach (var domain in toConvert)
        {
            var host = domain.Host;

            // A port or a scheme stay in the converted host: no request asks for it
            if (!HostNames.TryGetStoredForm(host, out var storedHost) || !HostNames.IsValid(storedHost))
            {
                _logger.LogWarning(InternationalHostNotConvertedMessage, host);
                continue;
            }

            // Both forms could be added: only the one with the characters worked, so it is the one to keep
            var other = domains.FirstOrDefault(other => other != domain && string.Equals(other.Host, storedHost, StringComparison.OrdinalIgnoreCase));
            var replaced = new List<Link>();

            try
            {
                // The domain and its links together, or neither
                await using var transaction = await _context.Database.BeginTransactionAsync();

                if (other != null)
                {
                    // A slug used on both, as the database compares slugs, so that these are the links
                    // it cannot hold together: the link of this domain is the one visitors reached, the
                    // other one never answered
                    var otherHost = other.Host;
                    replaced = await _context.Links.AsNoTracking()
                        .Where(link => link.Domain == otherHost && _context.Links.Any(mine => mine.Domain == host && mine.Slug == link.Slug))
                        .ToListAsync();

                    // In blocks: a command takes a limited number of values
                    foreach (var ids in replaced.Select(link => link.Id).Chunk(DeletedLinksBlockSize))
                    {
                        await _context.Links.Where(link => ids.Contains(link.Id)).ExecuteDeleteAsync();
                    }

                    // Its other links stay: they already have the host this domain is given
                    _context.Domains.Remove(other);
                    await _context.SaveChangesAsync();
                }

                await _context.Links
                    .Where(link => link.Domain == host)
                    .ExecuteUpdateAsync(links => links.SetProperty(link => link.Domain, storedHost));
                domain.Host = storedHost;
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                if (other != null)
                {
                    domains.Remove(other);
                    _logger.LogInformation(InternationalHostMergedMessage, host, storedHost);

                    foreach (var link in replaced)
                    {
                        _logger.LogWarning(InternationalHostLinkReplacedMessage, link.Slug, storedHost, link.DestinationUrl, host);
                    }
                }
                else
                {
                    _logger.LogInformation(InternationalHostConvertedMessage, host, storedHost);
                }
            }
            catch (Exception exception) when (exception is DbUpdateException or System.Data.Common.DbException)
            {
                // One domain that cannot be moved does not stop the application: nothing of it was changed
                domain.Host = host;
                _context.Entry(domain).State = EntityState.Unchanged;
                if (other != null)
                {
                    _context.Entry(other).State = EntityState.Unchanged;
                }

                _logger.LogWarning(exception, InternationalHostConversionFailedMessage, host, storedHost);
            }
        }
    }

    private async Task EnsureDefaultSettingsAsync()
    {
        if (await _settingService.GetSettingAsync(CacheDurationSecondsKey) == null)
        {
            await _settingService.SetSettingAsync(
                CacheDurationSecondsKey,
                DefaultCacheDurationSecondsValue,
                CacheDurationSecondsDescription);
        }
    }

    private async Task EnsureAdminUserAsync()
    {
        var resetPassword = _configuration[AdminPasswordResetEnvironmentVariable];
        var adminUser = await _userManager.FindByNameAsync(AdminUserName);

        // Checked before the account is created or touched: a rejected password must not leave
        // an admin without a password behind
        var applyPasswordReset = !string.IsNullOrWhiteSpace(resetPassword)
            && await IsResetPasswordValidAsync(adminUser ?? new AppUser { UserName = AdminUserName }, resetPassword);

        if (adminUser == null)
        {
            // The default admin can be deleted when another administrator exists. Creating it again
            // without a password would leave an account anyone could claim through the initial setup.
            // It comes back only on request, through a valid password recovery.
            if (!applyPasswordReset && await AdminAccounts.AnyAbleToSignInAsync(_userManager))
            {
                await SetInitialAdminSetupRequiredAsync(false);
                _logger.LogInformation(AdminUserNotRecreatedMessage);
                return;
            }

            adminUser = new AppUser
            {
                UserName = AdminUserName,
                EmailConfirmed = true,
                CreatedAt = DateTime.UtcNow
            };

            var createResult = await _userManager.CreateAsync(adminUser);
            if (!createResult.Succeeded)
            {
                _logger.LogWarning(AdminSeedFailedMessage, string.Join(", ", createResult.Errors.Select(error => error.Description)));
                return;
            }
        }

        if (!await _userManager.IsInRoleAsync(adminUser, AdminRoleName))
        {
            var roleAssignmentResult = await _userManager.AddToRoleAsync(adminUser, AdminRoleName);
            if (!roleAssignmentResult.Succeeded)
            {
                _logger.LogWarning(AdminRoleAssignmentFailedMessage, string.Join(", ", roleAssignmentResult.Errors.Select(error => error.Description)));
            }
        }

        // The setup is for an instance nobody can sign in to: with any usable administrator it stays closed
        await SetInitialAdminSetupRequiredAsync(!await AdminAccounts.AnyAbleToSignInAsync(_userManager));

        if (!applyPasswordReset)
        {
            return;
        }

        // The new hash replaces the old one in a single save, so there is no moment without a password
        var previousPasswordHash = adminUser.PasswordHash;
        adminUser.PasswordHash = _userManager.PasswordHasher.HashPassword(adminUser, resetPassword!);
        var passwordResult = await _userManager.UpdateSecurityStampAsync(adminUser);
        if (!passwordResult.Succeeded)
        {
            adminUser.PasswordHash = previousPasswordHash;
            _logger.LogError(AdminPasswordResetFailedMessage, string.Join(", ", passwordResult.Errors.Select(error => error.Description)));
            return;
        }

        await SetInitialAdminSetupRequiredAsync(false);
        _logger.LogInformation(AdminPasswordResetCompletedMessage);
    }

    // Recovery for an admin who lost both the authenticator app and the recovery codes. The password is not touched
    private async Task ApplyAdminTwoFactorResetAsync()
    {
        var value = _configuration[AdminTwoFactorResetEnvironmentVariable];
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        if (!bool.TryParse(value, out var isRequested))
        {
            _logger.LogError(AdminTwoFactorResetInvalidValueMessage, AdminTwoFactorResetEnvironmentVariable);
            return;
        }

        if (!isRequested)
        {
            return;
        }

        var adminUser = await _userManager.FindByNameAsync(AdminUserName);
        if (adminUser == null)
        {
            _logger.LogWarning(AdminTwoFactorResetNoAdminMessage, AdminTwoFactorResetEnvironmentVariable);
            return;
        }

        if (!await _userManager.GetTwoFactorEnabledAsync(adminUser))
        {
            // What an earlier attempt, here or from the dashboard, could not remove
            if (!await TwoFactorAccounts.HasSecretOrRecoveryCodesAsync(_userManager, adminUser))
            {
                _logger.LogInformation(AdminTwoFactorResetNotEnabledMessage, AdminTwoFactorResetEnvironmentVariable);
                return;
            }

            var cleanupResult = await TwoFactorAccounts.RemoveSecretAndRecoveryCodesAsync(_userManager, adminUser);
            if (!cleanupResult.Succeeded)
            {
                LogAdminTwoFactorCleanupFailure(cleanupResult.Errors);
                return;
            }

            _logger.LogInformation(AdminTwoFactorResetLeftoverRemovedMessage, AdminTwoFactorResetEnvironmentVariable);
            return;
        }

        var result = await TwoFactorAccounts.DisableAsync(_userManager, adminUser);
        if (!result.IsDisabled)
        {
            _logger.LogError(AdminTwoFactorResetFailedMessage, string.Join(", ", result.Errors.Select(error => error.Description)));
            return;
        }

        _logger.LogWarning(AdminTwoFactorResetCompletedMessage, AdminTwoFactorResetEnvironmentVariable);
        if (!result.IsComplete)
        {
            LogAdminTwoFactorCleanupFailure(result.Errors);
        }
    }

    private void LogAdminTwoFactorCleanupFailure(IEnumerable<IdentityError> errors)
    {
        _logger.LogError(
            AdminTwoFactorResetCleanupFailedMessage,
            string.Join(", ", errors.Select(error => error.Description)),
            AdminTwoFactorResetEnvironmentVariable);
    }

    private async Task<bool> IsResetPasswordValidAsync(AppUser adminUser, string resetPassword)
    {
        // Surrounding spaces would become part of the password without anyone noticing
        if (resetPassword != resetPassword.Trim())
        {
            _logger.LogError(AdminPasswordResetSurroundingSpacesMessage, AdminPasswordResetEnvironmentVariable);
            return false;
        }

        var validationErrors = new List<IdentityError>();
        foreach (var validator in _userManager.PasswordValidators)
        {
            var validationResult = await validator.ValidateAsync(_userManager, adminUser, resetPassword);
            validationErrors.AddRange(validationResult.Errors);
        }

        if (validationErrors.Count > 0)
        {
            _logger.LogError(
                AdminPasswordResetRejectedMessage,
                AdminPasswordResetEnvironmentVariable,
                string.Join(" ", validationErrors.Select(error => error.Description)));
            return false;
        }

        return true;
    }

    private Task SetInitialAdminSetupRequiredAsync(bool isRequired) =>
        _settingService.SetSettingAsync(
            InitialAdminSetupRequiredKey,
            isRequired.ToString().ToLowerInvariant(),
            InitialAdminSetupDescription);

    private async Task EnsureAdminRoleAsync()
    {
        if (await _roleManager.RoleExistsAsync(AdminRoleName))
        {
            return;
        }

        var createRoleResult = await _roleManager.CreateAsync(new IdentityRole(AdminRoleName));
        if (!createRoleResult.Succeeded)
        {
            _logger.LogWarning(AdminRoleSeedFailedMessage, string.Join(", ", createRoleResult.Errors.Select(error => error.Description)));
        }
    }
}
