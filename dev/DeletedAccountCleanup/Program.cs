using CoffeePeek.DeletedAccountCleanup;

const string Usage = """
    Usage:
      preview
      apply --min-users N --confirm N
    N after --min-users: users shown in the admin panel. N after --confirm: deleted accounts shown by preview.
    """;

int minimumAccounts = 0, confirmed = 0;
var apply = args is ["apply", "--min-users", var users, "--confirm", var count] &&
    int.TryParse(users, out minimumAccounts) && int.TryParse(count, out confirmed);
if (!apply && args is not ["preview"])
{
    Console.Error.WriteLine(Usage);
    return 2;
}

var cleanup = new AccountCleanup(Required("ACCOUNT_DB"), Required("SHOPS_DB"));
try
{
    if (!apply)
    {
        var plan = await cleanup.PreviewAsync(CancellationToken.None);
        Print(plan);
        if (plan.Refusal is null) return 0;
        Console.Error.WriteLine("Do not apply: " + plan.Refusal);
        return 1;
    }

    await using var publisher = await DeletionPublisher.StartAsync(CancellationToken.None);
    var left = await cleanup.ApplyAsync(minimumAccounts, confirmed, publisher.PublishAsync, TimeSpan.FromMinutes(2), CancellationToken.None);
    Print(left);
    Console.WriteLine(left.Deleted.Count == 0 ? "Done: nothing is left." : "Some data is left. Check the Shops log, then run the preview again.");
    return left.Deleted.Count == 0 ? 0 : 1;
}
catch (CleanupRefusedException refused)
{
    Console.Error.WriteLine("Refused: " + refused.Message);
    return 1;
}

static string Required(string name) =>
    Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : throw new InvalidOperationException($"{name} is required.");

// Counts only: ids of people must not reach the terminal or its log.
static void Print(CleanupPlan plan)
{
    Console.WriteLine($"Users in Account: {plan.Accounts}");
    Console.WriteLine($"People with personal data in Shops: {plan.ShopsOwners}");
    Console.WriteLine($"Deleted accounts with data left: {plan.Deleted.Count}");
    foreach (var (kind, rows) in plan.Rows.OrderBy(x => x.Key)) Console.WriteLine($"  {kind}: {rows}");
}
