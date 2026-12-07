using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using DealDrop.Api.Security;
using DealDrop.Application.Authorization;
using DealDrop.Domain.Deals;
using DealDrop.Domain.Reservations;
using DealDrop.Infrastructure.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DealDrop.IntegrationTests;

public sealed partial class AuthenticationApiTests
{
    [Theory]
    [InlineData("Customer")]
    [InlineData("DealManager")]
    public async Task NonAdminUsersCannotReadOrCreateStaffAccounts(string role)
    {
        var id = await CreateAccountAsync("not-admin@example.test", role);
        using var browser = await LoggedInAsync("not-admin@example.test");
        using var list = await browser.GetAsync(Users);
        await AssertProblemAsync(list, HttpStatusCode.Forbidden, "FORBIDDEN");
        using var get = await browser.GetAsync($"{Users}/{id}");
        await AssertProblemAsync(get, HttpStatusCode.Forbidden, "FORBIDDEN");
        using var post = await StaffAsync(browser, "new-admin@example.test", "Admin");
        await AssertProblemAsync(post, HttpStatusCode.Forbidden, "FORBIDDEN");
        using var update = await browser.SendAsync(HttpMethod.Patch, $"{Users}/{id}/role", new { role = "Admin" });
        await AssertProblemAsync(update, HttpStatusCode.Forbidden, "FORBIDDEN");
    }

