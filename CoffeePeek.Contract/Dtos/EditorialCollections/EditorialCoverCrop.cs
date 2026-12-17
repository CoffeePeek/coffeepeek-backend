namespace CoffeePeek.Contract.Dtos.EditorialCollections;

/// <summary>Crop in normalized source-image coordinates; the resulting rectangle must have a 3:2 aspect ratio.</summary>
public sealed record EditorialCoverCrop(double X, double Y, double Width, double Height);
