using Hangfire.Dashboard;
using MailKit;
using Microsoft.EntityFrameworkCore;
using Ssomac.Infrastructure.Persistence;
using Ssomac.Shared;
using System.Net;
using System.Text;

namespace Ssomac.Backoffice.Services;

public class AlertasService(IDbContextFactory<AppDbContext> factory, IConfiguration cfg, ILogger<AlertasService> log)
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
        var hoy = Ui.HoyLima();
        var limite = hoy.AddDays(cfg.GetValue("Alertas:DiasAviso", 30));
        var permitidos = AccionesService.ConSeguimiento;
        var abiertas = new[] { EstadoAccion.Abierta, EstadoAccion.EnProceso };
        var ahora = DateTime.UtcNow;

        await using var db = await factory.CreateDbContextAsync(ct);

        var extintores = await db.Activos.AsNoTracking()
            .Where(a => a.Tipo == TipoActivo.Extintor && a.EstaActivo
                        && a.FechaVencimiento != null && a.FechaVencimiento <= limite)
            .OrderBy(a => a.FechaVencimiento).ToListAsync(ct);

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

        if (extintores.Count == 0 && acciones.Count == 0)
        {
            log.LogInformation("Resumen de alertas: sin novedades.");
            return;
        }

        var host = cfg["Smtp:Host"];
        if (string.IsNullOrWhiteSpace(host))
        {
            log.LogWarning("Hay {Ext} extintor(es) vencidos o por vencer y {Acc} acción(es) vencidas, pero Smtp:Host no está configurado.",
                extintores.Count, acciones.Count);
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

        static string enc(string? s) => WebUtility.HtmlEncode(s ?? "");
        var html = new StringBuilder("<div style=\"font-family:Arial,sans-serif;font-size:14px\">");
        var texto = new StringBuilder();

        if (extintores.Count > 0)
        {
            html.Append($"<h3>Extintores vencidos o por vencer ({extintores.Count})</h3><ul>");
            texto.AppendLine($"EXTINTORES VENCIDOS O POR VENCER ({extintores.Count})");
            foreach (var a in extintores.Take(MaxLista))
            {
                var dias = a.FechaVencimiento!.Value.DayNumber - hoy.DayNumber;
                var estado = dias < 0 ? $"vencido hace {-dias} día(s)"
                    : dias == 0 ? "vence hoy"
                    : $"vence en {dias} día(s) ({a.FechaVencimiento:dd/MM/yyyy})";
                html.Append($"<li><b>{enc(a.Codigo)}</b> · {enc(a.Ubicacion ?? "—")} · {estado}</li>");
                texto.AppendLine($"- {a.Codigo} · {a.Ubicacion ?? "—"} · {estado}");
            }
            if (extintores.Count > MaxLista) html.Append($"<li>… y {extintores.Count - MaxLista} más (ver pantalla Vencimientos)</li>");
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
            if (acciones.Count > MaxLista) html.Append($"<li>… y {acciones.Count - MaxLista} más (ver pantalla Acciones)</li>");
            html.Append("</ul>");
        }
        html.Append("</div>");

        var asunto = $"SSOMAC: {extintores.Count} extintor(es) por vencer/vencidos · {acciones.Count} acción(es) vencida(s)";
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