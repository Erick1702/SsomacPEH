using System;
using System.Collections.Generic;
using System.Text;

namespace Ssomac.Domain.Entidades
{
    public class VersionPlantilla
    {
        public Guid Id { get; set; } = Guid.CreateVersion7();
        public Guid PlantillaId { get; set; }
        public PlantillaFormulario Plantilla { get; set; } = null!;
        public int Version { get; set; }
        public string DefinicionJson { get; set; } = "{}"; // jsonb: la plantilla completa
        public DateOnly FechaRevision { get; set; }
        public bool Vigente { get; set; }                  // solo una vigente por plantilla
        public DateTime CreadoUtc { get; set; } = DateTime.UtcNow;
    }
}
