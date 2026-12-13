using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Ssomac.Api.Services;
using Ssomac.Infrastructure.Persistence;
using Ssomac.Infrastructure.Storage;
using Ssomac.Shared;
using System.Security.Claims;
using System.Text;
using Ssomac.Infrastructure;


var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSsomacDb(builder.Configuration.GetConnectionString("Default")!);

builder.Services.AddIdentityCore<AppUser>(o =>
{
    o.Password.RequiredLength = 8;
    o.Lockout.MaxFailedAccessAttempts = 5;
    o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
})
    .AddRoles<IdentityRole<Guid>>()
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

builder.Services.AddScoped<TokenService>();

var storage = builder.Configuration["Storage:Path"]
    ?? throw new InvalidOperationException("Falta Storage:Path en la configuración.");
builder.Services.AddSingleton(new AlmacenArchivos(storage));

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"]!)),
            NameClaimType = ClaimTypes.Name,
            RoleClaimType = ClaimTypes.Role,
            ClockSkew = TimeSpan.FromMinutes(2)
        };
    });
builder.Services.AddAuthorization();

builder.Services.AddCors(o => o.AddPolicy("Field", p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()!)
    .AllowAnyHeader().AllowAnyMethod()));

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// Migraciones y datos iniciales (solo en desarrollo)
var migrar = app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Db:MigrarAlIniciar");
if (migrar)
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();

    var roleMgr = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
    foreach (var rol in Roles.Todos)
        if (!await roleMgr.RoleExistsAsync(rol))
            await roleMgr.CreateAsync(new IdentityRole<Guid>(rol));

    var userMgr = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
    if (await userMgr.FindByNameAsync("admin") is null)
    {
        var admin = new AppUser { UserName = "admin", NombreCompleto = "Administrador", Email = "admin@local" };
        var r = await userMgr.CreateAsync(admin, builder.Configuration["Seed:AdminPassword"]!);
        if (!r.Succeeded)
            throw new InvalidOperationException("No se pudo crear el admin: " + string.Join("; ", r.Errors.Select(e => e.Description)));
        await userMgr.AddToRoleAsync(admin, Roles.Admin);
    }

    await Ssomac.Infrastructure.Seed.DbSeeder.SeedAsync(db, esDesarrollo: app.Environment.IsDevelopment());
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

//app.UseHttpsRedirection();
// Detrás de Coolify el HTTPS termina en el proxy; el contenedor recibe HTTP
if (app.Environment.IsDevelopment()) app.UseHttpsRedirection();
app.UseCors("Field");
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/api/health", () => Results.Ok(new { status = "ok", time = DateTime.UtcNow }));

// TEMPORAL: borrar después de la comprobación
app.MapGet("/api/diagnostico/ip", (HttpContext h) => Results.Ok(new
{
    remota = h.Connection.RemoteIpAddress?.ToString(),
    xff = h.Request.Headers["X-Forwarded-For"].ToString(),
    cf = h.Request.Headers["CF-Connecting-IP"].ToString()
}));
app.MapControllers();

app.Run();