using System.Globalization;
using MudBlazor;
using Ssomac.Shared;

namespace Ssomac.Backoffice.Services;

public static class Ui
{
    public static Color ColorEstado(EstadoRegistro e) => e switch
    {
        EstadoRegistro.Aprobado => Color.Success,
        EstadoRegistro.Observado => Color.Warning,
        EstadoRegistro.Rechazado => Color.Error,
        EstadoRegistro.Corregido => Color.Info,
        _ => Color.Default
    };

    public static string TextoEstado(EstadoRegistro e) => e switch
    {
        EstadoRegistro.EnRevision => "En revisión",
        _ => e.ToString()
    };

    public static Color ColorClasif(char c) => c switch
    {
        'A' => Color.Error,
        'B' => Color.Warning,
        _ => Color.Success
    };

    // Perú no tiene horario de verano: UTC-5 fijo es correcto.
    // Si algún día se usa en otro país, cambiar por TimeZoneInfo.
    public static string Fecha(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).AddHours(-5)
            .ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    // Perú no tiene horario de verano: UTC-5 fijo
    public static DateOnly HoyLima() => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5));
}