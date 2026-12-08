using System.Globalization;
using System.Security.Claims;
using System.Text;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Ssomac.Domain.Entidades;
using Ssomac.Infrastructure.Persistence;
using Ssomac.Shared;

namespace Ssomac.Backoffice.Services;

public enum EstadoFila { Nuevo, Actualiza, Reactiva, SinCambios, Error }

public record FilaImport(int Fila, string Codigo, string? Ubicacion, DatosExtintor Datos,
    DateOnly? Vencimiento, EstadoFila Estado, string? Mensaje);

public record LecturaImport(List<FilaImport> Filas, string? Error);

public class ImportadorActivos(IDbContextFactory<AppDbContext> factory)
{
    private const TipoActivo TipoExt = TipoActivo.Extintor;
    public const int MaxFilas = 2000;

    private static readonly string[] Columnas =
        ["Código", "Ubicación", "N° de serie", "Capacidad de carga", "Tipo (agente)",
         "Fecha de vencimiento", "Fecha de fabricación"];

    // Nombres de encabezado aceptados (normalizados: sin tildes, símbolos ni espacios)
    private static readonly Dictionary<string, string[]> Alias = new()
    {
        ["codigo"] = ["codigo", "nodeextintor", "ndeextintor", "numerodeextintor", "numeroextintor",
                      "nroextintor", "nextintor", "extintor"],
        ["ubicacion"] = ["ubicacion"],
        ["serie"] = ["serie", "nserie", "noserie", "numerodeserie", "nroserie", "nodeserie", "ndeserie"],
        ["capacidad"] = ["capacidad", "capacidaddecarga"],
        ["agente"] = ["tipo", "agente", "tipodeagente", "tipoagente"],
        ["vencimiento"] = ["fechadevencimiento", "fechavencimiento", "vencimiento", "vence"],
        ["fabricacion"] = ["fechadefabricacion", "fechafabricacion", "fabricacion"]
    };

    // ---------- Plantilla ----------

    public static byte[] Plantilla()
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Extintores");
        for (var i = 0; i < Columnas.Length; i++)
        {
            var c = ws.Cell(1, i + 1);
            c.Value = Columnas[i];
            c.Style.Font.Bold = true;
            c.Style.Fill.BackgroundColor = XLColor.LightBlue;
        }
        ws.Column(6).Style.DateFormat.Format = "dd/mm/yyyy";
        ws.Column(7).Style.DateFormat.Format = "dd/mm/yyyy";
        ws.Columns().AdjustToContents();
        ws.SheetView.FreezeRows(1);

        var ins = wb.AddWorksheet("Instrucciones");
        string[] lineas =
        [
            "Una fila por extintor. Solo el código es obligatorio.",
            "El código es el texto del QR y no se puede cambiar después de creado el extintor.",
            "Si el código ya existe, se actualizan los datos que vengan llenos. Una celda vacía NO borra el dato.",
            "Los extintores que no aparecen en el archivo no se desactivan.",
            "Las fechas pueden ser fechas de Excel o texto dd/mm/aaaa.",
            "Sin fecha de vencimiento no hay alertas para ese extintor."
        ];
        for (var i = 0; i < lineas.Length; i++) ins.Cell(i + 1, 1).Value = lineas[i];
        ins.Column(1).Width = 110;

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    // ---------- Lectura y vista previa ----------

    public async Task<LecturaImport> LeerAsync(Stream archivo, CancellationToken ct = default)
    {
        var lectura = await Task.Run(() => Parsear(archivo), ct);
        if (lectura.Error is not null) return lectura;
        return new LecturaImport(await ClasificarAsync(lectura.Filas, ct), null);
    }

