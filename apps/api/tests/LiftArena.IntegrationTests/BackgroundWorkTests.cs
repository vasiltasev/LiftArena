using System.Net;
using System.Security.Claims;
using Hangfire;
using Hangfire.Storage;
using LiftArena.Host.Jobs;
using LiftArena.Host.Worker;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace LiftArena.IntegrationTests;

/// <summary>Worker mode, Hangfire storage and the jobs dashboard, in the real host against the migrated database.</summary>
[Collection(OutboxCollection.Name)]
public sealed class BackgroundWorkTests(DatabaseFixture fixture)
{
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Worker_mode_delivers_pending_outbox_messages_registers_recurring_jobs_and_exits()
    {
        var gymId = Guid.CreateVersion7();
        var messageId = Guid.CreateVersion7();
        await TestData.ExecuteAsync(
            fixture.AdminConnectionString,
            """
            INSERT INTO tenancy.outbox_messages (id, type, payload, tenant_gym_id, occurred_at, next_attempt_at, attempts)
            VALUES ($1, 'tenancy.gym_created', $2::jsonb, $3, now(), now(), 0)
            """,
            messageId,
            $$"""{"gymId":"{{gymId}}","slug":"worker-test","name":"Worker test","occurredAt":"2026-12-07T10:00:00Z"}""",
            gymId);

        var exitCode = await fixture.Api.Services.GetRequiredService<WorkerRunner>().RunDueWorkAsync(Ct);

        exitCode.ShouldBe(0);
        (await ProcessedAtAsync(messageId)).ShouldNotBeNull();

        using var connection = fixture.Api.Services.GetRequiredService<JobStorage>().GetConnection();
        connection.GetRecurringJobs().ShouldContain(job => job.Id == RecurringJobs.MessagingCleanup);
    }

    [Fact]
    public async Task Migrate_mode_installed_hangfire_in_its_own_schema_usable_by_the_app_role()
    {
        // The API connects as the restricted app role; Hangfire must be able to read and write its tables as that role.
        await using var dataSource = NpgsqlDataSource.Create(fixture.AppConnectionString);
        await using var command = dataSource.CreateCommand("SELECT count(*) FROM hangfire.job");
        (await command.ExecuteScalarAsync(Ct)).ShouldBeOfType<long>();
    }

    [Fact]
    public async Task The_jobs_dashboard_needs_a_platform_admin()
    {
        using var anonymous = fixture.Api.ClientFor(null);
        (await anonymous.GetAsync(JobsDashboard.Path, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        using var member = fixture.Api.ClientFor(Guid.CreateVersion7());
        (await member.GetAsync(JobsDashboard.Path, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        using var admin = fixture.Api.ClientFor(Guid.CreateVersion7());
        admin.DefaultRequestHeaders.Add(TestLogin.PlatformAdminHeader, "true");
        var page = await admin.GetAsync(JobsDashboard.Path, Ct);
        page.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await page.Content.ReadAsStringAsync(Ct)).ShouldContain("LiftArena jobs");
    }

    [Theory]
    [InlineData("Development", "127.0.0.1", false, true)]
    [InlineData("Development", "192.168.1.20", false, false)]
    [InlineData("Production", "127.0.0.1", false, false)]
    [InlineData("Production", "203.0.113.5", true, true)]
    public async Task Dashboard_access_rule(string environment, string ip, bool platformAdmin, bool allowed)
    {
        var http = new DefaultHttpContext { Connection = { RemoteIpAddress = IPAddress.Parse(ip) } };
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            platformAdmin ? [new Claim(JobsDashboardAccessHandler.PlatformAdminClaim, "true")] : [], "test"));
        var requirement = new JobsDashboardAccess();
        var context = new AuthorizationHandlerContext([requirement], user, http);

        await new JobsDashboardAccessHandler(new FakeEnvironment(environment)).HandleAsync(context);

        context.HasSucceeded.ShouldBe(allowed);
    }

    private async Task<DateTime?> ProcessedAtAsync(Guid messageId)
    {
        await using var dataSource = NpgsqlDataSource.Create(fixture.AdminConnectionString);
        await using var command = dataSource.CreateCommand("SELECT processed_at FROM tenancy.outbox_messages WHERE id = $1");
        command.Parameters.Add(new NpgsqlParameter { Value = messageId });
        return await command.ExecuteScalarAsync(Ct) as DateTime?;
    }

    private sealed class FakeEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "LiftArena.Host";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
