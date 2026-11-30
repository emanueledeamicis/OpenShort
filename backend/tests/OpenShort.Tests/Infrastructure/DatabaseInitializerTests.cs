using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using OpenShort.Api.Auth;
using OpenShort.Core.Entities;
using OpenShort.Core.Interfaces;
using OpenShort.Infrastructure.Data;
using OpenShort.Infrastructure.Services;

namespace OpenShort.Tests.Infrastructure;

/// <summary>
/// Admin password and two-factor recovery tests. Each call to <see cref="StartAsync"/> behaves like an application start:
/// it runs the real initializer, with the real migrations and Identity configuration, on a database that
/// lives as long as the test.
/// </summary>
[TestFixture]
public class DatabaseInitializerTests
{
    private const string ResetVariable = "ADMIN_PASSWORD_RESET";
    private const string TwoFactorResetVariable = "ADMIN_2FA_RESET";
    private const string JwtKeyVariable = "JWT_SECRET_KEY";
    private const string JwtKeySetting = "JwtSecretKey";
    private const string CurrentPassword = "CurrentPass123!";
    private const string NewPassword = "Temporary-Passw0rd";
    private const string OtherAdminEmail = "owner@example.com";
    private const string OtherAdminPassword = "OwnerPass123!";

    private SqliteConnection _connection = null!;
    private RecordingLoggerProvider _loggerProvider = null!;

    [SetUp]
    public void Setup()
    {
        // An in-memory SQLite database exists for as long as its connection stays open
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        _loggerProvider = new RecordingLoggerProvider();
    }

    [TearDown]
    public void TearDown()
    {
        _loggerProvider.Dispose();
        _connection.Dispose();
    }

    [Test]
    public async Task Initialize_ShouldRequireSetup_WhenAdminHasNoPassword()
    {
        // Act
        await StartAsync(resetPassword: null);

        // Assert
        (await IsSetupRequiredAsync()).Should().BeTrue();
        (await AdminHasPasswordAsync()).Should().BeFalse();
    }

    [Test]
    public async Task Initialize_ShouldStopAndKeepTheStoredKey_WhenJwtSecretKeyIsTooShort()
    {
        // Arrange
        var validKey = new string('k', JwtKeyProvider.MinimumKeyBytes);
        await StartAsync(resetPassword: null, jwtSecretKey: validKey);

        // Act
        var start = () => StartAsync(resetPassword: null, jwtSecretKey: "too-short");

        // Assert
        (await start.Should().ThrowAsync<InvalidJwtKeyException>()).WithMessage($"*{JwtKeyVariable}*{JwtKeyProvider.MinimumKeyBytes}*");
        (await GetSettingAsync(JwtKeySetting)).Should().Be(validKey);
    }

