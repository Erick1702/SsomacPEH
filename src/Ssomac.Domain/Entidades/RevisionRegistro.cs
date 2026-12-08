using Ssomac.Shared;
using System;
using System.Collections.Generic;
using System.Text;

namespace Ssomac.Domain.Entidades
{
    public class RevisionRegistro
    {
        public Guid Id { get; set; } = Guid.CreateVersion7();
        public Guid RegistroId { get; set; }
        public Guid RevisorId { get; set; }
        public DecisionRevision Decision { get; set; }
        public string? Comentario { get; set; }
        public int NumeroRevision { get; set; }
        public DateTime FechaUtc { get; set; } = DateTime.UtcNow;
    }
}
