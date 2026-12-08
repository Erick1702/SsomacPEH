namespace Ssomac.Shared.Contratos;

public record PlantillaVigenteDto(
    Guid VersionId, string Codigo, string Nombre,
    int Version, DateOnly FechaRevision, string DefinicionJson);

public record ActivoDto(
    Guid Id, TipoActivo Tipo, string Codigo, string Nombre,
    string? Ubicacion, DateOnly? FechaVencimiento,
    string DatosJson, bool EstaActivo, DateTime ActualizadoUtc);

public record ActivosSyncDto(DateTime ServidorUtc, List<ActivoDto> Activos);

public record RegistroActivoDto(
    Guid ActivoId, bool TieneAnomalias, char? Clasificacion, string? Descripcion);

public record RegistroDto(
    Guid VersionPlantillaId,
    string? Lugar,
    DateOnly FechaInspeccion,
    string RespuestasJson,
    DateTime FechaDispositivoUtc,
    double? Latitud,
    double? Longitud,
    List<RegistroActivoDto> Activos);

public record RegistroRespuestaDto(Guid Id, EstadoRegistro Estado, int Revision);

public record RegistroEstadoDto(
    Guid Id, EstadoRegistro Estado, int Revision,
    DecisionRevision? Decision, string? Comentario, string? Revisor, DateTime? FechaRevisionUtc,
    Guid VersionPlantillaId, string Formato, string? Lugar,
    DateOnly FechaInspeccion, DateTime FechaServidorUtc);

public record AdjuntoRemotoDto(Guid Id, TipoAdjunto Tipo, string CampoRef, string ContentType);

public record RegistroCompletoDto(
    Guid Id, Guid VersionPlantillaId, EstadoRegistro Estado, int Revision,
    string RespuestasJson, string? Comentario, string? Revisor,
    List<AdjuntoRemotoDto> Adjuntos);