    private static LecturaImport Parsear(Stream s)
    {
        try
        {
            using var wb = new XLWorkbook(s);
            var ws = wb.Worksheets.FirstOrDefault(w => Norm(w.Name) == "extintores") ?? wb.Worksheet(1);
            var ultima = ws.LastRowUsed()?.RowNumber() ?? 0;
            if (ultima == 0) return new([], "La hoja está vacía.");

            // La cabecera puede no estar en la fila 1 (títulos arriba): se busca en las primeras 10
            var filaCab = 0;
            var cols = new Dictionary<string, int>();
            for (var r = 1; r <= Math.Min(10, ultima) && filaCab == 0; r++)
            {
                var mapa = new Dictionary<string, int>();
                foreach (var c in ws.Row(r).CellsUsed())
                {
                    var n = Norm(c.GetFormattedString());
                    foreach (var (clave, nombres) in Alias)
                        if (!mapa.ContainsKey(clave) && nombres.Contains(n))
                            mapa[clave] = c.Address.ColumnNumber;
                }
                if (mapa.ContainsKey("codigo")) { filaCab = r; cols = mapa; }
            }
            if (filaCab == 0)
                return new([], "No se encontró la columna del código del extintor. Columnas esperadas: "
                               + string.Join(", ", Columnas) + ".");
            if (ultima - filaCab > MaxFilas)
                return new([], $"El archivo tiene más de {MaxFilas} filas. Divídelo en partes.");

            var filas = new List<FilaImport>();
            var vistos = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            for (var r = filaCab + 1; r <= ultima; r++)
            {
                string? T(string k) => cols.TryGetValue(k, out var c) ? Limpiar(ws.Cell(r, c).GetFormattedString()) : null;

                var codigo = T("codigo");
                var ubic = T("ubicacion");
                var serie = T("serie");
                var cap = T("capacidad");
                var agente = T("agente");
                var (venc, errV) = LeerFecha(ws, cols, "vencimiento", r);
                var (fab, errF) = LeerFecha(ws, cols, "fabricacion", r);

                if (codigo is null && ubic is null && serie is null && cap is null && agente is null
                    && venc is null && fab is null && !errV && !errF) continue;   // fila vacía

                var errores = new List<string>();
                if (codigo is null) errores.Add("Falta el código.");
                else
                {
                    if (codigo.Length > 50) errores.Add("El código pasa de 50 caracteres.");
                    if (vistos.TryGetValue(codigo, out var primera))
                        errores.Add($"Código repetido (ya aparece en la fila {primera}).");
                    else vistos[codigo] = r;
                }
                if (errV) errores.Add("Fecha de vencimiento no válida.");
                if (errF) errores.Add("Fecha de fabricación no válida.");
                if (ubic?.Length > 200) errores.Add("Ubicación demasiado larga.");
                if (new[] { serie, cap, agente }.Any(x => x?.Length > 100)) errores.Add("Serie, capacidad o tipo pasan de 100 caracteres.");

                filas.Add(new FilaImport(r, codigo ?? "", ubic, new DatosExtintor(serie, cap, agente, fab), venc,
                    errores.Count > 0 ? EstadoFila.Error : EstadoFila.SinCambios,
                    errores.Count > 0 ? string.Join(" ", errores) : null));
            }

            return filas.Count == 0 ? new([], "No se encontraron filas con datos debajo de la cabecera.") : new(filas, null);
        }
        catch (Exception)
        {
            return new([], "No se pudo leer el archivo. Verifica que sea un .xlsx válido y sin contraseña.");
        }
    }

