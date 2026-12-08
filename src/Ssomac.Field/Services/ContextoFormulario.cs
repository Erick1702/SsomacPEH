using System.Text.Json.Nodes;
using Ssomac.Shared.Contratos;
using Ssomac.Shared.Formularios;

namespace Ssomac.Field.Services;

public class ContextoFormulario
{
    public JsonNode? Catalogos { get; set; }
    public List<ActivoDto> Activos { get; set; } = [];
    public List<ErrorValidacion> Errores { get; set; } = [];
    public bool SoloLectura { get; set; }
    public string Hoy { get; set; } = "";
    public string Usuario { get; set; } = "";
    public Func<Task> Cambio { get; set; } = () => Task.CompletedTask;
    public Guid RegistroId { get; set; }
}