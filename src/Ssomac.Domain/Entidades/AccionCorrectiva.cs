using Ssomac.Shared;
using System;
using System.Collections.Generic;
using System.Text;

namespace Ssomac.Domain.Entidades
{
    public class AccionCorrectiva
    {
        public Guid Id { get; set; } = Guid.CreateVersion7();
        public Guid RegistroId { get; set; }
        public Guid? ActivoId { get; set; }
        public char Clasificacion { get; set; }            // A, B, C
        public string Descripcion { get; set; } = "";
        public Guid? ResponsableId { get; set; }
        public string? ResponsableTexto { get; set; }
        public DateTime FechaLimiteUtc { get; set; }       // calculada según el plazo
        public DateTime? FechaCierreUtc { get; set; }
        public EstadoAccion Estado { get; set; } = EstadoAccion.Abierta;

        public DateTime InicioUtc { get; set; }        // desde cuándo corre el plazo (inspección original)
        public string? NotaCierre { get; set; }
        public Guid? CerradaPorId { get; set; }
    }
}
