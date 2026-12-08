namespace Ssomac.Backoffice.Services;

public class FiltroBandejaState
{
    public GrupoEstado Grupo { get; set; } = GrupoEstado.PorRevisar;
    public DateTime? Desde { get; set; }
    public DateTime? Hasta { get; set; }
    public string? Texto { get; set; }
    public int Pagina { get; set; } = 1;
}