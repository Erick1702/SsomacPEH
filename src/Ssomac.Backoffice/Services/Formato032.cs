using System.Globalization;
using System.Text.Json.Nodes;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Ssomac.Shared;
using Ssomac.Shared.Formularios;

namespace Ssomac.Backoffice.Services;

public record FilaPdfAccion(char Clasificacion, string Activo, string Descripcion, string? Responsable,
    DateTime LimiteUtc, DateTime? CierreUtc, EstadoAccion Estado);

public record DatosPdf(DetalleRegistro D, Dictionary<Guid, byte[]> Archivos,
    List<FilaPdfAccion> Acciones, byte[]? Logo, Dictionary<string, byte[]>? Vistas = null,
    List<FilaMes>? Mes = null);

public static class Formato032
{
    private const string Azul = "#00B0F0", AzulClaro = "#B8CCE4",
                         Rojo = "#FF0000", Amarillo = "#FFFF00", Verde = "#00B050";

    public static byte[] Generar(DatosPdf p)
    {
        var d = p.D;
        var anomalias = d.Plantilla["catalogos"].Arr("anomalias").OfType<JsonNode>().ToList();
        var items = d.Respuestas.Arr("extintores").OfType<JsonObject>().ToList();
        var firma = Guid.TryParse(d.Respuestas.Str("firma"), out var fid) && p.Archivos.TryGetValue(fid, out var fb)
            ? fb : null;
        var revision = DateOnly.TryParseExact(d.Plantilla.Str("fechaRevision"), "yyyy-MM-dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var fr) ? fr.ToString("dd/MM/yy") : "—";
        var hayFotos = items.Any(i => IdsFotos(i).Count > 0);

        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4.Landscape());
            page.Margin(20);
            page.DefaultTextStyle(x => x.FontSize(7.5f));

            page.Header().Element(c => Cabecera(c, p, revision));

            page.Content().PaddingTop(2).Column(col =>
            {
                col.Item().Element(c => Datos(c, d));
                col.Item().Element(c => Banda(c, "OBSERVACIONES", Azul));
                col.Item().Element(c => Leyenda(c, anomalias));
                col.Item().Element(c => TablaExtintores(c, items));
                col.Item().PaddingTop(4).Element(c => Banda(c, "CLASIFICACIÓN DE LAS CONDICIONES SUBESTÁNDARES", AzulClaro));
                col.Item().Element(c => TablaAcciones(c, p.Acciones));
                col.Item().Element(LeyendaSeveridad);
                col.Item().PaddingTop(6).Element(c => Firma(c, d, firma));

                if (hayFotos)
                {
                    col.Item().PageBreak();
                    col.Item().Element(c => Anexo(c, items, p));
                }
            });

            page.Footer().PaddingTop(4).Row(r =>
            {
                r.RelativeItem().DefaultTextStyle(x => x.FontSize(6.5f))
                    .Text($"Generado el {Ui.Fecha(DateTime.UtcNow)} · Registro {d.Id.ToString()[..8]} · Revisión {d.Revision}");
                r.RelativeItem().AlignRight().DefaultTextStyle(x => x.FontSize(6.5f)).Text(t =>
                {
                    t.Span("Página ");
                    t.CurrentPageNumber();
                    t.Span(" de ");
                    t.TotalPages();
                });
            });
        }))
            .WithMetadata(new DocumentMetadata { Title = $"{d.Codigo} · {d.Lugar}", Author = "SSOMAC" })
            .WithSettings(new DocumentSettings
            {
                ImageCompressionQuality = ImageCompressionQuality.Medium,   // fotos: PDF liviano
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
            r.ConstantItem(140).BorderRight(0.7f).Padding(4).AlignMiddle().Element(x =>
            {
                if (p.Logo is not null) x.Image(p.Logo).FitArea();
                else x.Text("Peruana de Energía e Hidrocarburos S.A.C").Bold().FontSize(8);
            });
            r.RelativeItem().AlignMiddle().AlignCenter()
                .Text((d.Plantilla.Str("titulo") ?? d.Formato).ToUpperInvariant()).Bold().FontSize(13);
            r.ConstantItem(130).BorderLeft(0.7f).Padding(4).AlignMiddle().Column(k =>
            {
                k.Item().Text($"Código: {d.Codigo}").FontSize(7);
                k.Item().Text($"Versión: {d.VersionPlantilla:00}").FontSize(7);
                k.Item().Text($"Ult. Rev: {revision}").FontSize(7);
            });
        });
    }

    private static void Datos(IContainer c, DetalleRegistro d) =>
        c.Border(0.5f).Padding(4).Row(r =>
        {
            r.RelativeItem(3).Text(t => { t.Span("LUGAR: ").Bold(); t.Span(d.Lugar ?? "—"); });
            r.RelativeItem(3).Text(t =>
            {
                t.Span("RESPONSABLE DE INSPECCIÓN: ").Bold();
                t.Span(d.Respuestas.Str("responsable") ?? d.Tecnico);
            });
            r.RelativeItem(1.5f).Text(t => { t.Span("FECHA: ").Bold(); t.Span(d.FechaInspeccion.ToString("dd/MM/yyyy")); });
        });

    private static void Banda(IContainer c, string texto, string color) =>
        c.Background(color).Border(0.5f).Padding(2).AlignCenter().Text(texto).Bold().FontSize(7.5f);

    private static void Leyenda(IContainer c, List<JsonNode> anomalias) =>
        c.Border(0.5f).Padding(3).Row(r =>
        {
            foreach (var grupo in anomalias.Chunk(5))
                r.RelativeItem().Column(k =>
                {
                    foreach (var a in grupo)
                        k.Item().Text($"({a["codigo"]}) {a.Str("texto")?.ToUpperInvariant()}" +
                                      (a.Bool("requiereEspecificar") ? ". ESPECIFIQUE:" : ""))
                            .FontSize(6.5f);
                });
        });

    private static void TablaExtintores(IContainer c, List<JsonObject> items) =>
        c.Table(t =>
        {
            t.ColumnsDefinition(cd =>
            {
                cd.ConstantColumn(18);   // Nº
                cd.RelativeColumn(2);    // ubicación
                cd.RelativeColumn(1.2f); // Nº extintor
                cd.RelativeColumn(1.3f); // serie
                cd.RelativeColumn(1);    // capacidad
                cd.RelativeColumn(1);    // tipo
                cd.RelativeColumn(1.2f); // vencimiento
                cd.RelativeColumn(1.2f); // fabricación
                cd.RelativeColumn(1.3f); // anomalías
                cd.ConstantColumn(16);   // A
                cd.ConstantColumn(16);   // B
                cd.ConstantColumn(16);   // C
                cd.RelativeColumn(3);    // observaciones
                cd.RelativeColumn(3);    // causas
            });

            t.Header(h =>
            {
                void H(string s) => h.Cell().Element(Cel).AlignCenter().AlignMiddle().Text(s).Bold().FontSize(6.3f);
                void HC(string s, string color) =>
                    h.Cell().Element(x => CelColor(x, color)).AlignCenter().AlignMiddle().Text(s).Bold().FontSize(6.3f);

                H("Nº"); H("UBICACIÓN"); H("Nº DE EXTINTOR"); H("Nº SERIE"); H("CAPACIDAD DE CARGA");
                H("TIPO"); H("FECHA DE VENCIMIENTO"); H("FECHA DE FABRICACIÓN"); H("Nº DE ANOMALÍA ENCONTRADA");
                HC("A", Rojo); HC("B", Amarillo); HC("C", Verde);
                H("OBSERVACIONES"); H("CAUSAS DE LAS OBSERVACIONES");
            });

            var n = 0;
            foreach (var it in items)
            {
                n++;
                var an = Anomalias(it);
                var clas = it.Str("clasificacion");

                void B(string? s, bool centro = false)
                {
                    var celda = t.Cell().Element(Cel);
                    if (centro) celda.AlignCenter().Text(s ?? "");
                    else celda.Text(s ?? "");
                }

                B(n.ToString(), true);
                B(it.Str("ubicacion"));
                B(it.Str("numero"), true);
                B(it.Str("serie"), true);
                B(it.Str("capacidad"), true);
                B(it.Str("tipoAgente"), true);
                B(Fecha(it.Str("fechaVencimiento")), true);
                B(Fecha(it.Str("fechaFabricacion")), true);
                B(an.Count == 0 ? "—" : string.Join(", ", an), true);

                foreach (var (letra, color) in new[] { ("A", Rojo), ("B", Amarillo), ("C", Verde) })
                    t.Cell().Element(x => clas == letra ? CelColor(x, color) : Cel(x))
                        .AlignCenter().AlignMiddle().Text(clas == letra ? "X" : "").Bold();

                B(Observaciones(it, an));
                B(it.Str("causas"));
            }
        });

    private static void TablaAcciones(IContainer c, List<FilaPdfAccion> acciones) =>
        c.Table(t =>
        {
            t.ColumnsDefinition(cd =>
            {
                cd.RelativeColumn(5);
                cd.RelativeColumn(2);
                cd.RelativeColumn(2);
            });
            t.Header(h =>
            {
                h.Cell().Element(Cel).AlignCenter().Text("ACCIÓN CORRECTIVA").Bold();
                h.Cell().Element(Cel).AlignCenter().Text("RESPONSABLE").Bold();
                h.Cell().Element(Cel).AlignCenter().Text("FECHA DE CUMPLIMIENTO").Bold();
            });

            if (acciones.Count == 0)
                t.Cell().ColumnSpan(3).Element(Cel).Text("Sin acciones correctivas.");

            foreach (var a in acciones)
            {
                t.Cell().Element(Cel).Text($"[{a.Clasificacion}] {a.Activo}: {a.Descripcion}");
                t.Cell().Element(Cel).Text(a.Responsable ?? "Sin asignar");
                t.Cell().Element(Cel).Text(x =>
                {
                    x.Line($"Límite: {Ui.Fecha(a.LimiteUtc)}");
                    if (a.Estado == EstadoAccion.Cerrada && a.CierreUtc is { } cierre)
                        x.Line($"Cumplida: {Ui.Fecha(cierre)}");
                });
            }
        });

    private static void LeyendaSeveridad(IContainer c) =>
        c.Column(k =>
        {
            void Fila(string nombre, string color, string texto) => k.Item().Row(r =>
            {
                r.ConstantItem(50).Background(color).Border(0.5f).AlignCenter().Text(nombre).Bold().FontSize(6.5f);
                r.RelativeItem().Border(0.5f).PaddingLeft(3).Text(texto).FontSize(6.5f);
            });
            Fila("BAJA", Verde, "C: MENOR: La acción correctiva deberá ser tomada antes de las dos semanas.");
            Fila("MEDIA", Amarillo, "B: SERIO: la acción correctiva deberá ser completada antes de las 72 horas.");
            Fila("ALTA", Rojo, "A: MAYOR: La acción correctiva deberá ser tomada de inmediato y antes de las 24 horas.");
        });

    private static void Firma(IContainer c, DetalleRegistro d, byte[]? firma) =>
        c.ShowEntire().Row(r =>
        {
            r.ConstantItem(200).Background(AzulClaro).Border(0.5f).Padding(6).AlignMiddle().AlignCenter()
                .Text("FIRMA DE LOS RESPONSABLES DEL REGISTRO").Bold().FontSize(7);

            r.ConstantItem(220).Border(0.5f).Padding(4).Column(k =>
            {
                k.Item().Height(60).AlignCenter().AlignMiddle().Element(x =>
                {
                    if (firma is not null) x.Image(firma).FitArea();
                    else x.Text("Sin firma").FontColor(Colors.Grey.Medium);
                });
                k.Item().AlignCenter().Text(d.Tecnico).FontSize(7);
            });

            r.RelativeItem().PaddingLeft(10).AlignMiddle().Column(k =>
            {
                var ultima = d.Historial.LastOrDefault();
                k.Item().Text("Revisión SSOMAC").Bold();
                k.Item().Text(d.Estado == EstadoRegistro.Aprobado && ultima is not null
                    ? $"Aprobado por {ultima.Revisor} · {Ui.Fecha(ultima.FechaUtc)}"
                    : $"Estado: {Ui.TextoEstado(d.Estado)} (sin aprobación final)");
            });
        });

    private static void Anexo(IContainer c, List<JsonObject> items, DatosPdf p) =>
        c.Column(k =>
        {
            k.Item().Element(x => Banda(x, "ANEXO FOTOGRÁFICO", AzulClaro));
            foreach (var it in items)
            {
                var fotos = IdsFotos(it);
                if (fotos.Count == 0) continue;
                var an = Anomalias(it);

                k.Item().PaddingTop(6).ShowEntire().Column(g =>
                {
                    g.Item().Text($"{it.Str("numero")} · {it.Str("ubicacion")}" +
                                  (an.Count > 0 ? $" · anomalías: {string.Join(", ", an)}" : ""))
                        .Bold().FontSize(8);

                    foreach (var fila in fotos.Chunk(3))
                        g.Item().Row(r =>
                        {
                            foreach (var f in fila)
                                r.ConstantItem(250).Padding(3).Height(190).Border(0.5f).Element(x =>
                                {
                                    if (p.Archivos.TryGetValue(f, out var bytes)) x.Image(bytes).FitArea();
                                    else x.AlignCenter().AlignMiddle().Text("Archivo no disponible")
                                        .FontColor(Colors.Grey.Medium);
                                });
                        });
                });
            }
        });

    // ---------- Utilidades ----------

    private static IContainer Cel(IContainer c) =>
        c.Border(0.5f).BorderColor(Colors.Grey.Darken2).Padding(2).MinHeight(18);

    private static IContainer CelColor(IContainer c, string fondo) =>
        c.Background(fondo).Border(0.5f).BorderColor(Colors.Grey.Darken2).Padding(2).MinHeight(18);

    private static string Fecha(string? iso) =>
        DateOnly.TryParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f)
            ? f.ToString("dd/MM/yyyy") : iso ?? "";

    private static List<int> Anomalias(JsonObject it) =>
        it.Arr("anomalias").Select(x => x is JsonValue v && v.TryGetValue<int>(out var n) ? n : 0)
          .Where(n => n > 0).OrderBy(n => n).ToList();

    private static List<Guid> IdsFotos(JsonObject it) =>
        it.Arr("fotos").Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) && Guid.TryParse(s, out var g)
                ? g : Guid.Empty)
          .Where(g => g != Guid.Empty).ToList();

    private static string Observaciones(JsonObject it, List<int> an)
    {
        var partes = new List<string>();
        if (it.Str("observaciones") is { Length: > 0 } o) partes.Add(o);
        if (an.Contains(15) && it.Str("otrosEspecificar") is { Length: > 0 } otros) partes.Add($"Otros: {otros}");
        return string.Join("\n", partes);
    }
}