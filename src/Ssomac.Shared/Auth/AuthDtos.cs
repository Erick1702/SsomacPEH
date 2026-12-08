namespace Ssomac.Shared.Auth;

public record LoginRequest(string Usuario, string Password);

public record LoginResponse(
    string Token, DateTime ExpiraUtc,
    string RefreshToken, DateTime RefreshExpiraUtc,
    Guid UsuarioId, string NombreCompleto, string[] Roles);

public record RefreshRequest(string RefreshToken);