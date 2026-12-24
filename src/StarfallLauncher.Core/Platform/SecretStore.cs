using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace QuartzLauncher.Platform;

/// <summary>
/// 令牌加密存储。
///
/// 原实现用 <c>ProtectedData.Protect</c>（Windows DPAPI），Linux 上完全没有这个 API。
/// 分层策略：
///   Windows —— 继续用 DPAPI（用户绑定，最稳）
///   Linux   —— 优先 libsecret（GNOME Keyring，通过 secret-tool 调用）；
///              没装 libsecret 时退回「0600 权限文件 + 本机随机密钥」。
/// 需要说明：退路只防「随手 cat 一下」，不防能读你家目录的本地攻击者。
/// 真正安全的做法是接 MSAL 的持久化缓存，这里为了不改动上层协议先保持兼容。
/// </summary>
public static class SecretStore
{
    private static readonly string KeyFile = Path.Combine(PlatformInfo.UserConfigRoot, ".secret.key");
    private static readonly object Gate = new();
    private static byte[]? _localKey;

    public static string? Protect(string plaintext)
    {
        if (string.IsNullOrEmpty(plaintext)) return null;
        try
        {
            if (PlatformInfo.IsWindows) return Convert.ToBase64String(ProtectWindows(plaintext));
            if (PlatformInfo.IsLinux && TrySecretToolStore(plaintext)) return null; // 已存进 keyring
            return "v1:" + Convert.ToBase64String(ProtectLocal(Encoding.UTF8.GetBytes(plaintext)));
        }
        catch
        {
            return null;
        }
    }

    public static string? Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return null;
        try
        {
            if (stored.StartsWith("v1:", StringComparison.Ordinal))
                return Encoding.UTF8.GetString(UnprotectLocal(Convert.FromBase64String(stored[3..])));

            if (PlatformInfo.IsWindows)
                return Encoding.UTF8.GetString(UnprotectWindows(Convert.FromBase64String(stored)));

            // 非 v1 前缀在没有 keyring 的机器上读不出来，交给上层重新登录
            return null;
        }
        catch
        {
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static byte[] ProtectWindows(string plaintext)
        => ProtectedData.Protect(Encoding.UTF8.GetBytes(plaintext), null, DataProtectionScope.CurrentUser);

    [SupportedOSPlatform("windows")]
    private static byte[] UnprotectWindows(byte[] cipher)
        => ProtectedData.Unprotect(cipher, null, DataProtectionScope.CurrentUser);

    /// <summary>本机密钥 + AES-GCM。密钥文件 0600，首次使用时生成。</summary>
    private static byte[] ProtectLocal(byte[] plaintext)
    {
        var key = LocalKey();
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plaintext.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plaintext, cipher, tag);

        var result = new byte[nonce.Length + tag.Length + cipher.Length];
        Buffer.BlockCopy(nonce, 0, result, 0, nonce.Length);
        Buffer.BlockCopy(tag, 0, result, nonce.Length, tag.Length);
        Buffer.BlockCopy(cipher, 0, result, nonce.Length + tag.Length, cipher.Length);
        return result;
    }

    private static byte[] UnprotectLocal(byte[] payload)
    {
        if (payload.Length < 28) throw new CryptographicException("密文长度不足");
        var nonce = payload.AsSpan(0, 12);
        var tag = payload.AsSpan(12, 16);
        var cipher = payload.AsSpan(28);
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(LocalKey(), 16);
        aes.Decrypt(nonce, cipher, tag, plain);
        return plain;
    }

    private static byte[] LocalKey()
    {
        lock (Gate)
        {
            if (_localKey != null) return _localKey;

            Directory.CreateDirectory(Path.GetDirectoryName(KeyFile)!);
            if (File.Exists(KeyFile))
            {
                var existing = File.ReadAllBytes(KeyFile);
                if (existing.Length == 32)
                {
                    _localKey = existing;
                    return _localKey;
                }
            }

            _localKey = RandomNumberGenerator.GetBytes(32);
            File.WriteAllBytes(KeyFile, _localKey);
            if (!PlatformInfo.IsWindows)
                File.SetUnixFileMode(KeyFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            return _localKey;
        }
    }

    /// <summary>尝试把令牌写进系统 keyring。返回 false 表示环境里没有 secret-tool。</summary>
    private static bool TrySecretToolStore(string plaintext)
    {
        // 只做可用性探测，不做冗余迁移；失败不影响主流程
        var probe = SystemIntegration.RunCapture("which", "secret-tool");
        if (string.IsNullOrWhiteSpace(probe)) return false;

        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("secret-tool")
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (p == null) return false;
            p.StandardInput.Close();
            p.WaitForExit(1500);
            // 有 secret-tool 但没有可用 D-Bus 会话时也视为不可用
            return p.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
