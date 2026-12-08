namespace Ssomac.Infrastructure.Storage;

public class AlmacenArchivos(string raiz)
{
    private readonly string _raiz = Path.GetFullPath(raiz);

    // Los nombres salen de Guids, no del cliente: no hay riesgo de path traversal
    public async Task<string> GuardarAsync(Guid registroId, Guid adjuntoId, string ext,
        byte[] datos, CancellationToken ct)
    {
        var relativa = Path.Combine(registroId.ToString("N"), adjuntoId.ToString("N") + ext);
        var completa = Path.Combine(_raiz, relativa);
        Directory.CreateDirectory(Path.GetDirectoryName(completa)!);
        await File.WriteAllBytesAsync(completa, datos, ct);
        return relativa;
    }

    public Stream? Abrir(string rutaRelativa)
    {
        var completa = Path.GetFullPath(Path.Combine(_raiz, rutaRelativa));
        if (!completa.StartsWith(_raiz + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || !File.Exists(completa)) return null;
        return new FileStream(completa, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
    }
}