using Ssomac.Shared;

namespace Ssomac.Domain.Entidades;

public class Activo
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public TipoActivo Tipo { get; set; }
    public string Codigo { get; set; } = "";          // Nº de extintor, placa, etc. (el QR apunta a esto)
    public string Nombre { get; set; } = "";
    public string? Ubicacion { get; set; }
    public DateOnly? FechaVencimiento { get; set; }   // columna propia para alertas
    public string DatosJson { get; set; } = "{}";     // jsonb: serie, capacidad, tipo, fabricación...
    public bool EstaActivo { get; set; } = true;
    public DateTime ActualizadoUtc { get; set; } = DateTime.UtcNow;
}

