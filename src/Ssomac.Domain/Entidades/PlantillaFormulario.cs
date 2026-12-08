using System;
using System.Collections.Generic;
using System.Text;

namespace Ssomac.Domain.Entidades
{
    public class PlantillaFormulario
    {
        public Guid Id { get; set; } = Guid.CreateVersion7();
        public string Codigo { get; set; } = "";          // PEH-FO-032-SIG
        public string Nombre { get; set; } = "";
        public List<VersionPlantilla> Versiones { get; set; } = [];
        
    }
}
