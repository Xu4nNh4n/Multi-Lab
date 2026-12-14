namespace RobloxMultiLab;

internal sealed record SavedGame(long PlaceId, string Name)
{
    public override string ToString() => $"{Name}  •  {PlaceId}";
}
