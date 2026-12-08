namespace Ssomac.Shared;

public enum EstadoRegistro { Borrador, Incompleto, Enviado, EnRevision, Observado, Corregido, Aprobado, Rechazado }
public enum DecisionRevision { Aprobar, Observar, Rechazar }
public enum TipoActivo { Extintor, Vehiculo, Herramienta, Epp }
public enum TipoAdjunto { Foto, Firma }
public enum EstadoAccion { Abierta, EnProceso, Cerrada, Vencida }