using Hangfire.Dashboard;
using MailKit;
using Microsoft.EntityFrameworkCore;
using Ssomac.Infrastructure.Persistence;
using Ssomac.Shared;
using System.Net;
using System.Text;

namespace Ssomac.Backoffice.Services;

public class AlertasService(IDbContextFactory<AppDbContext> factory, VencimientosService vencimientos, IConfiguration cfg, ILogger<AlertasService> log)
{
    private const int MaxLista = 50;

    public static TimeZoneInfo ZonaLima()
    {
        foreach (var id in new[] { "America/Lima", "SA Pacific Standard Time" })
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch (TimeZoneNotFoundException) { }
        return TimeZoneInfo.Utc;
    }

    // Lo invoca Hangfire cada día
    public async Task EnviarResumenAsync(CancellationToken ct)
    {
        static string enc(string? s) => WebUtility.HtmlEncode(s ?? "");

        var hoy = Ui.HoyLima();
        var dias = cfg.GetValue("Alertas:DiasAviso", 30);
        var permitidos = AccionesService.ConSeguimiento;
        var abiertas = new[] { EstadoAccion.Abierta, EstadoAccion.EnProceso };
        var ahora = DateTime.UtcNow;

        var items = (await vencimientos.ObtenerAsync(dias, ct)).Items;

        await using var db = await factory.CreateDbContextAsync(ct);

        var acciones = await (from a in db.Acciones.AsNoTracking()
                              join r in db.Registros on a.RegistroId equals r.Id
                              where permitidos.Contains(r.Estado) && abiertas.Contains(a.Estado) && a.FechaLimiteUtc < ahora
                              join act in db.Activos on a.ActivoId equals (Guid?)act.Id into ga
                              from act in ga.DefaultIfEmpty()
                              orderby a.FechaLimiteUtc
                              select new
                              {
                                  a.Clasificacion,
                                  a.Descripcion,
                                  a.FechaLimiteUtc,
                                  r.Lugar,
                                  Codigo = act != null ? act.Codigo : "—"
                              }).ToListAsync(ct);

        if (items.Count == 0 && acciones.Count == 0)
        {
            log.LogInformation("Resumen de alertas: sin novedades.");
            return;
        }

        var host = cfg["Smtp:Host"];
        if (string.IsNullOrWhiteSpace(host))
        {
            log.LogWarning("Hay {Venc} vencimiento(s) y {Acc} acción(es) vencidas, pero Smtp:Host no está configurado.",
                items.Count, acciones.Count);
            return;
        }

        var destinatarios = await (from u in db.Users.AsNoTracking()
                                   where u.Activo && u.Email != null && u.Email != ""
                                   join ur in db.UserRoles on u.Id equals ur.UserId
                                   join r in db.Roles on ur.RoleId equals r.Id
                                   where r.Name == Roles.Ssomac
                                   select u.Email!).Distinct().ToListAsync(ct);
        if (destinatarios.Count == 0)
        {
            log.LogWarning("Hay alertas, pero ningún usuario con rol Ssomac tiene correo registrado.");
            return;
        }

        var html = new StringBuilder("<div style=\"font-family:Arial,sans-serif;font-size:14px\">");
        var texto = new StringBuilder();

        if (items.Count > 0)
        {
            html.Append($"<h3>Vencidos o por vencer ({items.Count})</h3><ul>");
            texto.AppendLine($"VENCIDOS O POR VENCER ({items.Count})");
            foreach (var a in items.Take(MaxLista))
            {
                var faltan = a.Fecha.DayNumber - hoy.DayNumber;
                var estado = faltan < 0 ? $"vencido hace {-faltan} día(s)"
                    : faltan == 0 ? "vence hoy"
                    : $"vence en {faltan} día(s) ({a.Fecha:dd/MM/yyyy})";
                var linea = $"{a.Categoria} · {a.Codigo} · {a.Detalle} · {estado}";
                html.Append($"<li>{enc(linea)}</li>");
                texto.AppendLine("- " + linea);
            }
            if (items.Count > MaxLista)
                html.Append($"<li>… y {items.Count - MaxLista} más (ver pantalla Vencimientos)</li>");
            html.Append("</ul>");
        }

        if (acciones.Count > 0)
        {
            html.Append($"<h3>Acciones correctivas vencidas ({acciones.Count})</h3><ul>");
            texto.AppendLine().AppendLine($"ACCIONES CORRECTIVAS VENCIDAS ({acciones.Count})");
            foreach (var a in acciones.Take(MaxLista))
            {
                var linea = $"[{a.Clasificacion}] {a.Codigo} · {a.Lugar ?? "sin lugar"} · límite {Ui.Fecha(a.FechaLimiteUtc)}";
                html.Append($"<li>{enc(linea)}" + (string.IsNullOrWhiteSpace(a.Descripcion) ? "" : $"<br/>{enc(a.Descripcion)}") + "</li>");
                texto.AppendLine("- " + linea);
            }
            if (acciones.Count > MaxLista)
                html.Append($"<li>… y {acciones.Count - MaxLista} más (ver pantalla Acciones)</li>");
            html.Append("</ul>");
        }
        html.Append("</div>");

        var asunto = $"SSOMAC: {items.Count} vencimiento(s) · {acciones.Count} acción(es) vencida(s)";
        var enviados = 0;
        foreach (var correo in destinatarios)
        {
            try
            {
                await EnviarAsync(correo, asunto, html.ToString(), texto.ToString(), ct);
                enviados++;
            }
            catch (Exception ex) { log.LogError(ex, "No se pudo enviar el resumen a {Correo}", correo); }
        }

        // Si fallaron todos, Hangfire reintenta; si salió alguno, no se repite para no duplicar correos
        if (enviados == 0) throw new InvalidOperationException("No se pudo enviar el resumen a ningún destinatario.");
    }

    private async Task EnviarAsync(string para, string asunto, string html, string texto, CancellationToken ct)
    {
        var msg = new MimeKit.MimeMessage();
        msg.From.Add(MimeKit.MailboxAddress.Parse(cfg["Smtp:Remitente"] ?? "ssomac@localhost"));
        msg.To.Add(MimeKit.MailboxAddress.Parse(para));
        msg.Subject = asunto;
        msg.Body = new MimeKit.BodyBuilder { HtmlBody = html, TextBody = texto }.ToMessageBody();

        var puerto = cfg.GetValue("Smtp:Port", 587);
        using var smtp = new MailKit.Net.Smtp.SmtpClient();
        await smtp.ConnectAsync(cfg["Smtp:Host"], puerto,
            puerto == 465 ? MailKit.Security.SecureSocketOptions.SslOnConnect : MailKit.Security.SecureSocketOptions.StartTls, ct);
        if (!string.IsNullOrWhiteSpace(cfg["Smtp:Usuario"]))
            await smtp.AuthenticateAsync(cfg["Smtp:Usuario"], cfg["Smtp:Password"], ct);
        await smtp.SendAsync(msg, ct);
        await smtp.DisconnectAsync(true, ct);
    }
}

public class SoloAdminDashboard : Hangfire.Dashboard.IDashboardAuthorizationFilter
{
    public bool Authorize(Hangfire.Dashboard.DashboardContext context) =>
        context.GetHttpContext().User.IsInRole(Roles.Admin);
}