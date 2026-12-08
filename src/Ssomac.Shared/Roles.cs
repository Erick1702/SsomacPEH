namespace Ssomac.Shared;

public static class Roles
{
    public const string Tecnico = "Tecnico";
    public const string Supervisor = "Supervisor";
    public const string Ssomac = "Ssomac";
    public const string Admin = "Admin";

    public static readonly string[] Todos = [Tecnico, Supervisor, Ssomac, Admin];
}