    [Test]
    public async Task Initialize_ShouldReplacePassword_WhenResetPasswordIsValid()
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);

        // Act
        await StartAsync(NewPassword);

        // Assert
        (await CheckAdminPasswordAsync(NewPassword)).Should().BeTrue();
        (await CheckAdminPasswordAsync(CurrentPassword)).Should().BeFalse();
        (await IsSetupRequiredAsync()).Should().BeFalse();
    }

    [Test]
    public async Task Initialize_ShouldSetPasswordAndCloseSetup_WhenResetPasswordIsValidAndAdminHasNoPassword()
    {
        // Arrange
        await StartAsync(resetPassword: null);

        // Act
        await StartAsync(NewPassword);

        // Assert
        (await CheckAdminPasswordAsync(NewPassword)).Should().BeTrue();
        (await IsSetupRequiredAsync()).Should().BeFalse();
    }

    [Test]
    public async Task Initialize_ShouldChangeSecurityStamp_WhenResetPasswordIsValid()
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        var stampBefore = await GetAdminSecurityStampAsync();

        // Act
        await StartAsync(NewPassword);

        // Assert
        (await GetAdminSecurityStampAsync()).Should().NotBe(stampBefore);
    }

    // One case per rule of the password policy, plus the example the README used to suggest
    [TestCase("Aa1!aaa", TestName = "{m}(Too short)")]
    [TestCase("lowercase-passw0rd", TestName = "{m}(No uppercase letter)")]
    [TestCase("UPPERCASE-PASSW0RD", TestName = "{m}(No lowercase letter)")]
    [TestCase("Temporary-Password", TestName = "{m}(No digit)")]
    [TestCase("TemporaryPassw0rd", TestName = "{m}(No symbol)")]
    [TestCase("temporary_emergency_password", TestName = "{m}(Former README example)")]
    public async Task Initialize_ShouldKeepCurrentPassword_WhenResetPasswordIsInvalid(string invalidPassword)
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);

        // Act
        await StartAsync(invalidPassword);

        // Assert
        (await CheckAdminPasswordAsync(CurrentPassword)).Should().BeTrue();
        (await CheckAdminPasswordAsync(invalidPassword)).Should().BeFalse();
        (await IsSetupRequiredAsync()).Should().BeFalse();
    }

    [Test]
    public async Task Initialize_ShouldNotReopenSetup_WhenResetPasswordIsInvalidAndApplicationRestarts()
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        await StartAsync("temporary_emergency_password");

        // Act: the next start, with the variable still set and then removed
        await StartAsync("temporary_emergency_password");
        await StartAsync(resetPassword: null);

        // Assert
        (await IsSetupRequiredAsync()).Should().BeFalse();
        (await CheckAdminPasswordAsync(CurrentPassword)).Should().BeTrue();
    }

    [Test]
    public async Task Initialize_ShouldLogErrorWithUnmetRules_WhenResetPasswordIsInvalid()
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync("temporary_emergency_password");

        // Assert
        var error = _loggerProvider.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Error).Which;
        error.Message.Should().Contain(ResetVariable);
        error.Message.Should().Contain("unchanged");
        error.Message.Should().Contain("uppercase");
        error.Message.Should().Contain("digit");
        error.Message.Should().NotContain("temporary_emergency_password");
    }

    [Test]
    public async Task Initialize_ShouldNotLogThePassword_WhenResetPasswordIsValid()
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(NewPassword);

        // Assert
        _loggerProvider.Entries.Should().NotContain(entry => entry.Level >= LogLevel.Warning);
        _loggerProvider.Entries.Should().NotContain(entry => entry.Message.Contains(NewPassword));
    }

    [Test]
    public async Task Initialize_ShouldKeepSetupRequired_WhenResetPasswordIsInvalidAndAdminHasNoPassword()
    {
        // Arrange
        await StartAsync(resetPassword: null);

        // Act
        await StartAsync("temporary_emergency_password");

        // Assert
        (await AdminHasPasswordAsync()).Should().BeFalse();
        (await IsSetupRequiredAsync()).Should().BeTrue();
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task Initialize_ShouldKeepCurrentPassword_WhenResetPasswordIsBlank(string blankPassword)
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);

        // Act
        await StartAsync(blankPassword);

        // Assert
        (await CheckAdminPasswordAsync(CurrentPassword)).Should().BeTrue();
        (await IsSetupRequiredAsync()).Should().BeFalse();
    }

    [TestCase(" Temporary-Passw0rd", TestName = "{m}(Leading space)")]
    [TestCase("Temporary-Passw0rd ", TestName = "{m}(Trailing space)")]
    public async Task Initialize_ShouldKeepCurrentPasswordAndLogError_WhenResetPasswordHasSurroundingSpaces(string paddedPassword)
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(paddedPassword);

        // Assert
        (await CheckAdminPasswordAsync(CurrentPassword)).Should().BeTrue();
        (await CheckAdminPasswordAsync(paddedPassword)).Should().BeFalse();
        (await CheckAdminPasswordAsync(paddedPassword.Trim())).Should().BeFalse();
        var error = _loggerProvider.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Error).Which;
        error.Message.Should().Contain(ResetVariable);
        error.Message.Should().Contain("space");
        error.Message.Should().NotContain(paddedPassword.Trim());
    }

    [Test]
    public async Task Initialize_ShouldKeepCurrentPasswordAndLogError_WhenSavingTheNewPasswordFails()
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        var stampBefore = await GetAdminSecurityStampAsync();
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(NewPassword, failUserSave: true);

        // Assert
        (await CheckAdminPasswordAsync(CurrentPassword)).Should().BeTrue();
        (await CheckAdminPasswordAsync(NewPassword)).Should().BeFalse();
        (await GetAdminSecurityStampAsync()).Should().Be(stampBefore);
        (await IsSetupRequiredAsync()).Should().BeFalse();
        var error = _loggerProvider.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Error).Which;
        error.Message.Should().Contain("unchanged");
        error.Message.Should().Contain(RejectingUserValidator.ErrorDescription);
    }

    [Test]
    public async Task Initialize_ShouldNotRecreateAdminNorReopenSetup_WhenAdminWasDeletedAndAnotherAdministratorExists()
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        await CreateOtherAdminAndDeleteDefaultAdminAsync();
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(resetPassword: null);
        await StartAsync(resetPassword: null);

        // Assert
        (await AdminExistsAsync()).Should().BeFalse();
        (await IsSetupRequiredAsync()).Should().BeFalse();
        (await CheckPasswordAsync(OtherAdminEmail, OtherAdminPassword)).Should().BeTrue();
        _loggerProvider.Entries.Should().NotContain(entry => entry.Level >= LogLevel.Warning);
        _loggerProvider.Entries
            .Where(entry => entry.Message.Contains("default admin user was deleted and is not created again"))
            .Should().HaveCount(2);
    }

    [Test]
    public async Task Initialize_ShouldCloseSetup_WhenAdminHasNoPasswordButAnotherAdministratorHasOne()
    {
        // Arrange: the state left by the previous versions, which created the deleted admin again
        await StartWithAdminPasswordAsync(CurrentPassword);
        await CreateOtherAdminAndDeleteDefaultAdminAsync();
        await RecreateAdminWithoutPasswordAsync();

        // Act
        await StartAsync(resetPassword: null);

        // Assert
        (await IsSetupRequiredAsync()).Should().BeFalse();
        (await AdminHasPasswordAsync()).Should().BeFalse();
    }

    [Test]
    public async Task Initialize_ShouldRecreateAdminWithPassword_WhenAdminWasDeletedAndResetPasswordIsValid()
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        await CreateOtherAdminAndDeleteDefaultAdminAsync();

        // Act
        await StartAsync(NewPassword);

        // Assert
        (await CheckAdminPasswordAsync(NewPassword)).Should().BeTrue();
        (await WithAdminAsync((userManager, admin) => userManager.IsInRoleAsync(admin, DatabaseInitializer.AdminRoleName))).Should().BeTrue();
        (await IsSetupRequiredAsync()).Should().BeFalse();
    }

    // A rejected recovery must not create an admin without a password, which anyone could then claim
    [TestCase("temporary_emergency_password", TestName = "{m}(Password not valid)")]
    [TestCase(" Temporary-Passw0rd", TestName = "{m}(Leading space)")]
    [TestCase("Temporary-Passw0rd ", TestName = "{m}(Trailing space)")]
    public async Task Initialize_ShouldNotRecreateAdmin_WhenAdminWasDeletedAndResetPasswordIsRejected(string rejectedPassword)
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        await CreateOtherAdminAndDeleteDefaultAdminAsync();
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(rejectedPassword);

        // Assert
        (await AdminExistsAsync()).Should().BeFalse();
        (await IsSetupRequiredAsync()).Should().BeFalse();
        var error = _loggerProvider.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Error).Which;
        error.Message.Should().Contain(ResetVariable);
        error.Message.Should().NotContain(rejectedPassword.Trim());
    }

    [Test]
    public async Task Initialize_ShouldNotRecreateAdmin_WhenAdminWasDeletedAndResetPasswordIsBlank()
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        await CreateOtherAdminAndDeleteDefaultAdminAsync();

        // Act
        await StartAsync("   ");

        // Assert
        (await AdminExistsAsync()).Should().BeFalse();
        (await IsSetupRequiredAsync()).Should().BeFalse();
    }

    [Test]
    public async Task Initialize_ShouldRecreateAdminAtEveryStart_WhileAValidResetPasswordIsSet()
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        await CreateOtherAdminAndDeleteDefaultAdminAsync();
        await StartAsync(NewPassword);
        await DeleteDefaultAdminAsync();

        // Act
        await StartAsync(NewPassword);

        // Assert
        (await CheckAdminPasswordAsync(NewPassword)).Should().BeTrue();
    }

    [Test]
    public async Task Initialize_ShouldRequireSetup_WhenTheOnlyOtherAdministratorHasNoPassword()
    {
        // Arrange: nobody can sign in, so the setup is the only way in
        await StartAsync(resetPassword: null);
        await WithScopeAsync(async services =>
        {
            var userManager = services.GetRequiredService<UserManager<AppUser>>();
            var other = new AppUser { UserName = OtherAdminEmail, Email = OtherAdminEmail, CreatedAt = DateTime.UtcNow };
            (await userManager.CreateAsync(other)).Succeeded.Should().BeTrue();
            (await userManager.AddToRoleAsync(other, DatabaseInitializer.AdminRoleName)).Succeeded.Should().BeTrue();
            var admin = await userManager.FindByNameAsync(DatabaseInitializer.AdminUserName);
            (await userManager.DeleteAsync(admin!)).Succeeded.Should().BeTrue();
            return true;
        });

        // Act
        await StartAsync(resetPassword: null);

        // Assert
        (await AdminExistsAsync()).Should().BeTrue();
        (await IsSetupRequiredAsync()).Should().BeTrue();
    }

    [Test]
    public async Task Initialize_ShouldRequireSetup_WhenAUserWithPasswordIsNotAnAdministrator()
    {
        // Arrange
        await StartAsync(resetPassword: null);
        await WithScopeAsync(async services =>
        {
            var userManager = services.GetRequiredService<UserManager<AppUser>>();
            var other = new AppUser { UserName = OtherAdminEmail, Email = OtherAdminEmail, CreatedAt = DateTime.UtcNow };
            (await userManager.CreateAsync(other, OtherAdminPassword)).Succeeded.Should().BeTrue();
            return true;
        });

        // Act
        await StartAsync(resetPassword: null);

        // Assert
        (await IsSetupRequiredAsync()).Should().BeTrue();
    }

    [TestCase("true")]
    [TestCase("TRUE")]
    [TestCase(" True ")]
    public async Task Initialize_ShouldTurnOffTwoFactorOfTheAdmin_WhenTheTwoFactorResetIsSet(string value)
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        await EnableTwoFactorAsync(DatabaseInitializer.AdminUserName);
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(resetPassword: null, twoFactorReset: value);

        // Assert: nothing of the second factor is left, and the password is the same
        (await GetTwoFactorStateAsync(DatabaseInitializer.AdminUserName)).Should().Be((false, false, 0));
        (await CheckAdminPasswordAsync(CurrentPassword)).Should().BeTrue();
        (await IsSetupRequiredAsync()).Should().BeFalse();
        var warning = _loggerProvider.Entries.Should().ContainSingle(entry => entry.Level >= LogLevel.Warning).Which;
        warning.Level.Should().Be(LogLevel.Warning);
        warning.Message.Should().Contain(TwoFactorResetVariable);
        warning.Message.Should().Contain("Remove the variable");
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("false")]
    public async Task Initialize_ShouldKeepTwoFactorOfTheAdmin_WhenTheTwoFactorResetIsNotAsked(string? value)
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        await EnableTwoFactorAsync(DatabaseInitializer.AdminUserName);
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(resetPassword: null, twoFactorReset: value);

        // Assert
        (await GetTwoFactorStateAsync(DatabaseInitializer.AdminUserName)).Should().Be((true, true, RecoveryCodeCount));
        _loggerProvider.Entries.Should().NotContain(entry => entry.Level >= LogLevel.Warning);
    }

    [TestCase("yes")]
    [TestCase("1")]
    [TestCase("\"true\"")]
    public async Task Initialize_ShouldKeepTwoFactorOfTheAdminAndLogError_WhenTheTwoFactorResetIsNotValid(string value)
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        await EnableTwoFactorAsync(DatabaseInitializer.AdminUserName);
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(resetPassword: null, twoFactorReset: value);

        // Assert
        (await GetTwoFactorStateAsync(DatabaseInitializer.AdminUserName)).Should().Be((true, true, RecoveryCodeCount));
        var error = _loggerProvider.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Error).Which;
        error.Message.Should().Contain(TwoFactorResetVariable);
        error.Message.Should().Contain("unchanged");
    }

    [Test]
    public async Task Initialize_ShouldChangeNothing_WhenTheTwoFactorResetIsSetAndTwoFactorIsOff()
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        _loggerProvider.Entries.Clear();

        // Act: twice, as with a variable left in place
        await StartAsync(resetPassword: null, twoFactorReset: "true");
        await StartAsync(resetPassword: null, twoFactorReset: "true");

        // Assert
        (await GetTwoFactorStateAsync(DatabaseInitializer.AdminUserName)).Should().Be((false, false, 0));
        (await CheckAdminPasswordAsync(CurrentPassword)).Should().BeTrue();
        _loggerProvider.Entries.Should().NotContain(entry => entry.Level >= LogLevel.Warning);
        _loggerProvider.Entries.Where(entry => entry.Message.Contains(TwoFactorResetVariable)).Should().HaveCount(2);
    }

    [Test]
    public async Task Initialize_ShouldTurnOffTwoFactorAgain_WhileTheTwoFactorResetIsSet()
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        await EnableTwoFactorAsync(DatabaseInitializer.AdminUserName);
        await StartAsync(resetPassword: null, twoFactorReset: "true");
        await EnableTwoFactorAsync(DatabaseInitializer.AdminUserName);

        // Act
        await StartAsync(resetPassword: null, twoFactorReset: "true");

        // Assert
        (await GetTwoFactorStateAsync(DatabaseInitializer.AdminUserName)).Should().Be((false, false, 0));
    }

    [Test]
    public async Task Initialize_ShouldNotTouchOtherAdministrators_WhenTheTwoFactorResetIsSet()
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        await WithScopeAsync(async services =>
        {
            var userService = new UserService(services.GetRequiredService<UserManager<AppUser>>());
            return (await userService.CreateAdminAsync(OtherAdminEmail, OtherAdminPassword)).User != null;
        });
        await EnableTwoFactorAsync(OtherAdminEmail);

        // Act
        await StartAsync(resetPassword: null, twoFactorReset: "true");

        // Assert
        (await GetTwoFactorStateAsync(OtherAdminEmail)).Should().Be((true, true, RecoveryCodeCount));
    }

    [Test]
    public async Task Initialize_ShouldNotRecreateAdmin_WhenAdminWasDeletedAndTheTwoFactorResetIsSet()
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        await CreateOtherAdminAndDeleteDefaultAdminAsync();
        await EnableTwoFactorAsync(OtherAdminEmail);
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(resetPassword: null, twoFactorReset: "true");

        // Assert
        (await AdminExistsAsync()).Should().BeFalse();
        (await GetTwoFactorStateAsync(OtherAdminEmail)).Should().Be((true, true, RecoveryCodeCount));
        _loggerProvider.Entries.Should().ContainSingle(entry => entry.Level >= LogLevel.Warning)
            .Which.Message.Should().Contain(TwoFactorResetVariable);
    }

    [Test]
    public async Task Initialize_ShouldApplyBothRecoveries_WhenThePasswordAndTheTwoFactorResetAreSet()
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        await EnableTwoFactorAsync(DatabaseInitializer.AdminUserName);

        // Act
        await StartAsync(NewPassword, twoFactorReset: "true");

        // Assert
        (await CheckAdminPasswordAsync(NewPassword)).Should().BeTrue();
        (await GetTwoFactorStateAsync(DatabaseInitializer.AdminUserName)).Should().Be((false, false, 0));
    }

    [Test]
    public async Task Initialize_ShouldKeepTwoFactorOfTheAdmin_WhenOnlyThePasswordIsReset()
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        await EnableTwoFactorAsync(DatabaseInitializer.AdminUserName);

        // Act
        await StartAsync(NewPassword);

        // Assert
        (await CheckAdminPasswordAsync(NewPassword)).Should().BeTrue();
        (await GetTwoFactorStateAsync(DatabaseInitializer.AdminUserName)).Should().Be((true, true, RecoveryCodeCount));
    }

    [Test]
    public async Task Initialize_ShouldKeepTwoFactorOfTheAdminAndLogError_WhenTurningItOffFails()
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        await EnableTwoFactorAsync(DatabaseInitializer.AdminUserName);
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(resetPassword: null, failUserSave: true, twoFactorReset: "true");

        // Assert
        (await GetTwoFactorStateAsync(DatabaseInitializer.AdminUserName)).Should().Be((true, true, RecoveryCodeCount));
        var error = _loggerProvider.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Error).Which;
        error.Message.Should().Contain(RejectingUserValidator.ErrorDescription);
    }

    [Test]
    public async Task Initialize_ShouldSayThatTwoFactorIsOff_WhenRemovingTheSecretFails_AndRemoveItAtTheNextStart()
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        await EnableTwoFactorAsync(DatabaseInitializer.AdminUserName);
        _loggerProvider.Entries.Clear();

        // Act: the save that turns it off goes through, the next one does not
        await StartAsync(resetPassword: null, twoFactorReset: "true", userSavesBeforeFailure: 1);
        var stateAfterTheFailure = await GetTwoFactorStateAsync(DatabaseInitializer.AdminUserName);
        var entriesAfterTheFailure = _loggerProvider.Entries.ToList();
        _loggerProvider.Entries.Clear();
        await StartAsync(resetPassword: null, twoFactorReset: "true");

        // Assert
        stateAfterTheFailure.Should().Be((false, true, RecoveryCodeCount));
        entriesAfterTheFailure.Should().ContainSingle(entry => entry.Level == LogLevel.Warning)
            .Which.Message.Should().Contain("was turned off");
        var error = entriesAfterTheFailure.Should().ContainSingle(entry => entry.Level == LogLevel.Error).Which;
        error.Message.Should().Contain("not removed");
        error.Message.Should().Contain(RejectingUserValidator.ErrorDescription);
        (await GetTwoFactorStateAsync(DatabaseInitializer.AdminUserName)).Should().Be((false, false, 0));
        _loggerProvider.Entries.Should().NotContain(entry => entry.Level >= LogLevel.Warning);
        _loggerProvider.Entries.Should().ContainSingle(entry => entry.Message.Contains("were removed"));
    }

    [Test]
    public async Task Initialize_ShouldRecreateAdminWithPasswordAndWithoutTwoFactor_WhenAdminWasDeletedAndBothRecoveriesAreSet()
    {
        // Arrange
        await StartWithAdminPasswordAsync(CurrentPassword);
        await CreateOtherAdminAndDeleteDefaultAdminAsync();
        await EnableTwoFactorAsync(OtherAdminEmail);
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(NewPassword, twoFactorReset: "true");

        // Assert
        (await CheckAdminPasswordAsync(NewPassword)).Should().BeTrue();
        (await GetTwoFactorStateAsync(DatabaseInitializer.AdminUserName)).Should().Be((false, false, 0));
        (await GetTwoFactorStateAsync(OtherAdminEmail)).Should().Be((true, true, RecoveryCodeCount));
        _loggerProvider.Entries.Should().NotContain(entry => entry.Level >= LogLevel.Warning);
    }

    [Test]
    public async Task Initialize_ShouldKeepSetupRequired_WhenAdminHasNoPasswordAndTheTwoFactorResetIsSet()
    {
        // Act: a new installation started with the variable already in place
        await StartAsync(resetPassword: null, twoFactorReset: "true");

        // Assert
        (await IsSetupRequiredAsync()).Should().BeTrue();
        (await AdminHasPasswordAsync()).Should().BeFalse();
        _loggerProvider.Entries.Should().NotContain(entry => entry.Level >= LogLevel.Warning);
    }

    [Test]
    public async Task Initialize_ShouldStoreAnInternationalHostInItsAsciiForm_WithItsLinks()
    {
        // Arrange: a domain as 0.4.0 stored it, the only way it worked then
        await StartAsync(resetPassword: null);
        await AddDomainAsync("münchen.example", "one", "two");
        await AddDomainAsync("example.com", "one");
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(resetPassword: null);

        // Assert
        (await GetHostsAsync()).Should().BeEquivalentTo("localhost", "xn--mnchen-3ya.example", "example.com");
        (await GetLinksAsync()).Should().BeEquivalentTo("xn--mnchen-3ya.example/one", "xn--mnchen-3ya.example/two", "example.com/one");
        _loggerProvider.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Information && entry.Message.Contains("münchen.example"))
            .Which.Message.Should().Contain("xn--mnchen-3ya.example");
        _loggerProvider.Entries.Should().NotContain(entry => entry.Level >= LogLevel.Warning);
    }

    [Test]
    public async Task Initialize_ShouldChangeNothing_WhenTheHostsAreAlreadyInTheirAsciiForm()
    {
        // Arrange
        await StartAsync(resetPassword: null);
        await AddDomainAsync("münchen.example", "one");
        await StartAsync(resetPassword: null);
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(resetPassword: null);

        // Assert
        (await GetHostsAsync()).Should().BeEquivalentTo("localhost", "xn--mnchen-3ya.example");
        (await GetLinksAsync()).Should().BeEquivalentTo("xn--mnchen-3ya.example/one");
        _loggerProvider.Entries.Should().NotContain(entry => entry.Message.Contains("xn--"));
    }

    [Test]
    public async Task Initialize_ShouldKeepTheInternationalHostAndTheLinksOfBoth_WhenItsAsciiFormIsADomainToo()
    {
        // Arrange: 0.4.0 let both be added, and only the one with the characters worked
        await StartAsync(resetPassword: null);
        await AddDomainWithNotFoundUrlAsync("münchen.example", "https://example.com/not-found", "one", "two");
        await AddDomainAsync("xn--mnchen-3ya.example", "three");
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(resetPassword: null);

        // Assert
        (await GetHostsAsync()).Should().BeEquivalentTo("localhost", "xn--mnchen-3ya.example");
        (await GetLinksAsync()).Should().BeEquivalentTo("xn--mnchen-3ya.example/one", "xn--mnchen-3ya.example/two", "xn--mnchen-3ya.example/three");
        (await GetNotFoundUrlAsync("xn--mnchen-3ya.example")).Should().Be("https://example.com/not-found");
        _loggerProvider.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Information && entry.Message.Contains("münchen.example"));
        _loggerProvider.Entries.Should().NotContain(entry => entry.Level >= LogLevel.Warning);
    }

    [Test]
    public async Task Initialize_ShouldKeepTheLinkOfTheInternationalHost_WhenItsAsciiFormIsADomainWithTheSameSlug()
    {
        // Arrange: in 0.4.0 the short link "two" went to the destination of the first domain
        await StartAsync(resetPassword: null);
        await AddDomainAsync("münchen.example", "one", "two");
        await AddDomainAsync("xn--mnchen-3ya.example", "two", "three");
        await AddDomainAsync("example.com", "two");
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(resetPassword: null);

        // Assert: the link of another domain with that slug is not touched
        (await GetHostsAsync()).Should().BeEquivalentTo("localhost", "xn--mnchen-3ya.example", "example.com");
        (await GetLinksAsync()).Should().BeEquivalentTo("xn--mnchen-3ya.example/one", "xn--mnchen-3ya.example/two", "xn--mnchen-3ya.example/three", "example.com/two");
        (await GetDestinationAsync("xn--mnchen-3ya.example", "two")).Should().Be("https://example.com/münchen.example/two");
        _loggerProvider.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Warning)
            .Which.Message.Should().Contain("two").And.Contain("https://example.com/xn--mnchen-3ya.example/two");

        // Act: a second start
        _loggerProvider.Entries.Clear();
        await StartAsync(resetPassword: null);

        // Assert
        (await GetLinksAsync()).Should().BeEquivalentTo("xn--mnchen-3ya.example/one", "xn--mnchen-3ya.example/two", "xn--mnchen-3ya.example/three", "example.com/two");
        _loggerProvider.Entries.Should().NotContain(entry => entry.Message.Contains("xn--"));
    }

    [Test]
    public async Task Initialize_ShouldKeepTheLinksOfBoth_WhenTheirSlugsAreDifferentForTheDatabase()
    {
        // Arrange: SQLite reads "TWO" and "two" as two slugs, so it can hold both
        await StartAsync(resetPassword: null);
        await AddDomainAsync("münchen.example", "two");
        await AddDomainAsync("xn--mnchen-3ya.example", "TWO");
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(resetPassword: null);

        // Assert
        (await GetLinksAsync()).Should().BeEquivalentTo("xn--mnchen-3ya.example/two", "xn--mnchen-3ya.example/TWO");
        _loggerProvider.Entries.Should().NotContain(entry => entry.Level >= LogLevel.Warning);
    }

    [Test]
    public async Task Initialize_ShouldKeepTheLinksOfTheInternationalHost_WhenManySlugsAreOnItsAsciiFormToo()
    {
        // Arrange: more links to delete than one command takes
        var slugs = Enumerable.Range(0, 1200).Select(number => "slug-" + number).ToArray();
        await StartAsync(resetPassword: null);
        await AddDomainAsync("münchen.example", slugs);
        await AddDomainAsync("xn--mnchen-3ya.example", slugs);
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(resetPassword: null);

        // Assert
        (await GetHostsAsync()).Should().BeEquivalentTo("localhost", "xn--mnchen-3ya.example");
        (await GetLinksAsync()).Should().BeEquivalentTo(slugs.Select(slug => "xn--mnchen-3ya.example/" + slug));
        (await GetDestinationAsync("xn--mnchen-3ya.example", "slug-700")).Should().Be("https://example.com/münchen.example/slug-700");
        _loggerProvider.Entries.Count(entry => entry.Level == LogLevel.Warning).Should().Be(slugs.Length);
    }

    // The same name, with the accent as a separate character and in the letter: 0.4.0 looked requests
    // up by the second, whichever was added first
    [TestCase("mu\u0308nchen.example", "münchen.example")]
    [TestCase("münchen.example", "mu\u0308nchen.example")]
    public async Task Initialize_ShouldStoreOneDomain_WhenTwoInternationalHostsHaveTheSameAsciiForm(string first, string second)
    {
        // Arrange
        await StartAsync(resetPassword: null);
        await AddDomainAsync(first, "two", first == "münchen.example" ? "three" : "one");
        await AddDomainAsync(second, "two", second == "münchen.example" ? "three" : "one");
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(resetPassword: null);

        // Assert
        (await GetHostsAsync()).Should().BeEquivalentTo("localhost", "xn--mnchen-3ya.example");
        (await GetLinksAsync()).Should().BeEquivalentTo("xn--mnchen-3ya.example/one", "xn--mnchen-3ya.example/two", "xn--mnchen-3ya.example/three");
        (await GetDestinationAsync("xn--mnchen-3ya.example", "two")).Should().Be("https://example.com/münchen.example/two");
        _loggerProvider.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Warning)
            .Which.Message.Should().Contain("https://example.com/mu\u0308nchen.example/two");
    }

    [Test]
    public async Task Initialize_ShouldLeaveAHostThatHasNoAsciiFormAndWarn()
    {
        // Arrange: a label that is too long once written in the "xn--" form
        var host = new string('ü', 70) + ".example";
        await StartAsync(resetPassword: null);
        await AddDomainAsync(host, "one");
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(resetPassword: null);

        // Assert
        (await GetHostsAsync()).Should().BeEquivalentTo("localhost", host);
        (await GetLinksAsync()).Should().BeEquivalentTo(host + "/one");
        _loggerProvider.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Warning).Which.Message.Should().Contain(host);
    }

    // Hosts 0.4.0 accepted that no request asks for, with or without the conversion
    [TestCase("münchen.example:8080")]
    [TestCase("https://münchen.example/")]
    [TestCase("münchen example")]
    public async Task Initialize_ShouldLeaveAnInternationalHostAndWarn_WhenNoRequestCanAskForIt(string host)
    {
        // Arrange
        await StartAsync(resetPassword: null);
        await AddDomainAsync(host, "one");
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(resetPassword: null);

        // Assert
        (await GetHostsAsync()).Should().BeEquivalentTo("localhost", host);
        (await GetLinksAsync()).Should().BeEquivalentTo(host + "/one");
        _loggerProvider.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Warning).Which.Message.Should().Contain(host);
    }

    [Test]
    public async Task Initialize_ShouldStartAndWarn_WhenTheLinksOfAnInternationalHostCannotBeMoved()
    {
        // Arrange: a link left without its domain, with the host and the slug the moved link would take
        await StartAsync(resetPassword: null);
        await AddDomainAsync("münchen.example", "one", "two");
        await AddLinkAsync("xn--mnchen-3ya.example", "one");
        await AddDomainAsync("zürich.example", "one");
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(resetPassword: null);

        // Assert: nothing of the first is changed, and the second is still converted
        (await GetHostsAsync()).Should().BeEquivalentTo("localhost", "münchen.example", "xn--zrich-kva.example");
        (await GetLinksAsync()).Should().BeEquivalentTo("münchen.example/one", "münchen.example/two", "xn--mnchen-3ya.example/one", "xn--zrich-kva.example/one");
        _loggerProvider.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Warning).Which.Message.Should().Contain("münchen.example");
    }

    [Test]
    public async Task Initialize_ShouldChangeNothing_WhenTheLinksCannotBeMovedAfterALinkWasDeleted()
    {
        // Arrange: the other domain has a link to delete, and a link without domain stops the move
        await StartAsync(resetPassword: null);
        await AddDomainWithNotFoundUrlAsync("münchen.example", "https://example.com/not-found", "one", "two");
        await AddDomainWithNotFoundUrlAsync("XN--MNCHEN-3YA.EXAMPLE", "https://example.com/other-not-found", "two", "three");
        await AddLinkAsync("xn--mnchen-3ya.example", "one");
        _loggerProvider.Entries.Clear();

        // Act
        await StartAsync(resetPassword: null);

        // Assert
        (await GetHostsAsync()).Should().BeEquivalentTo("localhost", "münchen.example", "XN--MNCHEN-3YA.EXAMPLE");
        (await GetLinksAsync()).Should().BeEquivalentTo(
            "münchen.example/one", "münchen.example/two", "XN--MNCHEN-3YA.EXAMPLE/two", "XN--MNCHEN-3YA.EXAMPLE/three", "xn--mnchen-3ya.example/one");
        (await GetDestinationAsync("XN--MNCHEN-3YA.EXAMPLE", "two")).Should().Be("https://example.com/XN--MNCHEN-3YA.EXAMPLE/two");
        (await GetNotFoundUrlAsync("münchen.example")).Should().Be("https://example.com/not-found");
        (await GetNotFoundUrlAsync("XN--MNCHEN-3YA.EXAMPLE")).Should().Be("https://example.com/other-not-found");
        _loggerProvider.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Warning)
            .Which.Message.Should().Contain("münchen.example").And.Contain("delete that link");
    }

    private Task<bool> AddDomainAsync(string host, params string[] slugs) => AddDomainWithNotFoundUrlAsync(host, null, slugs);

    private Task<bool> AddLinkAsync(string host, string slug) => WithScopeAsync(async services =>
    {
        var context = services.GetRequiredService<AppDbContext>();
        context.Links.Add(new Link { Slug = slug, Domain = host, DestinationUrl = "https://example.com/" + slug });
        await context.SaveChangesAsync();
        return true;
    });

    private Task<string> GetDestinationAsync(string host, string slug) => WithScopeAsync(services =>
        services.GetRequiredService<AppDbContext>().Links.Where(link => link.Domain == host && link.Slug == slug).Select(link => link.DestinationUrl).SingleAsync());

    private Task<string?> GetNotFoundUrlAsync(string host) => WithScopeAsync(services =>
        services.GetRequiredService<AppDbContext>().Domains.Where(domain => domain.Host == host).Select(domain => domain.NotFoundRedirectUrl).SingleAsync());

    private Task<bool> AddDomainWithNotFoundUrlAsync(string host, string? notFoundUrl, params string[] slugs) => WithScopeAsync(async services =>
    {
        var context = services.GetRequiredService<AppDbContext>();
        context.Domains.Add(new Domain
        {
            Host = host,
            NotFoundBehavior = notFoundUrl == null ? DomainNotFoundBehavior.OpenShortPage : DomainNotFoundBehavior.RedirectToCustomUrl,
            NotFoundRedirectUrl = notFoundUrl
        });
        context.Links.AddRange(slugs.Select(slug => new Link { Slug = slug, Domain = host, DestinationUrl = $"https://example.com/{host}/{slug}" }));
        await context.SaveChangesAsync();
        return true;
    });

    private Task<List<string>> GetHostsAsync() => WithScopeAsync(services =>
        services.GetRequiredService<AppDbContext>().Domains.Select(domain => domain.Host).ToListAsync());

    private Task<List<string>> GetLinksAsync() => WithScopeAsync(services =>
        services.GetRequiredService<AppDbContext>().Links.Select(link => link.Domain + "/" + link.Slug).ToListAsync());

    private const int RecoveryCodeCount = 10;

    // Same steps as the two-factor endpoints: a secret, the recovery codes, then the flag
    private Task EnableTwoFactorAsync(string userName) => WithScopeAsync(async services =>
    {
        var userManager = services.GetRequiredService<UserManager<AppUser>>();
        var user = await userManager.FindByNameAsync(userName);
        (await userManager.ResetAuthenticatorKeyAsync(user!)).Succeeded.Should().BeTrue();
        (await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user!, RecoveryCodeCount)).Should().HaveCount(RecoveryCodeCount);
        (await userManager.SetTwoFactorEnabledAsync(user!, true)).Succeeded.Should().BeTrue();
        return true;
    });

    private Task<(bool IsEnabled, bool HasSecret, int RecoveryCodes)> GetTwoFactorStateAsync(string userName) =>
        WithScopeAsync(async services =>
        {
            var userManager = services.GetRequiredService<UserManager<AppUser>>();
            var user = await userManager.FindByNameAsync(userName);
            return (
                await userManager.GetTwoFactorEnabledAsync(user!),
                await userManager.GetAuthenticatorKeyAsync(user!) != null,
                await userManager.CountRecoveryCodesAsync(user!));
        });

    // Same steps as the dashboard: create a second administrator, then delete the default one
    private Task CreateOtherAdminAndDeleteDefaultAdminAsync() => WithScopeAsync(async services =>
    {
        var userManager = services.GetRequiredService<UserManager<AppUser>>();
        var userService = new UserService(userManager);
        var (otherAdmin, _) = await userService.CreateAdminAsync(OtherAdminEmail, OtherAdminPassword);
        otherAdmin.Should().NotBeNull();

        var admin = await userManager.FindByNameAsync(DatabaseInitializer.AdminUserName);
        var (deleted, _) = await userService.DeleteAsync(admin!.Id);
        deleted.Should().BeTrue();
        return true;
    });

    private Task DeleteDefaultAdminAsync() => WithScopeAsync(async services =>
    {
        var userManager = services.GetRequiredService<UserManager<AppUser>>();
        var admin = await userManager.FindByNameAsync(DatabaseInitializer.AdminUserName);
        var (deleted, _) = await new UserService(userManager).DeleteAsync(admin!.Id);
        deleted.Should().BeTrue();
        return true;
    });

    private Task RecreateAdminWithoutPasswordAsync() => WithScopeAsync(async services =>
    {
        var userManager = services.GetRequiredService<UserManager<AppUser>>();
        var admin = new AppUser { UserName = DatabaseInitializer.AdminUserName, EmailConfirmed = true, CreatedAt = DateTime.UtcNow };
        (await userManager.CreateAsync(admin)).Succeeded.Should().BeTrue();
        (await userManager.AddToRoleAsync(admin, DatabaseInitializer.AdminRoleName)).Succeeded.Should().BeTrue();
        await services.GetRequiredService<ISettingService>()
            .SetSettingAsync(DatabaseInitializer.InitialAdminSetupRequiredKey, "true");
        return true;
    });

    private Task<bool> AdminExistsAsync() => WithScopeAsync(async services =>
        await services.GetRequiredService<UserManager<AppUser>>().FindByNameAsync(DatabaseInitializer.AdminUserName) != null);

    private Task<bool> CheckPasswordAsync(string userName, string password) => WithScopeAsync(async services =>
    {
        var userManager = services.GetRequiredService<UserManager<AppUser>>();
        var user = await userManager.FindByNameAsync(userName);
        return user != null && await userManager.CheckPasswordAsync(user, password);
    });

    private async Task StartWithAdminPasswordAsync(string password)
    {
        await StartAsync(resetPassword: null);

        // Same steps as the initial setup endpoint
        await using var provider = BuildProvider(resetPassword: null);
        using var scope = provider.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var admin = await userManager.FindByNameAsync(DatabaseInitializer.AdminUserName);
        (await userManager.AddPasswordAsync(admin!, password)).Succeeded.Should().BeTrue();
        await scope.ServiceProvider.GetRequiredService<ISettingService>()
            .SetSettingAsync(DatabaseInitializer.InitialAdminSetupRequiredKey, "false");
    }

    private async Task StartAsync(
        string? resetPassword,
        bool failUserSave = false,
        string? twoFactorReset = null,
        int userSavesBeforeFailure = 0,
        string? jwtSecretKey = null)
    {
        await using var provider = BuildProvider(resetPassword, failUserSave || userSavesBeforeFailure > 0, twoFactorReset, userSavesBeforeFailure, jwtSecretKey);
        using var scope = provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DatabaseInitializer>().InitializeAsync();
    }

    private Task<bool> IsSetupRequiredAsync() => WithScopeAsync(services =>
        services.GetRequiredService<ISettingService>().GetSettingAsync(DatabaseInitializer.InitialAdminSetupRequiredKey, true));

    private Task<string?> GetSettingAsync(string key) => WithScopeAsync(services =>
        services.GetRequiredService<ISettingService>().GetSettingAsync(key));

    private Task<bool> AdminHasPasswordAsync() => WithAdminAsync((userManager, admin) => userManager.HasPasswordAsync(admin));

    private Task<bool> CheckAdminPasswordAsync(string password) =>
        WithAdminAsync((userManager, admin) => userManager.CheckPasswordAsync(admin, password));

    private Task<string> GetAdminSecurityStampAsync() =>
        WithAdminAsync((userManager, admin) => userManager.GetSecurityStampAsync(admin));

    private Task<T> WithAdminAsync<T>(Func<UserManager<AppUser>, AppUser, Task<T>> read) => WithScopeAsync(async services =>
    {
        var userManager = services.GetRequiredService<UserManager<AppUser>>();
        var admin = await userManager.FindByNameAsync(DatabaseInitializer.AdminUserName);
        admin.Should().NotBeNull();
        return await read(userManager, admin!);
    });

    private async Task<T> WithScopeAsync<T>(Func<IServiceProvider, Task<T>> read)
    {
        await using var provider = BuildProvider(resetPassword: null);
        using var scope = provider.CreateScope();
        return await read(scope.ServiceProvider);
    }

    // Same registrations as Program.cs for the services the initializer uses
    private ServiceProvider BuildProvider(
        string? resetPassword,
        bool failUserSave = false,
        string? twoFactorReset = null,
        int userSavesBeforeFailure = 0,
        string? jwtSecretKey = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [ResetVariable] = resetPassword,
                [TwoFactorResetVariable] = twoFactorReset,
                [JwtKeyVariable] = jwtSecretKey
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Information).AddProvider(_loggerProvider));
        services.AddSingleton<IConfiguration>(configuration);
        services.AddDbContext<AppDbContext, SqliteDbContext>(options => options.UseSqlite(_connection));
        services.AddIdentityCore<AppUser>(AuthProtection.ConfigureIdentity)
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<AppDbContext>();
        if (failUserSave)
        {
            services.AddScoped<IUserValidator<AppUser>>(_ => new RejectingUserValidator(userSavesBeforeFailure));
        }

        services.AddScoped<ISettingService, SettingService>();
        // The real provider only when the test gives a key: the other tests do not look at it
        if (jwtSecretKey == null)
        {
            services.AddSingleton(new Mock<IJwtKeyProvider>().Object);
        }
        else
        {
            services.AddMemoryCache();
            services.AddScoped<IJwtKeyProvider, JwtKeyProvider>();
        }

        services.AddScoped<DatabaseInitializer>();
        return services.BuildServiceProvider();
    }

    // Identity runs the user validators before every save of a user: rejecting here makes the save fail
    // The first saves can be let through, to make a later one fail
    private sealed class RejectingUserValidator(int savesBeforeFailure) : IUserValidator<AppUser>
    {
        public const string ErrorDescription = "Save rejected by the test.";

        private int _saves;

        public Task<IdentityResult> ValidateAsync(UserManager<AppUser> manager, AppUser user) =>
            Task.FromResult(++_saves <= savesBeforeFailure
                ? IdentityResult.Success
                : IdentityResult.Failed(new IdentityError { Code = "TestFailure", Description = ErrorDescription }));
    }

    private sealed record LogEntry(LogLevel Level, string Message);

    private sealed class RecordingLoggerProvider : ILoggerProvider
    {
        public List<LogEntry> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(categoryName, Entries);

        public void Dispose()
        {
        }

        private sealed class RecordingLogger(string categoryName, List<LogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            // Only the initializer is recorded: Entity Framework logs its own commands
            public bool IsEnabled(LogLevel logLevel) => categoryName == typeof(DatabaseInitializer).FullName;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (IsEnabled(logLevel))
                {
                    entries.Add(new LogEntry(logLevel, formatter(state, exception)));
                }
            }
        }
    }
}
