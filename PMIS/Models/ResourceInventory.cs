using System.ComponentModel.DataAnnotations;

namespace PMIS.Models;

public class InventoryResource
{
    public int Id { get; set; }
    [MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(80)] public string Category { get; set; } = "";
    [MaxLength(100)] public string Location { get; set; } = "";
    [MaxLength(100)] public string Department { get; set; } = "";
    public int Stock { get; set; }
    public int Allocated { get; set; }
    public int InUse { get; set; }
    public int Available => Stock - Allocated - InUse;
}

public enum ResourceRequestStatus { Pending, Approved, Rejected, Issued, Returned, Cancelled }
public enum ResourceAllocationType { Temporary, Permanent }
public enum StockMovementType { Receipt, Allocation, Issue, Return, Release, AdjustmentIncrease, AdjustmentDecrease }

public class ResourceRequest
{
    public int Id { get; set; }
    public int ResourceId { get; set; }
    public InventoryResource Resource { get; set; } = null!;
    public int ProjectId { get; set; }
    public Project Project { get; set; } = null!;
    public int RequestedById { get; set; }
    public User RequestedBy { get; set; } = null!;
    [MaxLength(150)] public string? ManagerName { get; set; }
    public PersonnelType? ManagerPersonnelType { get; set; }
    [MaxLength(50)] public string? ManagerPersonnelNumber { get; set; }
    public int Quantity { get; set; }
    [MaxLength(1000)] public string Purpose { get; set; } = "";
    public ResourceRequestStatus Status { get; set; }
    public string StatusLabel => Status switch
    {
        ResourceRequestStatus.Approved or ResourceRequestStatus.Issued =>
            AllocationType == ResourceAllocationType.Permanent ? "Allocated" : "In Use",
        _ => Status.ToString()
    };
    public ResourceAllocationType AllocationType { get; set; }
    public DateOnly? ReturnDueDate { get; set; }
    public DateTime RequestedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class StockMovement
{
    public int Id { get; set; }
    public int ResourceId { get; set; }
    public InventoryResource Resource { get; set; } = null!;
    public int? RequestId { get; set; }
    public ResourceRequest? Request { get; set; }
    public StockMovementType Type { get; set; }
    public string MovementLabel => Type switch
    {
        StockMovementType.AdjustmentIncrease => "Stock adjustment (increase)",
        StockMovementType.AdjustmentDecrease => "Stock adjustment (decrease)",
        _ => Type.ToString()
    };
    public int Quantity { get; set; }
    public DateTime RecordedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
    [MaxLength(300)] public string? Note { get; set; }
}
