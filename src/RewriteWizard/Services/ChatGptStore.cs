using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using RewriteWizard.Core;
using RewriteWizard.Core.OpenAi;

namespace RewriteWizard.Services;

/// <summary>
/// Keeps the ChatGPT sign-in in a file that only this Windows account can read. Windows Credential Manager, where the
/// API keys are, has no room for something this long.
/// </summary>
internal sealed class ChatGptStore(string folder) : IChatGptStore
{
    private readonly string _path = Path.Combine(folder, "chatgpt.dat");

    public ChatGptAccount? Load()
    {
        try
        {
            return File.Exists(_path)
                ? JsonSerializer.Deserialize<ChatGptAccount>(ProtectedData.Unprotect(File.ReadAllBytes(_path), null, DataProtectionScope.CurrentUser)) : null;
        }
        // Copied from another PC or damaged. Signing in again replaces it.
        catch (Exception e) when (e is CryptographicException or JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    public void Save(ChatGptAccount account)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var temp = _path + ".tmp";
            File.WriteAllBytes(temp, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(account), null, DataProtectionScope.CurrentUser));
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException)
        {
            throw new AiException(Tr("The ChatGPT sign-in could not be saved on this PC: {0}", e.Message), e);
        }
    }

    public void Delete()
    {
        try { File.Delete(_path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
