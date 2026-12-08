using System.Globalization;
using System.Text.Json.Nodes;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Ssomac.Shared;
using Ssomac.Shared.Formularios;

namespace Ssomac.Backoffice.Services;

public static class Formato012
{
    private const string Gris = "#D9D9D9", Celeste = "#DDEBF7", Rojo = "#D32F2F", RojoClaro = "#FFCDD2";

    private record Marca(int N, string Vista, double X, double Y, string? Nota);

    public static byte[] Generar(DatosPdf p)
    {
        var d = p.D;
        var r = d.Respuestas;
        var campos = MotorFormulario.CamposDeSecciones(d.Plantilla).ToList();
        JsonNode? Campo(string id) => campos.FirstOrDefault(c => c.Str("id") == id);

        var diagrama = Campo("desperfectos");
        var vistas = diagrama?.Arr("vistas").OfType<JsonNode>().ToList() ?? [];
        var marcas = r.Arr("desperfectos").OfType<JsonObject>().Select((m, i) => new Marca(i + 1,
                m.Str("vista") ?? "", m["x"]?.GetValue<double>() ?? 0, m["y"]?.GetValue<double>() ?? 0, m.Str("nota")))
            .ToList();

        var fotos = IdsFotos(r);
        var firma = Guid.TryParse(r.Str("firmaConductor"), out var fid) && p.Archivos.TryGetValue(fid, out var fb) ? fb : null;
        var placa = Guid.TryParse(r.Str("placa"), out var pid) && d.Activos.TryGetValue(pid, out var pt) ? pt : "—";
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
                    Dato(f, "PLACA:", placa, 2); Dato(f, "KM:", r.Str("km") ?? "", 1.3f);
                    Dato(f, "LUGAR DE INSPECCIÓN:", d.Lugar ?? "", 3); Dato(f, "EXTINTOR:", r.Str("extintor") ?? "", 1.5f);
                });
                col.Item().Row(f =>
                {
                    Dato(f, "CONDUCTOR:", r.Str("conductor") ?? d.Tecnico, 3.3f);
                    Dato(f, "FECHA:", d.FechaInspeccion.ToString("dd/MM/yyyy"), 1.5f);
                    Dato(f, "HORA:", r.Str("hora") ?? "", 1.2f);
                    Dato(f, "VENCE:", Fecha(r.Str("extintorVence")), 1.5f);
                });

                col.Item().Background(Gris).Padding(2).AlignCenter()
                    .Text("REFERENCIA:  SI = Si cuenta  /  NO = No cuenta  /  NA = No aplica").Bold();

                col.Item().Row(f =>
                {
                    f.RelativeItem().Column(k =>
                    {
                        k.Spacing(4);
                        k.Item().Element(c => Lista(c, "SEGURIDAD PRIMERO", Campo("seguridad"), r, r.Str("cascos")));
                        k.Item().Element(c => Lista(c, "REQUISITOS DE ORDEN Y LIMPIEZA", Campo("orden"), r));
                        k.Item().Element(c => Lista(c, "ESTADO DEL VEHÍCULO", Campo("estado"), r));
                    });
                    f.ConstantItem(6);
                    f.RelativeItem().Column(k =>
                    {
                        k.Spacing(4);
                        k.Item().Element(c => Lista(c, "IMPLEMENTOS DE SEGURIDAD", Campo("implementos"), r));
                        k.Item().Element(c => Lista(c, "DOCUMENTACIÓN VEHICULAR", Campo("documentacion"), r));
                        k.Item().Element(c => Lista(c, "MATERIALES DEL VEHÍCULO", Campo("materiales"), r));
                        k.Item().Element(c => Observaciones(c, r.Str("observaciones")));
                    });
                });

                col.Item().Background(Celeste).Padding(2).AlignCenter()
                    .Text("MARCAR LOS DESPERFECTOS IDENTIFICADOS EN LA UNIDAD VEHICULAR ANTES DE INICIAR SU VIAJE (GOLPES, CHOQUES, RASPONES, ABOLLADURAS, ETC)")
                    .Bold().FontSize(6.5f);

                col.Item().Element(c => Diagrama(c, vistas, p, marcas));
                col.Item().Element(c => NotasMarcas(c, marcas, vistas));

                col.Item().Text("*ADJUNTAR FOTOGRAFÍAS DE SER EL CASO" +
                                (fotos.Count > 0 ? $" (ver anexo: {fotos.Count} foto(s))" : "")).FontSize(6);

                col.Item().Element(c => Firmas(c, d, firma, aprobacion));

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
            .WithMetadata(new DocumentMetadata { Title = $"{d.Codigo} · {placa}", Author = "SSOMAC" })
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
                k.Item().Text($"Fecha de aprobación: {revision}").FontSize(6.5f);
            });
        });
    }

    private static void Dato(RowDescriptor f, string etiqueta, string valor, float peso) =>
        f.RelativeItem(peso).Border(0.5f).BorderColor(Colors.Grey.Darken2).Padding(2).Text(t =>
        {
            t.Span(etiqueta + " ").Bold();
            t.Span(valor);
        });

    // Una lista SI/NO (o SI/NO/NA) con la casilla elegida marcada
    private static void Lista(IContainer c, string titulo, JsonNode? campo, JsonObject r, string? cascos = null)
    {
        if (campo is null) return;
        var ops = MotorFormulario.Opciones(campo);
        var items = campo.Arr("items").OfType<JsonNode>().ToList();
        var resp = r[campo.Str("id")!] as JsonObject;

        c.Table(t =>
        {
            t.ColumnsDefinition(cd =>
            {
                cd.ConstantColumn(13);
                cd.RelativeColumn();
                foreach (var _ in ops) cd.ConstantColumn(19);
            });

            t.Header(h =>
            {
                h.Cell().ColumnSpan(2).Element(x => Cel(x, Gris)).AlignCenter().Text(titulo).Bold();
                foreach (var o in ops) h.Cell().Element(x => Cel(x, Gris)).AlignCenter().Text(o).Bold();
            });

            for (var i = 0; i < items.Count; i++)
            {
                var elegido = resp?.Str(items[i].Str("id")!);
                t.Cell().Element(x => Cel(x)).AlignCenter().Text((i + 1).ToString()).Bold();
                t.Cell().Element(x => Cel(x)).Text(items[i].Str("texto") ?? "");
                foreach (var o in ops)
                {
                    var marcado = elegido == o;
                    t.Cell().Element(x => Cel(x, marcado && o == "NO" ? RojoClaro : null))
                        .AlignCenter().AlignMiddle().Text(marcado ? "X" : "").Bold();
                }
            }

            if (cascos is not null)
            {
                t.Cell().Element(x => Cel(x)).AlignCenter().Text((items.Count + 1).ToString()).Bold();
                t.Cell().Element(x => Cel(x)).Text("Indicar el número de cascos en su unidad");
                t.Cell().ColumnSpan((uint)ops.Length).Element(x => Cel(x)).AlignCenter().Text(cascos).Bold();
            }
        });
    }

    private static void Observaciones(IContainer c, string? texto) =>
        c.Border(0.5f).BorderColor(Colors.Grey.Darken2).Padding(3).MinHeight(70).Column(k =>
        {
            k.Item().Text("OBSERVACIONES:").Bold().Underline();
            k.Item().Text(string.IsNullOrWhiteSpace(texto) ? "—" : texto);
        });

    //private static void Diagrama(IContainer c, List<JsonNode> vistas, DatosPdf p, List<Marca> marcas)
    //{
    //    JsonNode? V(string id) => vistas.FirstOrDefault(v => v.Str("id") == id);

    //    c.Row(f =>
    //    {
    //        f.ConstantItem(240).Column(k =>
    //        {
    //            k.Spacing(4);
    //            k.Item().Element(x => Vista(x, V("piloto"), 240, p, marcas));
    //            k.Item().Element(x => Vista(x, V("copiloto"), 240, p, marcas));
    //        });
    //        f.ConstantItem(8);
    //        f.ConstantItem(130).Element(x => Vista(x, V("superior"), 130, p, marcas));
    //        f.ConstantItem(8);
    //        f.ConstantItem(130).Column(k =>
    //        {
    //            k.Spacing(4);
    //            k.Item().Element(x => Vista(x, V("posterior"), 130, p, marcas));
    //            k.Item().Element(x => Vista(x, V("frontal"), 130, p, marcas));
    //        });
    //    });
    //}

    private static void Diagrama(IContainer c, List<JsonNode> vistas, DatosPdf p, List<Marca> marcas)
    {
        JsonNode? V(string id) => vistas.FirstOrDefault(v => v.Str("id") == id);

        c.Row(f =>
        {
            f.ConstantItem(290).Column(k =>
            {
                k.Spacing(6);
                k.Item().Element(x => Vista(x, V("piloto"), 290, p, marcas));
                k.Item().Element(x => Vista(x, V("copiloto"), 290, p, marcas));
            });
            f.ConstantItem(10);
            f.ConstantItem(100).AlignMiddle().Element(x => Vista(x, V("superior"), 100, p, marcas));
            f.ConstantItem(10);
            f.ConstantItem(125).Column(k =>
            {
                k.Spacing(6);
                k.Item().Element(x => Vista(x, V("posterior"), 125, p, marcas));
                k.Item().Element(x => Vista(x, V("frontal"), 125, p, marcas));
            });
        });
    }

    private static void Vista(IContainer c, JsonNode? v, float ancho, DatosPdf p, List<Marca> marcas)
    {
        if (v is null) return;
        var id = v.Str("id")!;
        byte[]? img = null;
        if (p.Vistas is not null) p.Vistas.TryGetValue(id, out img);

        c.Column(k =>
        {
            k.Item().Text(v.Str("nombre") ?? "").FontSize(6).FontColor(Colors.Grey.Darken1);

            if (img is null)
            {
                k.Item().Border(0.5f).Padding(8).Text("Imagen no disponible").FontColor(Colors.Grey.Medium);
                return;
            }

            var (w, h) = Dimensiones(img);
            var alto = ancho * h / w;

            k.Item().Width(ancho).Height(alto).Layers(l =>
            {
                l.PrimaryLayer().Image(img).FitArea();
                foreach (var m in marcas.Where(m => m.Vista == id))
                    l.Layer()
                        .OffsetX((float)(Math.Clamp(m.X, 0, 1) * ancho) - 7)
                        .OffsetY((float)(Math.Clamp(m.Y, 0, 1) * alto) - 7)
                        .Width(14).Height(14).Background(Rojo)
                        .AlignCenter().AlignMiddle()
                        .Text(m.N.ToString()).FontColor(Colors.White).Bold().FontSize(7);
            });
        });
    }

    private static void NotasMarcas(IContainer c, List<Marca> marcas, List<JsonNode> vistas)
    {
        if (marcas.Count == 0)
        {
            c.Text("Sin desperfectos marcados.").FontColor(Colors.Grey.Darken1);
            return;
        }
        c.Column(k =>
        {
            foreach (var m in marcas)
            {
                var vista = vistas.FirstOrDefault(v => v.Str("id") == m.Vista)?.Str("nombre") ?? m.Vista;
                k.Item().Text($"{m.N}. {vista}" + (string.IsNullOrWhiteSpace(m.Nota) ? "" : $": {m.Nota}"));
            }
        });
    }

    private static void Firmas(IContainer c, DetalleRegistro d, byte[]? firma, RevisionVista? aprobacion) =>
        c.ShowEntire().PaddingTop(8).Row(r =>
        {
            r.RelativeItem().Column(k =>
            {
                k.Item().Height(50).AlignCenter().AlignMiddle().Text(aprobacion is null
                        ? "Pendiente de aprobación"
                        : $"Aprobado por {aprobacion.Revisor}\n{Ui.Fecha(aprobacion.FechaUtc)}")
                    .FontSize(7).FontColor(aprobacion is null ? Colors.Grey.Medium : Colors.Black);
                k.Item().BorderTop(0.8f).AlignCenter().Text("SUPERVISOR").Bold();
            });
            r.ConstantItem(40);
            r.RelativeItem().Column(k =>
            {
                k.Item().Height(50).AlignCenter().AlignMiddle().Element(x =>
                {
                    if (firma is not null) x.Image(firma).FitArea();
                    else x.Text("Sin firma").FontColor(Colors.Grey.Medium);
                });
                k.Item().BorderTop(0.8f).AlignCenter().Text($"CONDUCTOR · {d.Tecnico}").Bold();
            });
        });

    private static void Anexo(IContainer c, List<Guid> fotos, DatosPdf p) =>
        c.Column(k =>
        {
            k.Item().Background(Celeste).Padding(3).AlignCenter().Text("ANEXO FOTOGRÁFICO").Bold().FontSize(8);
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

    private static string Fecha(string? iso) =>
        DateOnly.TryParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f)
            ? f.ToString("dd/MM/yyyy") : iso ?? "";

    private static List<Guid> IdsFotos(JsonObject r) =>
        r.Arr("fotos").Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) && Guid.TryParse(s, out var g)
                ? g : Guid.Empty)
          .Where(g => g != Guid.Empty).ToList();

    // Ancho y alto en píxeles leídos de la cabecera del archivo (PNG o JPEG)
    private static (int W, int H) Dimensiones(byte[] b)
    {
        try
        {
            if (b.Length > 24 && b[0] == 0x89 && b[1] == 0x50)
                return (Int(b, 16), Int(b, 20));

            if (b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8)
            {
                var i = 2;
                while (i + 9 < b.Length)
                {
                    if (b[i] != 0xFF) { i++; continue; }
                    var m = b[i + 1];
                    if (m is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                    {
                        var alto = (b[i + 5] << 8) | b[i + 6];
                        var ancho = (b[i + 7] << 8) | b[i + 8];
                        if (ancho > 0 && alto > 0) return (ancho, alto);
                    }
                    i += 2 + ((b[i + 2] << 8) | b[i + 3]);
                }
            }
        }
        catch (IndexOutOfRangeException) { }
        return (4, 3);
    }

    private static int Int(byte[] b, int o) => (b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3];
}