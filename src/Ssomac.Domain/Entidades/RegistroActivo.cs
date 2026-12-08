using System;
using System.Collections.Generic;
using System.Text;

namespace Ssomac.Domain.Entidades
{
    // Qué extintores abarcó cada inspección (permite "última inspección por extintor")
    public class RegistroActivo
    {
        public Guid RegistroId { get; set; }
        public Guid ActivoId { get; set; }
        public bool TieneAnomalias { get; set; }
        public char? Clasificacion { get; set; }           // peor clasificación: 'A', 'B' o 'C'
    }
}
