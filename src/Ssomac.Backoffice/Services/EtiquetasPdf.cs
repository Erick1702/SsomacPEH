using QRCoder;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Ssomac.Backoffice.Services;

public static class EtiquetasPdf
{
    // 2 columnas x 5 filas = 10 etiquetas por hoja A4
    public static byte[] Generar(List<FilaActivo> items)
    {
        using var gen = new QRCodeGenerator();

        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(10, Unit.Millimetre);
            page.DefaultTextStyle(x => x.FontSize(9));

            page.Content().Table(t =>
            {
                t.ColumnsDefinition(c => { c.RelativeColumn(); c.RelativeColumn(); });

                foreach (var it in items)
                {
                    var png = Qr(gen, it.Codigo);
                    t.Cell().Border(0.5f).BorderColor(Colors.Grey.Medium)
                        .Height(52, Unit.Millimetre).Padding(4).Row(r =>
                        {
                            r.ConstantItem(40, Unit.Millimetre).Image(png).FitArea();
                            r.RelativeItem().PaddingLeft(6).AlignMiddle().Column(k =>
                            {
                                k.Item().Text(it.Codigo).Bold().FontSize(16);
                                if (!string.IsNullOrWhiteSpace(it.Ubicacion))
                                    k.Item().Text(it.Ubicacion).FontSize(8);
                                k.Item().PaddingTop(4).Text("Escanear para inspección")
                                    .FontSize(6).FontColor(Colors.Grey.Darken1);
                            });
                        });
                }
            });
        }))
            .GeneratePdf();
    }

    private static byte[] Qr(QRCodeGenerator gen, string texto)
    {
        // Nivel Q: tolera hasta ~25 % de daño (etiquetas sucias o rayadas)
        using var datos = gen.CreateQrCode(texto, QRCodeGenerator.ECCLevel.Q);
        using var png = new PngByteQRCode(datos);
        return png.GetGraphic(12);
    }
}