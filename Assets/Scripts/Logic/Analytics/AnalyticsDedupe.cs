using System.Security.Cryptography;
using System.Text;

/// <summary>
/// Стабильные неперсональные ключи для локальной дедупликации.
/// В журналы и события сохраняется только SHA-256-хеш (16 байт, 32 hex),
/// исходный идентификатор остаётся во внутренней логике RuStore.
/// </summary>
public static class AnalyticsDedupe
{
    public static string StableKey(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "empty";

        using (SHA256 sha = SHA256.Create())
        {
            byte[] bytes = sha.ComputeHash(
                Encoding.UTF8.GetBytes(value));

            StringBuilder builder = new StringBuilder(32);

            for (int i = 0; i < 16 && i < bytes.Length; i++)
                builder.Append(bytes[i].ToString("x2"));

            return builder.ToString();
        }
    }
}
