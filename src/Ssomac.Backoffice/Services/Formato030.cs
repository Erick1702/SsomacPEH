using System.Globalization;
using System.Text.Json.Nodes;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Ssomac.Shared;
using Ssomac.Shared.Formularios;

namespace Ssomac.Backoffice.Services;

public record FilaMes(DateOnly Fecha, string Lugar, string Nombre, char Estado, byte[]? Firma, bool EsActual);

public static class Formato030
{
    private const string Verde = "#A9D08E", Azul = "#00B0F0", Gris = "#D9D9D9",
                         RojoClaro = "#FFCDD2", Resaltado = "#FFF2CC";

    private static readonly string[] Meses =
        ["ENERO", "FEBRERO", "MARZO", "ABRIL", "MAYO", "JUNIO", "JULIO", "AGOSTO",
         "SEPTIEMBRE", "OCTUBRE", "NOVIEMBRE", "DICIEMBRE"];

    public static byte[] Generar(DatosPdf p)
    {
        var d = p.D;
        var r = d.Respuestas;
        var campos = MotorFormulario.CamposDeSecciones(d.Plantilla).ToList();
        JsonNode? Campo(string id) => campos.FirstOrDefault(c => c.Str("id") == id);

        var inventario = Campo("elementos");
        var botiquin = Campo("botiquin");
        var placa = Guid.TryParse(r.Str("placa"), out var pid) && d.Activos.TryGetValue(pid, out var pt) ? pt : "—";
        var mes = $"{Meses[d.FechaInspeccion.Month - 1]} {d.FechaInspeccion.Year}";
        var fotos = IdsFotos(r);
        var aprobacion = d.Estado == EstadoRegistro.Aprobado ? d.Historial.LastOrDefault() : null;
        var revision = DateOnly.TryParseExact(d.Plantilla.Str("fechaRevision"), "yyyy-MM-dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var fr) ? fr.ToString("dd/MM/yyyy") : "—";

        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(18);
            page.DefaultTextStyle(x => x.FontSize(7));

            page.Header().Element(c => Cabecera(c, p, revision));

            page.Content().PaddingTop(3).Column(col =>
            {
                col.Spacing(3);

                col.Item().Row(f =>
                {
                    Dato(f, "PLACA:", placa, 3);
                    Dato(f, "MES DE INSPECCIÓN:", mes, 3);
                });

                col.Item().Element(c => Elementos(c, inventario, r));
                col.Item().Element(c => CajasBotiquin(c, botiquin, r));
                col.Item().Element(c => TablaMes(c, p.Mes ?? []));
                col.Item().Element(c => Observaciones(c, r.Str("observaciones")));
                col.Item().Element(c => Leyenda(c, d, aprobacion));

                if (fotos.Count > 0)
                {
                    col.Item().PageBreak();
                    col.Item().Element(c => Anexo(c, fotos, p));
                }
            });

            page.Footer().PaddingTop(3).Row(f =>
            {
                f.RelativeItem().DefaultTextStyle(x => x.FontSize(6.5f))
                    .Text($"Generado el {Ui.Fecha(DateTime.UtcNow)} · Registro {d.Id.ToString()[..8]} · Revisión {d.Revision}");
                f.RelativeItem().AlignRight().DefaultTextStyle(x => x.FontSize(6.5f)).Text(t =>
                {
                    t.Span("Página "); t.CurrentPageNumber(); t.Span(" de "); t.TotalPages();
                });
            });
        }))
            .WithMetadata(new DocumentMetadata { Title = $"{d.Codigo} · {placa} · {mes}", Author = "SSOMAC" })
            .WithSettings(new DocumentSettings
            {
                ImageCompressionQuality = ImageCompressionQuality.Medium,
                ImageRasterDpi = 144
            })
            .GeneratePdf();
    }

    // ---------- Bloques ----------

    private static void Cabecera(IContainer c, DatosPdf p, string revision)
    {
        var d = p.D;
        c.Border(0.7f).Row(r =>
        {
            r.ConstantItem(110).BorderRight(0.7f).Padding(4).AlignMiddle().Element(x =>
            {
                if (p.Logo is not null) x.Image(p.Logo).FitArea();
                else x.Text("Peruana de Energía e Hidrocarburos S.A.C").Bold().FontSize(7);
            });
            r.RelativeItem().AlignMiddle().AlignCenter()
                .Text((d.Plantilla.Str("titulo") ?? d.Formato).ToUpperInvariant()).Bold().FontSize(12);
            r.ConstantItem(130).BorderLeft(0.7f).Padding(4).AlignMiddle().Column(k =>
            {
                k.Item().Text($"Código: {d.Codigo}").FontSize(6.5f);
                k.Item().Text($"Versión: {d.VersionPlantilla:00}").FontSize(6.5f);
                k.Item().Text($"Ult. Rev: {revision}").FontSize(6.5f);
            });
        });
    }

    private static void Dato(RowDescriptor f, string etiqueta, string valor, float peso) =>
        f.RelativeItem(peso).Border(0.5f).BorderColor(Colors.Grey.Darken2).Padding(2).Text(t =>
        {
            t.Span(etiqueta + " ").Bold();
            t.Span(valor);
        });

    private static void Elementos(IContainer c, JsonNode? inv, JsonObject r)
    {
        if (inv is null) return;
        var items = inv.Arr("items").OfType<JsonNode>().ToList();
        var resp = r["elementos"] as JsonObject;
        var fecha = r.Str("fecha");

        c.Table(t =>
        {
            t.ColumnsDefinition(cd =>
            {
                cd.RelativeColumn(4);      // elemento
                cd.RelativeColumn(1.3f);   // presentación
                cd.ConstantColumn(34);     // cantidad
                cd.RelativeColumn(1.4f);   // fecha de vencimiento
                cd.ConstantColumn(20);     // SI
                cd.ConstantColumn(20);     // NO
                cd.ConstantColumn(22);     // N/A
                cd.ConstantColumn(34);     // bueno
                cd.ConstantColumn(54);     // deteriorado
            });

            t.Header(h =>
            {
                void H(string s, uint filas = 1, uint cols = 1) =>
                    h.Cell().RowSpan(filas).ColumnSpan(cols).Element(x => Cel(x, Verde))
                        .AlignCenter().AlignMiddle().Text(s).Bold().FontSize(6.5f);

                H("ELEMENTO", 2); H("PRESENTACIÓN", 2); H("CANTIDAD", 2); H("FECHA DE VENCIMIENTO", 2);
                H("VENCIDO", 1, 3); H("ESTADO DEL ELEMENTO", 1, 2);
                H("SI"); H("NO"); H("N/A"); H("BUENO"); H("DETERIORADO");
            });

            foreach (var g in items.GroupBy(i => i.Str("grupo") ?? ""))
            {
                if (g.Key.Length > 0)
                    t.Cell().ColumnSpan(9).Element(x => Cel(x, Azul)).AlignCenter().Text(g.Key.ToUpperInvariant()).Bold();

                foreach (var it in g)
                {
                    var e = resp?[it.Str("id")!] as JsonObject;
                    var venc = MotorFormulario.Vencido(e, fecha, MotorFormulario.ConVencimiento(it));
                    var estado = e?.Str("estado");
                    var malo = estado == "DETERIORADO" || venc == "SI";

                    t.Cell().Element(x => Cel(x, malo ? RojoClaro : null)).Text(it.Str("texto") ?? "");
                    t.Cell().Element(x => Cel(x, malo ? RojoClaro : null)).AlignCenter().Text(it.Str("presentacion") ?? "");
                    t.Cell().Element(x => Cel(x, malo ? RojoClaro : null)).AlignCenter().Text(it["cantidad"]?.ToString() ?? "");
                    t.Cell().Element(x => Cel(x, malo ? RojoClaro : null)).AlignCenter().Text(FechaIso(e?.Str("vence")));
                    Marca(t, venc == "SI");
                    Marca(t, venc == "NO");
                    Marca(t, venc == "NA");
                    Marca(t, estado == "BUENO");
                    Marca(t, estado == "DETERIORADO");
                }
            }
        });
    }

    private static void Marca(TableDescriptor t, bool marcado) =>
        t.Cell().Element(x => Cel(x)).AlignCenter().AlignMiddle().Text(marcado ? "X" : "").Bold();

    private static void CajasBotiquin(IContainer c, JsonNode? campo, JsonObject r)
    {
        if (campo is null) return;
        var resp = r["botiquin"] as JsonObject;

        c.Column(k =>
        {
            k.Item().Background(Azul).Border(0.5f).Padding(2).AlignCenter().Text("BOTIQUÍN").Bold();
            k.Item().Row(f =>
            {
                foreach (var it in campo.Arr("items").OfType<JsonNode>())
                {
                    var v = resp?.Str(it.Str("id")!);
                    f.RelativeItem().Border(0.5f).BorderColor(Colors.Grey.Darken2).Row(x =>
                    {
                        x.RelativeItem().Padding(2).AlignCenter().AlignMiddle()
                            .Text((it.Str("texto") ?? "").ToUpperInvariant()).FontSize(6);
                        x.ConstantItem(26).Background(v == "NO" ? RojoClaro : Colors.White)
                            .BorderLeft(0.5f).AlignCenter().AlignMiddle().Text(v ?? "").Bold();
                    });
                }
            });
        });
    }

    private static void TablaMes(IContainer c, List<FilaMes> filas) =>
        c.Table(t =>
        {
            t.ColumnsDefinition(cd =>
            {
                cd.RelativeColumn(3);      // lugar
                cd.RelativeColumn(1.6f);   // fecha
                cd.RelativeColumn(3.5f);   // nombres
                cd.ConstantColumn(17);     // B
                cd.ConstantColumn(17);     // R
                cd.ConstantColumn(17);     // C
                cd.RelativeColumn(2);      // firma
            });

            t.Header(h =>
            {
                void H(string s, uint cols = 1) =>
                    h.Cell().ColumnSpan(cols).Element(x => Cel(x, Azul)).AlignCenter().AlignMiddle().Text(s).Bold().FontSize(6.5f);
                H("LUGAR DE INSPECCIÓN"); H("FECHA DE INSPECCIÓN"); H("NOMBRES Y APELLIDOS");
                H("ESTADO", 3); H("FIRMA DEL TRABAJADOR");
            });

            if (filas.Count == 0)
                t.Cell().ColumnSpan(7).Element(x => Cel(x)).Text("Sin inspecciones registradas en el mes.");

            foreach (var f in filas)
            {
                var fondo = f.EsActual ? Resaltado : null;
                t.Cell().Element(x => Cel(x, fondo)).Text(f.Lugar);
                t.Cell().Element(x => Cel(x, fondo)).AlignCenter().Text(f.Fecha.ToString("dd/MM/yyyy"));
                t.Cell().Element(x => Cel(x, fondo)).Text(f.Nombre);
                foreach (var letra in "BRC")
                    t.Cell().Element(x => Cel(x, f.Estado == letra ? ColorEstado(letra) : fondo))
                        .AlignCenter().AlignMiddle().Text(letra.ToString()).Bold();
                t.Cell().Element(x => Cel(x, fondo)).Height(24).AlignCenter().AlignMiddle().Element(x =>
                {
                    if (f.Firma is not null) x.Image(f.Firma).FitArea();
                });
            }
        });

    private static void Observaciones(IContainer c, string? texto) =>
        c.Border(0.5f).BorderColor(Colors.Grey.Darken2).Padding(3).MinHeight(36).Column(k =>
        {
            k.Item().Text("OBSERVACIONES:").Bold();
            k.Item().Text(string.IsNullOrWhiteSpace(texto) ? "—" : texto);
        });

    private static void Leyenda(IContainer c, DetalleRegistro d, RevisionVista? aprobacion) =>
        c.ShowEntire().Row(f =>
        {
            f.RelativeItem(1.15f).Column(k =>
            {
                k.Item().Background(Gris).Border(0.5f).Padding(2).AlignCenter().Text("LEYENDA").Bold();
                Fila(k, "BUENO", 'B', "Todos los implementos del botiquín están en correcto estado y sin ninguna observación.");
                Fila(k, "REGULAR", 'R', "Los implementos del botiquín tienen 01 o 02 como máximo en estado regular, la cual debe ser corregida lo antes posible.");
                Fila(k, "CRÍTICO", 'C', "El botiquín presenta 03 a más implementos en mal estado, la cual debe ser corregida lo antes posible.");
            });
            f.ConstantItem(6);
            f.RelativeItem().Column(k =>
            {
                k.Item().Background(Gris).Border(0.5f).Padding(2).AlignCenter()
                    .Text("RESPONSABLE DE LA INSPECCIÓN").Bold();
                k.Item().Border(0.5f).Height(48).AlignCenter().AlignMiddle().Text(aprobacion is null
                        ? "Pendiente de aprobación"
                        : $"Aprobado por {aprobacion.Revisor}\n{Ui.Fecha(aprobacion.FechaUtc)}")
                    .FontColor(aprobacion is null ? Colors.Grey.Medium : Colors.Black);
                k.Item().PaddingTop(2).Text("*NOTA: EL FORMATO PUEDE USARSE DURANTE TODO EL MES PARA LAS DIFERENTES INSPECCIONES*")
                    .FontSize(5.5f).Bold();
            });
        });

    private static void Fila(ColumnDescriptor k, string nombre, char letra, string texto) =>
        k.Item().Row(r =>
        {
            r.ConstantItem(46).Border(0.5f).Padding(2).AlignCenter().AlignMiddle().Text(nombre).Bold().FontSize(6.5f);
            r.ConstantItem(16).Background(ColorEstado(letra)).Border(0.5f).AlignCenter().AlignMiddle()
                .Text(letra.ToString()).Bold();
            r.RelativeItem().Border(0.5f).Padding(2).Text(texto).FontSize(5.5f);
        });

    private static void Anexo(IContainer c, List<Guid> fotos, DatosPdf p) =>
        c.Column(k =>
        {
            k.Item().Background(Azul).Padding(3).AlignCenter().Text("ANEXO FOTOGRÁFICO").Bold().FontSize(8);
            foreach (var fila in fotos.Chunk(2))
                k.Item().PaddingTop(6).Row(r =>
                {
                    foreach (var f in fila)
                        r.RelativeItem().Padding(3).Height(250).Border(0.5f).Element(x =>
                        {
                            if (p.Archivos.TryGetValue(f, out var bytes)) x.Image(bytes).FitArea();
                            else x.AlignCenter().AlignMiddle().Text("Archivo no disponible").FontColor(Colors.Grey.Medium);
                        });
                    if (fila.Length == 1) r.RelativeItem();
                });
        });

    // ---------- Utilidades ----------

    private static IContainer Cel(IContainer c, string? fondo = null)
    {
        var x = fondo is null ? c : c.Background(fondo);
        return x.Border(0.5f).BorderColor(Colors.Grey.Darken2).Padding(1.5f).MinHeight(12);
    }

    private static string ColorEstado(char e) => e switch { 'B' => "#C6EFCE", 'R' => "#FFEB9C", _ => RojoClaro };

    private static string FechaIso(string? iso) =>
        DateOnly.TryParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f)
            ? f.ToString("dd/MM/yyyy") : "";

    private static List<Guid> IdsFotos(JsonObject r) =>
        r.Arr("fotos").Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) && Guid.TryParse(s, out var g)
                ? g : Guid.Empty)
          .Where(g => g != Guid.Empty).ToList();
}