    private async Task<List<FilaImport>> ClasificarAsync(List<FilaImport> filas, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var existentes = (await db.Activos.AsNoTracking().Where(a => a.Tipo == TipoExt).ToListAsync(ct))
            .GroupBy(a => a.Codigo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var resultado = new List<FilaImport>();
        foreach (var f in filas)
        {
            if (f.Estado == EstadoFila.Error) { resultado.Add(f); continue; }

            if (existentes.TryGetValue(f.Codigo, out var a))
            {
                var (_, _, _, cambios) = Calcular(a, f);
                if (!a.EstaActivo)
                    resultado.Add(f with { Estado = EstadoFila.Reactiva, Mensaje = "Estaba desactivado: se reactiva." });
                else if (cambios.Count > 0)
                    resultado.Add(f with { Estado = EstadoFila.Actualiza, Mensaje = "Cambia: " + string.Join(", ", cambios) });
                else
                    resultado.Add(f with { Estado = EstadoFila.SinCambios, Mensaje = null });
            }
            else
            {
                var avisos = new List<string>();
                if (f.Vencimiento is null) avisos.Add("Sin fecha de vencimiento: no tendrá alertas.");
                if (f.Ubicacion is null) avisos.Add("Sin ubicación.");
                resultado.Add(f with { Estado = EstadoFila.Nuevo, Mensaje = avisos.Count > 0 ? string.Join(" ", avisos) : null });
            }
        }
        return resultado;
    }

    // ---------- Aplicar ----------

    public async Task<(bool Ok, string? Error, int Nuevos, int Actualizados)> AplicarAsync(
        List<FilaImport> filas, ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (!(user.IsInRole(Roles.Ssomac) || user.IsInRole(Roles.Admin)))
            return (false, "No tienes permiso para importar.", 0, 0);

        var uid = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        await using var db = await factory.CreateDbContextAsync(ct);
        if (!await db.Users.AnyAsync(u => u.Id == uid && u.Activo, ct))
            return (false, "Tu usuario está desactivado.", 0, 0);

        var validas = filas.Where(f => f.Estado != EstadoFila.Error).ToList();
        var codigos = validas.Select(f => f.Codigo.ToLower()).ToList();

        // Se vuelve a consultar la base: pudo cambiar desde la vista previa
        var existentes = (await db.Activos.Where(a => a.Tipo == TipoExt && codigos.Contains(a.Codigo.ToLower()))
                .ToListAsync(ct))
            .GroupBy(a => a.Codigo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        int nuevos = 0, actualizados = 0;
        foreach (var f in validas)
        {
            if (existentes.TryGetValue(f.Codigo, out var a))
            {
                var (ubic, venc, datos, cambios) = Calcular(a, f);
                var reactiva = !a.EstaActivo;
                if (cambios.Count == 0 && !reactiva) continue;

                a.Ubicacion = ubic;
                a.FechaVencimiento = venc;
                a.DatosJson = DatosActivo.Escribir(a.DatosJson, datos);
                a.EstaActivo = true;
                actualizados++;
            }
            else
            {
                db.Activos.Add(ActivosService.Nuevo(f.Codigo, f.Ubicacion, f.Datos, f.Vencimiento));
                nuevos++;
            }
        }

        try { await db.SaveChangesAsync(ct); }   // una sola transacción: todo o nada
        catch (DbUpdateException)
        {
            return (false, "No se pudo importar: otro usuario creó alguno de los códigos mientras tanto. Vuelve a cargar el archivo.", 0, 0);
        }
        return (true, null, nuevos, actualizados);
    }

    // Lo que valdría el extintor tras la importación (las celdas vacías conservan el dato actual)
    private static (string? Ubic, DateOnly? Venc, DatosExtintor Datos, List<string> Cambios) Calcular(Activo a, FilaImport f)
    {
        var act = DatosActivo.Leer(a.DatosJson);
        var ubic = f.Ubicacion ?? a.Ubicacion;
        var venc = f.Vencimiento ?? a.FechaVencimiento;
        var d = new DatosExtintor(f.Datos.Serie ?? act.Serie, f.Datos.Capacidad ?? act.Capacidad,
            f.Datos.Agente ?? act.Agente, f.Datos.Fabricacion ?? act.Fabricacion);

        var cambios = new List<string>();
        if (ubic != a.Ubicacion) cambios.Add("ubicación");
        if (venc != a.FechaVencimiento) cambios.Add("vencimiento");
        if (d.Serie != act.Serie) cambios.Add("serie");
        if (d.Capacidad != act.Capacidad) cambios.Add("capacidad");
        if (d.Agente != act.Agente) cambios.Add("tipo");
        if (d.Fabricacion != act.Fabricacion) cambios.Add("fabricación");
        return (ubic, venc, d, cambios);
    }

    // ---------- Utilidades ----------

    private static string? Limpiar(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // Sin tildes, sin símbolos (º, °, *, espacios) y en minúscula
    private static string Norm(string s)
    {
        var d = s.Normalize(NormalizationForm.FormKD);
        var sb = new StringBuilder();
        foreach (var c in d)
            if (char.IsLetterOrDigit(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    private static (DateOnly? Valor, bool Error) LeerFecha(IXLWorksheet ws, Dictionary<string, int> cols, string clave, int fila)
    {
        if (!cols.TryGetValue(clave, out var col)) return (null, false);
        var c = ws.Cell(fila, col);
        if (c.IsEmpty()) return (null, false);

        if (c.DataType == XLDataType.DateTime && c.TryGetValue(out DateTime dt))
            return (DateOnly.FromDateTime(dt), false);

        if (c.DataType == XLDataType.Number && c.TryGetValue(out double serial) && serial is > 20000 and < 80000)
            return (DateOnly.FromDateTime(DateTime.FromOADate(serial)), false);

        var texto = c.GetFormattedString().Trim();
        if (texto.Length == 0) return (null, false);

        string[] formatos = ["dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "dd-MM-yyyy", "d-M-yyyy"];
        return DateOnly.TryParseExact(texto, formatos, CultureInfo.InvariantCulture, DateTimeStyles.None, out var f)
            ? (f, false) : (null, true);
    }
}