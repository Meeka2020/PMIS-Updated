using System.ComponentModel.DataAnnotations;

namespace PMIS.Models;

public class InventoryResourceForm
{
    [Required, StringLength(120), Display(Name = "Resource name")]
    public string Name { get; set; } = "";

    [Required, StringLength(80)]
    public string Category { get; set; } = "";

    [Required, StringLength(100)]
    public string Location { get; set; } = "HQ";

    [Range(0, 1_000_000), Display(Name = "Opening quantity received")]
    public int OpeningQuantity { get; set; }

    [StringLength(300), Display(Name = "Opening receipt reference or note")]
    public string? OpeningReceiptNote { get; set; }
}

public class StockReceiptForm
{
    [Range(1, int.MaxValue), Display(Name = "Resource")]
    public int ResourceId { get; set; }

    [Range(1, 1_000_000), Display(Name = "Quantity received")]
    public int Quantity { get; set; } = 1;

    [StringLength(300), Display(Name = "Receipt reference or note")]
    public string? Note { get; set; }
}

public class StockAdjustmentForm
{
    public static IReadOnlyList<string> Reasons { get; } =
        ["Physical count correction", "Stock ran out", "Stock replenished", "Damaged stock", "Lost or missing stock", "Inventory entry correction"];

    [Required, Range(0, int.MaxValue), Display(Name = "New available quantity")]
    public int? Available { get; set; }

    [Required, Range(0, int.MaxValue)]
    public int? ExpectedAvailable { get; set; }

    [Required, Display(Name = "Reason for adjustment")]
    public string Reason { get; set; } = "";
}

public class ResourceRequestForm
{
    [StringLength(150)]
    public string? Formation { get; set; }

    [Range(1, int.MaxValue), Display(Name = "Resource")]
    public int ResourceId { get; set; }

    [Range(1, int.MaxValue), Display(Name = "Project")]
    public int ProjectId { get; set; }

    [Range(1, 1_000_000)]
    public int Quantity { get; set; } = 1;

    [Required, EnumDataType(typeof(ResourceAllocationType)), Display(Name = "Allocation type")]
    public ResourceAllocationType? AllocationType { get; set; }

    [DataType(DataType.Date), Display(Name = "Return due date")]
    public DateOnly? ReturnDueDate { get; set; }

    [Required, StringLength(1000)]
    public string Purpose { get; set; } = "";
}

public record InventoryViewModel(
    IReadOnlyList<InventoryResource> Items,
    int MatchingItemCount,
    IReadOnlyList<string> Locations,
    IReadOnlyList<string> Categories,
    IReadOnlyList<Project> Projects,
    IReadOnlyList<StockMovement> RecentMovements,
    long TotalStock, long Available,
    IReadOnlyDictionary<int, (long Permanent, long Temporary)> UnitsByResource,
    IReadOnlyList<(string Formation, long Units)> FormationStock,
    IReadOnlyList<ResourceRequest> RecentRequests, int ReturnsDue, int PendingRequests,
    long TemporaryUnits, long PermanentUnits);

public record StockHistoryRow(StockMovement Movement, string From, string To);


public record StockHistoryViewModel(
    IReadOnlyList<StockHistoryRow> Rows,
    IReadOnlyList<string> Locations,
    IReadOnlyList<string> Destinations,
    IReadOnlyList<Project> Projects,
    DateOnly? FromDate, DateOnly? ToDate, string? Location, string? MoveTo, int? ProjectId);
