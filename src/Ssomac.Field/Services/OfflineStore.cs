using Microsoft.JSInterop;

namespace Ssomac.Field.Services;

public class KvEntry<T>
{
    public string Key { get; set; } = "";
    public T? Value { get; set; }
}

public interface IOfflineStore
{
    Task<T?> GetAsync<T>(string store, string key);
    Task<List<T>> GetAllAsync<T>(string store);
    Task<int> CountAsync(string store);
    Task PutAsync<T>(string store, T value);
    Task PutManyAsync<T>(string store, IEnumerable<T> values);
    Task RemoveManyAsync(string store, IEnumerable<string> keys);
    Task ReplaceAllAsync<T>(string store, IEnumerable<T> values);
    Task AplicarCambiosAsync<T>(string store, IEnumerable<T> puts, IEnumerable<string> deletes);
    Task<T?> GetKvAsync<T>(string key);
    Task SetKvAsync<T>(string key, T value);
    Task RemoveKvAsync(string key);
    Task<bool> PedirPersistenciaAsync();
}

public class OfflineStore(IJSRuntime js) : IOfflineStore
{
    private IJSObjectReference? _mod;

    private async ValueTask<IJSObjectReference> Mod() =>
        _mod ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/offline-db.js");

    public async Task<T?> GetAsync<T>(string store, string key) =>
        await (await Mod()).InvokeAsync<T?>("get", store, key);

    public async Task<List<T>> GetAllAsync<T>(string store) =>
        await (await Mod()).InvokeAsync<List<T>>("getAll", store) ?? [];

    public async Task<int> CountAsync(string store) =>
        await (await Mod()).InvokeAsync<int>("count", store);

    public async Task PutAsync<T>(string store, T value) =>
        await (await Mod()).InvokeVoidAsync("put", store, value);

    public async Task PutManyAsync<T>(string store, IEnumerable<T> values) =>
        await (await Mod()).InvokeVoidAsync("putMany", store, values);

    public async Task RemoveManyAsync(string store, IEnumerable<string> keys) =>
        await (await Mod()).InvokeVoidAsync("removeMany", store, keys);

    public async Task ReplaceAllAsync<T>(string store, IEnumerable<T> values) =>
        await (await Mod()).InvokeVoidAsync("replaceAll", store, values);

    public async Task AplicarCambiosAsync<T>(string store, IEnumerable<T> puts, IEnumerable<string> deletes) =>
        await (await Mod()).InvokeVoidAsync("aplicarCambios", store, puts, deletes);

    public async Task<T?> GetKvAsync<T>(string key)
    {
        var e = await GetAsync<KvEntry<T>>("kv", key);
        return e is null ? default : e.Value;
    }

    public Task SetKvAsync<T>(string key, T value) =>
        PutAsync("kv", new KvEntry<T> { Key = key, Value = value });

    public Task RemoveKvAsync(string key) => RemoveManyAsync("kv", [key]);

    public async Task<bool> PedirPersistenciaAsync() =>
        await (await Mod()).InvokeAsync<bool>("pedirPersistencia");
}