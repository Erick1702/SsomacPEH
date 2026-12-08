namespace Ssomac.Shared.Admin;

public record UsuarioDto(Guid Id, string Usuario, string NombreCompleto, string? Email,
    bool Activo, bool Bloqueado, string[] Roles);
public record CrearUsuarioDto(string Usuario, string NombreCompleto, string? Email, string Password, string Rol);
public record ActualizarUsuarioDto(string NombreCompleto, string? Email, bool Activo, string Rol);
public record CambiarPasswordDto(string NuevaPassword);