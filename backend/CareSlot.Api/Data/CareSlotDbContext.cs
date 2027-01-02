using CareSlot.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace CareSlot.Api.Data;

public sealed class CareSlotDbContext(DbContextOptions<CareSlotDbContext> options)
    : DbContext(options)
{
    public DbSet<Patient> Patients => Set<Patient>();
    public DbSet<Doctor> Doctors => Set<Doctor>();
    public DbSet<Slot> Slots => Set<Slot>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<ReminderLog> ReminderLogs => Set<ReminderLog>();
    public DbSet<VisitNote> VisitNotes => Set<VisitNote>();
    public DbSet<WaitlistEntry> WaitlistEntries => Set<WaitlistEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Patient>(e =>
        {
            e.ToTable("patients");
            e.HasKey(p => p.Id);
            e.Property(p => p.FullName).HasMaxLength(160).IsRequired();
            e.Property(p => p.Phone).HasMaxLength(32).IsRequired();
        });

        modelBuilder.Entity<Doctor>(e =>
        {
            e.ToTable("doctors");
            e.HasKey(d => d.Id);
            e.Property(d => d.FullName).HasMaxLength(160).IsRequired();
            e.Property(d => d.Speciality).HasMaxLength(120).IsRequired();
        });

        modelBuilder.Entity<Slot>(e =>
        {
            e.ToTable("slots");
            e.HasKey(s => s.Id);
            e.HasOne(s => s.Doctor).WithMany().HasForeignKey(s => s.DoctorId);
            e.HasIndex(s => new { s.DoctorId, s.StartsAt, s.EndsAt });
        });

        modelBuilder.Entity<Appointment>(e =>
        {
            e.ToTable("appointments");
            e.HasKey(a => a.Id);
            e.HasOne(a => a.Slot).WithMany().HasForeignKey(a => a.SlotId);
            e.HasOne(a => a.Patient).WithMany().HasForeignKey(a => a.PatientId);
            e.Property(a => a.Status).HasConversion<string>().HasMaxLength(24);
            e.Property(a => a.IdempotencyKey).HasMaxLength(128);
            // One confirmed booking per idempotency key, enforced by the database.
            e.HasIndex(a => a.IdempotencyKey).IsUnique()
                .HasFilter("\"IdempotencyKey\" IS NOT NULL");
            e.HasIndex(a => new { a.SlotId, a.Status });
        });

        modelBuilder.Entity<AppUser>(e =>
        {
            e.ToTable("users");
            e.HasKey(u => u.Id);
            e.Property(u => u.Email).HasMaxLength(200).IsRequired();
            e.Property(u => u.PasswordHash).HasMaxLength(300).IsRequired();
            e.HasIndex(u => u.Email).IsUnique();
            e.Property(u => u.Role).HasConversion<string>().HasMaxLength(24);
        });

        modelBuilder.Entity<ReminderLog>(e =>
        {
            e.ToTable("reminder_logs");
            e.HasKey(r => r.Id);
            e.HasOne(r => r.Appointment).WithMany().HasForeignKey(r => r.AppointmentId);
            e.Property(r => r.Channel).HasMaxLength(32).IsRequired();
            e.Property(r => r.Kind).HasMaxLength(32).IsRequired();
            e.Property(r => r.Recipient).HasMaxLength(64).IsRequired();
            e.Property(r => r.Message).HasMaxLength(500).IsRequired();
            e.Property(r => r.Status).HasMaxLength(32).IsRequired();
            e.HasIndex(r => new { r.AppointmentId, r.CreatedAt });
            e.HasIndex(r => r.ScheduledFor);
        });

        modelBuilder.Entity<VisitNote>(e =>
        {
            e.ToTable("visit_notes");
            e.HasKey(v => v.Id);
            e.HasOne(v => v.Appointment).WithMany().HasForeignKey(v => v.AppointmentId);
            e.Property(v => v.Summary).HasMaxLength(2000).IsRequired();
            e.Property(v => v.Plan).HasMaxLength(2000);
            e.Property(v => v.AuthorEmail).HasMaxLength(200).IsRequired();
            // One visit note per appointment; edits create new versions.
            e.HasIndex(v => v.AppointmentId).IsUnique();
        });

        modelBuilder.Entity<WaitlistEntry>(e =>
        {
            e.ToTable("waitlist_entries");
            e.HasKey(w => w.Id);
            e.HasOne(w => w.Patient).WithMany().HasForeignKey(w => w.PatientId);
            e.HasOne(w => w.Doctor).WithMany().HasForeignKey(w => w.DoctorId);
            e.HasOne(w => w.OfferedSlot).WithMany().HasForeignKey(w => w.OfferedSlotId);
            e.Property(w => w.Status).HasConversion<string>().HasMaxLength(24);
            e.Property(w => w.Note).HasMaxLength(500);
            e.Property(w => w.CreatedBy).HasMaxLength(200).IsRequired();
            // FIFO promotion scan: earliest Waiting entry per doctor.
            e.HasIndex(w => new { w.DoctorId, w.Status, w.CreatedAt });
            e.HasIndex(w => new { w.PatientId, w.Status });
        });

        modelBuilder.Entity<AuditEntry>(e =>
        {
            e.ToTable("audit_entries");
            e.HasKey(a => a.Id);
            e.HasIndex(a => new { a.EntityType, a.EntityId, a.CreatedAt });
        });
    }
}
