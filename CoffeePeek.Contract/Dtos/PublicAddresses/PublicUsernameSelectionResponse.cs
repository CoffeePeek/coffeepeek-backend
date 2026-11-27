namespace CoffeePeek.Contract.Dtos.PublicAddresses;

public sealed record PublicUsernameSelectionResponse(
    string Username, bool UsernameSelectionRequired, PublicAddressDto? Address);
