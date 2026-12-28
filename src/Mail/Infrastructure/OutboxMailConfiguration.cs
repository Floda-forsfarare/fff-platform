using Fff.Platform.Mail.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fff.Platform.Mail.Infrastructure;

public sealed class OutboxMailConfiguration : IEntityTypeConfiguration<OutboxMail>
{
    public void Configure(EntityTypeBuilder<OutboxMail> mail)
    {
        mail.ToTable("outbox_mail");
        mail.Property(m => m.Id).ValueGeneratedNever();
        mail.Property(m => m.Status).HasConversion<string>();
        mail.Property(m => m.Payload).HasColumnType("jsonb");
        mail.HasIndex(m => m.NextAttemptAt).HasDatabaseName("outbox_mail_due").HasFilter("status in ('Pending', 'Sending')");
    }
}
