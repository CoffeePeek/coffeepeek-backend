using System.Text.Json;
using CoffeePeek.Testing;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

public sealed partial class LoyaltyProgramsLiveTests
{
    [Fact]
    public async Task ManualLoyaltyApiFixtureSession()
    {
        var fixtureFile = Environment.GetEnvironmentVariable("COFFEEPEEK_LOYALTY_FIXTURE_FILE");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(fixtureFile), "Explicit local-only fixture session; see docs/loyalty-local-acceptance.md.");
        var pg = LivePostgresServer.ParseAdminConnectionString(Environment.GetEnvironmentVariable(LivePostgresServer.EnvVar));
        Assert.Contains(pg.Host, new[] { "127.0.0.1", "::1", "localhost" });
        Assert.True(Path.IsPathFullyQualified(fixtureFile!), "Supply an absolute path for a new file in a private temp directory.");
        Assert.False(File.Exists(fixtureFile), "Use a fresh fixture file name.");

        clock.Now = DateTime.UtcNow;
        var s = await Setup();
        Guid staff = Guid.NewGuid(), member = Guid.NewGuid();
        await using var host = await LoyaltyFixtureHost.StartAsync(fixture, TimeProvider.System,
            new HashSet<Guid> { s.Seed.Owner, staff, member }, Ct);
        var roles = await ProvisionApiActors(host, s, staff, member, TimeProvider.System);
        var duration = ReadFixtureDuration();
        var until = DateTime.UtcNow.Add(duration);
        var options = new FileStreamOptions { Access = FileAccess.Write, Mode = FileMode.CreateNew, Share = FileShare.None, Options = FileOptions.Asynchronous };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var created = false;
        try
        {
            await using (var stream = new FileStream(fixtureFile!, options))
            {
                created = true;
                await JsonSerializer.SerializeAsync(stream, new
                {
                    gatewayUrl = host.GatewayAddress, sessionEndsAtUtc = until,
                    memberJwt = host.Token(member), staffJwt = host.Token(staff),
                    roles.MembershipId, roles.PointId, drinkDefinitionId = s.Seed.Drink, s.Program.ProgramId
                }, JsonSerializerOptions.Web, Ct);
            }
            await Task.Delay(duration, Ct);
        }
        finally
        {
            if (created) File.Delete(fixtureFile!);
        }
    }

    private static TimeSpan ReadFixtureDuration()
    {
        var text = Environment.GetEnvironmentVariable("COFFEEPEEK_LOYALTY_FIXTURE_SECONDS");
        if (string.IsNullOrEmpty(text)) return TimeSpan.FromMinutes(10);
        if (!int.TryParse(text, out var seconds) || seconds is < 5 or > 600)
            throw new InvalidOperationException("Set fixture duration to between 5 and 600 seconds.");
        return TimeSpan.FromSeconds(seconds);
    }
}
