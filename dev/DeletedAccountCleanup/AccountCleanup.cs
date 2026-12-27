using CoffeePeek.Contract.Events.Account;
using Npgsql;

namespace CoffeePeek.DeletedAccountCleanup;

/// <summary>
/// Finds Shops data of accounts that no longer exist and publishes their deletion event again.
/// It only reads both databases: the regular Shops handlers do the erasing.
/// </summary>
public sealed class AccountCleanup(string accountDatabase, string shopsDatabase)
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    public async Task<CleanupPlan> PreviewAsync(CancellationToken ct)
    {
        // Shops first: someone who registers in between is then already in the later Account read.
        var rows = await ReadShopsAsync(ct);
        var accounts = await ReadAccountsAsync(ct);
        var owners = rows.Select(x => x.Owner).ToHashSet();
        var deleted = owners.Where(x => !accounts.Contains(x)).ToHashSet();
        var counts = rows.Where(x => deleted.Contains(x.Owner)).GroupBy(x => x.Kind).ToDictionary(x => x.Key, x => x.Sum(row => row.Count));
        return new(accounts.Count, owners.Count, deleted, counts);
    }

    /// <param name="minimumAccounts">Number of users the operator sees in the admin panel.</param>
    /// <param name="confirmedDeleted">Number of deleted accounts the operator saw in the preview.</param>
    /// <returns>What is still left: accounts found by the run whose data did not disappear before the timeout.</returns>
    public async Task<CleanupPlan> ApplyAsync(int minimumAccounts, int confirmedDeleted,
        Func<AccountDeletionRequestedV1, Task> publish, TimeSpan timeout, CancellationToken ct)
    {
        var plan = await PreviewAsync(ct);
        if (plan.Refusal is { } refusal) throw new CleanupRefusedException(refusal);
        if (minimumAccounts < 1 || plan.Accounts < minimumAccounts)
            throw new CleanupRefusedException($"Account has {plan.Accounts} users, expected at least {minimumAccounts}.");
        if (plan.Deleted.Count == 0) return plan;
        if (plan.Deleted.Count != confirmedDeleted)
            throw new CleanupRefusedException($"Found {plan.Deleted.Count} deleted accounts, but {confirmedDeleted} were confirmed. Run the preview again.");

        foreach (var user in plan.Deleted)
        {
            // Checked again right before the irreversible step.
            if (await AccountExistsAsync(user, ct)) throw new CleanupRefusedException("An account considered deleted exists. Run the preview again.");
            await publish(new(Guid.NewGuid(), user, DateTime.UtcNow));
        }
        return await WaitAsync(plan.Deleted, timeout, ct);
    }

    private async Task<CleanupPlan> WaitAsync(IReadOnlySet<Guid> published, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            var left = await PreviewAsync(ct);
            if (!left.Deleted.Overlaps(published) || DateTime.UtcNow >= deadline) return left;
            await Task.Delay(PollInterval, ct);
        }
    }

    private async Task<List<(string Kind, Guid Owner, long Count)>> ReadShopsAsync(CancellationToken ct)
    {
        await using var connection = await OpenAsync(shopsDatabase, ct);
        await using var command = new NpgsqlCommand(ShopsPersonalData.Sql, connection);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var rows = new List<(string, Guid, long)>();
        while (await reader.ReadAsync(ct)) rows.Add((reader.GetString(0), reader.GetGuid(1), reader.GetInt64(2)));
        return rows;
    }

    private async Task<HashSet<Guid>> ReadAccountsAsync(CancellationToken ct)
    {
        await using var connection = await OpenAsync(accountDatabase, ct);
        await using var command = new NpgsqlCommand("""SELECT "Id" FROM "Users" """, connection);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var accounts = new HashSet<Guid>();
        while (await reader.ReadAsync(ct)) accounts.Add(reader.GetGuid(0));
        return accounts;
    }

    private async Task<bool> AccountExistsAsync(Guid user, CancellationToken ct)
    {
        await using var connection = await OpenAsync(accountDatabase, ct);
        await using var command = new NpgsqlCommand("""SELECT EXISTS (SELECT 1 FROM "Users" WHERE "Id" = $1)""", connection);
        command.Parameters.Add(new() { Value = user });
        return (bool)(await command.ExecuteScalarAsync(ct))!;
    }

    private static async Task<NpgsqlConnection> OpenAsync(string database, CancellationToken ct)
    {
        var settings = new NpgsqlConnectionStringBuilder(database);
        settings.Options = $"{settings.Options} -c default_transaction_read_only=on".Trim();
        var connection = new NpgsqlConnection(settings.ConnectionString);
        await connection.OpenAsync(ct);
        return connection;
    }
}
