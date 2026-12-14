using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

namespace CoffeePeek.Account.Persistence.Newsletter;

// Deliberately no user FK: the cleanup obligation must survive hard deletion.
// No email, profile, or message body is stored here.
[Index(nameof(ContactId), IsUnique = true)]
[Index(nameof(NextAttemptUtc))]
public sealed class NewsletterMembership
{
    [Key]
    public Guid AccountId { get; init; }
    public Guid Revision { get; init; }
    public Guid SegmentId { get; init; }
    public Guid? ContactId { get; set; }
    public bool Active { get; set; }
    public bool Removing { get; set; }
    public int Failures { get; set; }
    public DateTime NextAttemptUtc { get; set; }
}
