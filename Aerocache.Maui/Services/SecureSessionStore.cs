using System.Text.Json;
using Aerocache.Maui.Models;

namespace Aerocache.Maui.Services;

public interface ISessionStore
{
    Task SaveSessionAsync(UserProfileDto user, string? token);
    Task<(UserProfileDto? User, string? Token)> LoadSessionAsync();
    Task ClearSessionAsync();
}

/// <summary>
/// Persiste la sesión del cliente en almacenamiento cifrado del sistema operativo
/// (Android Keystore / Windows DPAPI vía SecureStorage.Default). Nunca guarda texto plano.
/// </summary>
public class SecureSessionStore : ISessionStore
{
    private const string UserKey = "aerocache_secure_user_v3";
    private const string TokenKey = "aerocache_secure_token_v3";

    private UserProfileDto? _memoryUser;
    private string? _memoryToken;

    public async Task SaveSessionAsync(UserProfileDto user, string? token)
    {
        _memoryUser = user;
        _memoryToken = token;

        try
        {
            var json = JsonSerializer.Serialize(user);
            await SecureStorage.Default.SetAsync(UserKey, json);
            if (!string.IsNullOrWhiteSpace(token))
            {
                await SecureStorage.Default.SetAsync(TokenKey, token);
            }
            else
            {
                SecureStorage.Default.Remove(TokenKey);
            }
        }
        catch
        {
            // En entornos Windows no empaquetados donde WinRT Credential Locker no está disponible,
            // se mantiene la sesión exclusivamente en memoria RAM (nunca en archivo de texto plano).
        }
    }

    public async Task<(UserProfileDto? User, string? Token)> LoadSessionAsync()
    {
        try
        {
            var json = await SecureStorage.Default.GetAsync(UserKey);
            var token = await SecureStorage.Default.GetAsync(TokenKey);
            if (!string.IsNullOrWhiteSpace(json))
            {
                var user = JsonSerializer.Deserialize<UserProfileDto>(json);
                if (user != null)
                {
                    _memoryUser = user;
                    _memoryToken = token;
                    return (user, token);
                }
            }
        }
        catch
        {
            // Fallback seguro en memoria
        }

        return (_memoryUser, _memoryToken);
    }

    public Task ClearSessionAsync()
    {
        _memoryUser = null;
        _memoryToken = null;

        try
        {
            SecureStorage.Default.Remove(UserKey);
            SecureStorage.Default.Remove(TokenKey);
        }
        catch
        {
        }

        return Task.CompletedTask;
    }
}
