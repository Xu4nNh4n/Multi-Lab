namespace RobloxMultiLab;

internal sealed class AccountException(string message, string code = "ACCOUNT_REJECTED") : Exception(message)
{
    public string Code { get; } = code;
}
