namespace RobloxMultiLab;

internal sealed record NativeAccount(Guid Id, string Label, string Username, string PasswordCipher)
{
    public override string ToString() => Label + " · @" + Username;
}
