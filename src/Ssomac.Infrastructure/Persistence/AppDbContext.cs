using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Ssomac.Domain.Entidades;

namespace Ssomac.Infrastructure.Persistence;

public class AppUser : IdentityUser<Guid>
{
    public string NombreCompleto { get; set; } = "";
    public bool Activo { get; set; } = true;
}

public class AppDbContext : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Activo> Activos => Set<Activo>();
    public DbSet<PlantillaFormulario> Plantillas => Set<PlantillaFormulario>();
    public DbSet<VersionPlantilla> VersionesPlantilla => Set<VersionPlantilla>();
    public DbSet<Registro> Registros => Set<Registro>();
    public DbSet<RegistroActivo> RegistroActivos => Set<RegistroActivo>();
    public DbSet<Adjunto> Adjuntos => Set<Adjunto>();
    public DbSet<RevisionRegistro> Revisiones => Set<RevisionRegistro>();
    public DbSet<AccionCorrectiva> Acciones => Set<AccionCorrectiva>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<Activo>(e =>
        {
            e.HasIndex(x => new { x.Tipo, x.Codigo }).IsUnique();
            e.Property(x => x.DatosJson).HasColumnType("jsonb");
            e.HasIndex(x => x.FechaVencimiento);
            e.HasIndex(x => x.ActualizadoUtc);
        });

        b.Entity<PlantillaFormulario>(e => e.HasIndex(x => x.Codigo).IsUnique());

        b.Entity<VersionPlantilla>(e =>
        {
            e.Property(x => x.DefinicionJson).HasColumnType("jsonb");
            e.HasIndex(x => new { x.PlantillaId, x.Version }).IsUnique();

            e.HasOne(x => x.Plantilla)
             .WithMany(p => p.Versiones)
             .HasForeignKey(x => x.PlantillaId)
             .OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Registro>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();      // viene del cliente
            e.Property(x => x.RespuestasJson).HasColumnType("jsonb");
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.Estado, x.FechaInspeccion });
            e.HasIndex(x => x.TecnicoId);
            e.HasOne<VersionPlantilla>().WithMany().HasForeignKey(x => x.VersionPlantillaId);
            e.HasMany(x => x.Activos).WithOne().HasForeignKey(x => x.RegistroId);
            e.HasMany(x => x.Adjuntos).WithOne().HasForeignKey(x => x.RegistroId);
            e.HasMany(x => x.Revisiones).WithOne().HasForeignKey(x => x.RegistroId);
            e.HasMany(x => x.Acciones).WithOne().HasForeignKey(x => x.RegistroId);
        });

        b.Entity<RegistroActivo>(e =>
        {
            e.HasKey(x => new { x.RegistroId, x.ActivoId });
            e.HasIndex(x => x.ActivoId);
            e.HasOne<Activo>().WithMany().HasForeignKey(x => x.ActivoId);
        });

        b.Entity<Adjunto>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(10);
        });

        b.Entity<RevisionRegistro>(e =>
            e.Property(x => x.Decision).HasConversion<string>().HasMaxLength(10));

        b.Entity<AccionCorrectiva>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();   // el Id se asigna en código
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.ResponsableTexto).HasMaxLength(200);
            e.Property(x => x.NotaCierre).HasMaxLength(2000);
            e.HasIndex(x => new { x.Estado, x.FechaLimiteUtc });
        });

        b.Entity<RefreshToken>(e =>
        {
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.UsuarioId, x.FamiliaId });
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var ahora = DateTime.UtcNow;
        foreach (var e in ChangeTracker.Entries<Activo>()
                     .Where(e => e.State is EntityState.Added or EntityState.Modified))
            e.Entity.ActualizadoUtc = ahora;

        return base.SaveChangesAsync(cancellationToken);
    }
}