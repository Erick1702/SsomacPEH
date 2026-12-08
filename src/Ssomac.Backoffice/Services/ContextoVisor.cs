using System.Text.Json.Nodes;

namespace Ssomac.Backoffice.Services;

public class ContextoVisor
{
    public Guid RegistroId { get; set; }
    public JsonNode? Catalogos { get; set; }
    public Dictionary<Guid, string> Activos { get; set; } = [];
    public HashSet<Guid> Adjuntos { get; set; } = [];   // archivos que sí llegaron al servidor
}