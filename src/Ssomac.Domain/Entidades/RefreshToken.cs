namespace Ssomac.Domain.Entidades;

public class RefreshToken
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UsuarioId { get; set; }
    public Guid FamiliaId { get; set; }            // una familia = una sesión de un dispositivo
    public string TokenHash { get; set; } = "";    // SHA-256 en hex; el token real nunca se guarda
    public DateTime CreadoUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiraUtc { get; set; }
    public DateTime? ReemplazadoUtc { get; set; }  // se rotó por uno nuevo
    public DateTime? RevocadoUtc { get; set; }     // logout, reutilización o desactivación
}