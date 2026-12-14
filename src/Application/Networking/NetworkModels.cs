namespace RobloxMultiLab;

internal sealed record NetworkTarget(string Name, Uri Address);
internal sealed record NetworkCheck(string Name, string Host, string Dns, string Https, string Detail, bool Responded);
