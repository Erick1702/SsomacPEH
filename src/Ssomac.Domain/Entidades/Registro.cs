using Ssomac.Shared;
using System;
using System.Collections.Generic;
using System.Text;

namespace Ssomac.Domain.Entidades
{
    public class Registro
    {
        public Guid Id { get; set; }                       // lo genera el cliente (UUIDv7)
        public Guid VersionPlantillaId { get; set; }
        public Guid TecnicoId { get; set; }
        public EstadoRegistro Estado { get; set; } = EstadoRegistro.Enviado;

        // Columnas "promovidas" para filtrar sin abrir el JSON
        public string? Lugar { get; set; }
        public DateOnly FechaInspeccion { get; set; }

        public string RespuestasJson { get; set; } = "{}"; // jsonb
        public DateTime FechaDispositivoUtc { get; set; }
        public DateTime FechaServidorUtc { get; set; } = DateTime.UtcNow;
        public double? Latitud { get; set; }
        public double? Longitud { get; set; }
        public int Revision { get; set; } = 1;             // sube cada vez que se corrige tras una observación

        public List<RegistroActivo> Activos { get; set; } = [];
        public List<Adjunto> Adjuntos { get; set; } = [];
        public List<RevisionRegistro> Revisiones { get; set; } = [];
        public List<AccionCorrectiva> Acciones { get; set; } = [];
    }
}
