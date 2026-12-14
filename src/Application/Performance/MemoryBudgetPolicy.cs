namespace RobloxMultiLab;

internal static class MemoryBudgetPolicy
{
    internal static void Validate(int mib)
    { if (mib != 0 && (mib is < 64 or > 4096)) throw new ArgumentOutOfRangeException(nameof(mib), "Mức RAM phải từ 64–4096 MB; 0 là bỏ giới hạn."); }
}
