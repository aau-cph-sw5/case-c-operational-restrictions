using Backend.Models.Enums;

namespace Backend.Models.Entities;

public class RequiresSignature
{
    public Guid Id { get; set; }
    public Guid OperationalRestrictionId { get; set; }
    public Guid SigneeId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? OpenedAt { get; set; }
    public RequiresSignatureStatus RequiresSignatureStatus { get; set; }
    public virtual OperationalRestriction? OperationalRestriction { get; set; }
    public virtual User? Signee { get; set; }
}