    [Fact]
    public async Task AdminCanCreateStaffAndReadPaginatedFilteredAccounts()
    {
        await CreateAccountAsync("admin@example.test", "Admin");
        await CreateAccountAsync("inactive-manager@example.test", "DealManager", isActive: false);
        await CreateAccountAsync("customer@example.test", "Customer");
        using var admin = await LoggedInAsync("admin@example.test");
        using var created = await StaffAsync(admin, "active-manager@example.test", "DealManager");
        var staff = await ReadUserAsync(created, HttpStatusCode.Created);
        Assert.Equal("DealManager", staff.Role);
        Assert.True(staff.IsActive);

        using var disallowedRole = await StaffAsync(admin, "not-staff@example.test", "Customer");
        await AssertProblemAsync(disallowedRole, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        using var missingCsrf = await admin.SendAsync(HttpMethod.Post, $"{Users}/staff",
            new { fullName = "New staff member", email = "no-csrf@example.test", password = _password, role = "Admin" },
            useCsrf: false);
        await AssertProblemAsync(missingCsrf, HttpStatusCode.BadRequest, "CSRF_VALIDATION_FAILED");

        using var get = await admin.GetAsync($"{Users}/{staff.Id}");
        Assert.Equal(staff, await ReadUserAsync(get, HttpStatusCode.OK));
        using var notFound = await admin.GetAsync($"{Users}/{Guid.NewGuid()}");
        await AssertProblemAsync(notFound, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND");
        using var list = await admin.GetAsync($"{Users}?page=1&pageSize=1&role=DealManager&isActive=true");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var data = await list.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, data.GetProperty("page").GetInt32());
        Assert.Equal(1, data.GetProperty("pageSize").GetInt32());
        Assert.Equal(1, data.GetProperty("totalCount").GetInt32());
        Assert.Equal(staff.Id, data.GetProperty("items").EnumerateArray().Single().GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task RoleChangeAndDeactivationRevokeEverySessionAndReactivationDoesNotRestoreThem()
    {
        await CreateAccountAsync("admin@example.test", "Admin");
        var userId = await CreateAccountAsync("customer@example.test", "Customer");
        using var admin = await LoggedInAsync("admin@example.test");
        using var first = await LoggedInAsync("customer@example.test");
        using var second = await LoggedInAsync("customer@example.test");
        using var roleChange = await admin.SendAsync(HttpMethod.Patch, $"{Users}/{userId}/role", new { role = "DealManager" });
        Assert.Equal("DealManager", (await ReadUserAsync(roleChange, HttpStatusCode.OK)).Role);
        await AssertInvalidSessionAsync(first);
        await AssertInvalidSessionAsync(second);

        using var third = await LoggedInAsync("customer@example.test");
        using var current = await third.GetAsync(Me);
        Assert.Equal("DealManager", (await ReadUserAsync(current, HttpStatusCode.OK)).Role);
        using var deactivate = await SetActiveAsync(admin, userId, isActive: false);
        Assert.False((await ReadUserAsync(deactivate, HttpStatusCode.OK)).IsActive);
        await AssertInvalidSessionAsync(third);
        await using var database = postgres.CreateRuntimeContext();
        Assert.NotNull(await database.Users.Where(user => user.Id == userId).Select(user => user.DeactivatedAt).SingleAsync());

        using var activate = await SetActiveAsync(admin, userId, isActive: true);
        Assert.True((await ReadUserAsync(activate, HttpStatusCode.OK)).IsActive);
        Assert.Null(await database.Users.Where(user => user.Id == userId).Select(user => user.DeactivatedAt).SingleAsync());
        await AssertInvalidSessionAsync(first);
        await AssertInvalidSessionAsync(second);
        await AssertInvalidSessionAsync(third);
        using var fresh = await LoggedInAsync("customer@example.test");
        using var me = await fresh.GetAsync(Me);
        Assert.Equal(userId, (await ReadUserAsync(me, HttpStatusCode.OK)).Id);
    }

    [Fact]
    public async Task LastActiveAdminCannotDeactivateOrDemoteTheirAccount()
    {
        var id = await CreateAccountAsync("admin@example.test", "Admin");
        await CreateAccountAsync("inactive-admin@example.test", "Admin", isActive: false);
        using var admin = await LoggedInAsync("admin@example.test");

        using var deactivate = await SetActiveAsync(admin, id, isActive: false);
        await AssertProblemAsync(deactivate, HttpStatusCode.Conflict, "ADMIN_STATE_CONFLICT");
        using var demote = await admin.SendAsync(HttpMethod.Patch, $"{Users}/{id}/role", new { role = "DealManager" });
        await AssertProblemAsync(demote, HttpStatusCode.Conflict, "ADMIN_STATE_CONFLICT");
        using var me = await admin.GetAsync(Me);
        Assert.Equal("Admin", (await ReadUserAsync(me, HttpStatusCode.OK)).Role);
    }

    [Fact]
    public async Task ConcurrentAdminDeactivationAndDemotionLeaveOneActiveAdmin()
    {
        var firstId = await CreateAccountAsync("first@example.test", "Admin");
        var secondId = await CreateAccountAsync("second@example.test", "Admin");
        using var first = await LoggedInAsync("first@example.test");
        using var second = await LoggedInAsync("second@example.test");

        var results = await Task.WhenAll(SetActiveAsync(first, firstId, isActive: false),
            second.SendAsync(HttpMethod.Patch, $"{Users}/{secondId}/role", new { role = "DealManager" }));
        using var success = Assert.Single(results, response => response.StatusCode == HttpStatusCode.OK);
        using var conflict = Assert.Single(results, response => response.StatusCode == HttpStatusCode.Conflict);
        await AssertProblemAsync(conflict, HttpStatusCode.Conflict, "ADMIN_STATE_CONFLICT");

        await using var database = postgres.CreateRuntimeContext();
        var activeAdmins = from user in database.Users
                           join membership in database.UserRoles on user.Id equals membership.UserId
                           join role in database.Roles on membership.RoleId equals role.Id
                           where user.IsActive && role.Name == "Admin"
                           select user.Id;
        Assert.Equal(1, await activeAdmins.CountAsync());
    }

    [Fact]
    public async Task LoginRacingDeactivationLeavesNoUsableSession()
    {
        await CreateAccountAsync("admin@example.test", "Admin");
        var userId = await CreateAccountAsync("customer@example.test", "Customer");
        using var admin = await LoggedInAsync("admin@example.test");
        using var customer = _api.CreateBrowser();
        await customer.GetCsrfAsync();

        var results = await Task.WhenAll(LoginAsync(customer, "customer@example.test"),
            SetActiveAsync(admin, userId, isActive: false));
        using var signIn = results[0];
        using var deactivate = results[1];
        Assert.Contains(signIn.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Unauthorized });
        Assert.False((await ReadUserAsync(deactivate, HttpStatusCode.OK)).IsActive);
        await AssertInvalidSessionAsync(customer);
        await using var database = postgres.CreateRuntimeContext();
        Assert.False(await database.Sessions.AnyAsync(session => session.UserId == userId && session.RevokedAt == null));
    }

    [Fact]
    public async Task AuthorizationPoliciesEnforceRoleOwnershipAndState()
    {
        await using var scope = _api.Services.CreateAsyncScope();
        var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var admin = Principal(Guid.NewGuid(), "Admin");
        var managerId = Guid.NewGuid();
        var manager = Principal(managerId, "DealManager");
        var customerId = Guid.NewGuid();
        var customer = Principal(customerId, "Customer");
        var other = Guid.NewGuid();

        Assert.False((await authorization.AuthorizeAsync(customer, null, AccessPolicies.StaffOnly)).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(manager, null, AccessPolicies.CustomerOnly)).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(admin, null, AccessPolicies.CustomerOnly)).Succeeded);
        Assert.True((await authorization.AuthorizeAsync(manager, null, AccessPolicies.StaffOnly)).Succeeded);
        Assert.True((await authorization.AuthorizeAsync(customer, null, AccessPolicies.CustomerOnly)).Succeeded);
        Assert.True((await authorization.AuthorizeAsync(admin, new DealResource(other, DealStatus.Live), AccessPolicies.StaffDeal)).Succeeded);
        Assert.True((await authorization.AuthorizeAsync(manager, new DealRelatedResource(managerId), AccessPolicies.StaffDeal)).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(manager, new DealRelatedResource(other), AccessPolicies.StaffDeal)).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(customer, new DealResource(other, DealStatus.Draft), AccessPolicies.StaffDeal)).Succeeded);
        Assert.True((await authorization.AuthorizeAsync(customer, new CustomerResource(customerId), AccessPolicies.CustomerRecord)).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(customer, new CustomerResource(other), AccessPolicies.CustomerRecord)).Succeeded);
        Assert.True((await authorization.AuthorizeAsync(customer, new ReservationResource(customerId, ReservationStatus.Held), AccessPolicies.CustomerHeldReservation)).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(customer, new ReservationResource(customerId, ReservationStatus.Expired), AccessPolicies.CustomerHeldReservation)).Succeeded);
    }

    [Fact]
    public async Task DemoSeederCreatesRequiredAccountsAndDoesNotOverwritePasswords()
    {
        await using var scope = _api.Services.CreateAsyncScope();
        var seeder = scope.ServiceProvider.GetRequiredService<DemoAccountSeeder>();
        Assert.Equal(53, await seeder.SeedAsync(_password, _password + " manager", _password + " reviewer",
            _password + " customers", CancellationToken.None));
        await using var database = postgres.CreateRuntimeContext();
        var before = await database.Users.ToDictionaryAsync(user => user.Id, user => user.PasswordHash);
        Assert.Equal(53, before.Count);

        Assert.Equal(0, await seeder.SeedAsync(_password + " changed admin", _password + " changed manager",
            _password + " changed reviewer", _password + " changed customers", CancellationToken.None));
        Assert.Equal(53, await database.Users.CountAsync());
        Assert.Equal(53, await database.Users.CountAsync(user => user.IsActive));
        Assert.Equal(3, await database.Roles.CountAsync());
        var after = await database.Users.ToDictionaryAsync(user => user.Id, user => user.PasswordHash);
        Assert.True(before.All(entry => after.TryGetValue(entry.Key, out var hash) && entry.Value == hash));

        var accountRoles = await (from membership in database.UserRoles
                                  join role in database.Roles on membership.RoleId equals role.Id
                                  group membership by role.Name into memberships
                                  select new { Role = memberships.Key, Count = memberships.Count() }).ToListAsync();
        Assert.Equal(1, Assert.Single(accountRoles, group => group.Role == "Admin").Count);
        Assert.Equal(1, Assert.Single(accountRoles, group => group.Role == "DealManager").Count);
        Assert.Equal(51, Assert.Single(accountRoles, group => group.Role == "Customer").Count);
    }

    private Task<HttpResponseMessage> StaffAsync(TestBrowser browser, string email, string role) =>
        browser.SendAsync(HttpMethod.Post, $"{Users}/staff", new { fullName = "New staff member", email, password = _password, role });

    private static Task<HttpResponseMessage> SetActiveAsync(TestBrowser browser, Guid id, bool isActive) =>
        browser.SendAsync(HttpMethod.Patch, $"{Users}/{id}/status", new { isActive });

    private static async Task AssertInvalidSessionAsync(TestBrowser browser)
    {
        using var me = await browser.GetAsync(Me);
        await AssertProblemAsync(me, HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
    }

    private static ClaimsPrincipal Principal(Guid userId, string role) => new(new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(ClaimTypes.Role, role)], "Testing"));
}
