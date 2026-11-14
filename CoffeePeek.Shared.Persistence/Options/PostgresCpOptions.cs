namespace CoffeePeek.Shared.Persistence;

public class PostgresCpOptions
{
    public string ConnectionString { get; set; } = null!;
    public bool ManageWolverineStorage { get; set; } = true;
}
