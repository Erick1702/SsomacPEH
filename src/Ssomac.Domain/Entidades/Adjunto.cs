using Ssomac.Shared;
using System;
using System.Collections.Generic;
using System.Text;

namespace Ssomac.Domain.Entidades
{
    public class Adjunto
    {
        public Guid Id { get; set; }                       // también generado en el cliente
        public Guid RegistroId { get; set; }
        public TipoAdjunto Tipo { get; set; }
        public string CampoRef { get; set; } = "";         // ej. extintores[2].fotos
        public string Ruta { get; set; } = "";             // en disco/blob, nunca en la BD
        public string ContentType { get; set; } = "";
        public long Tamano { get; set; }
        public string? HashSha256 { get; set; }
    }
}
