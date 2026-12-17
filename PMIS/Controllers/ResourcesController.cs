using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PMIS.Data;
using PMIS.Models;
using PMIS.Repositories;

namespace PMIS.Controllers;

[Authorize(Roles = Role.ResourceRoles)]
public class ResourcesController(PMISDbContext db, ProjectAccess access, UserManager<User> users) : Controller
{
    [Authorize(Roles = Role.InventoryManagers)]
    public async Task<IActionResult> Index(string? search, string? location, int? projectId, string? category, bool inventoryOnly = false, bool availableOnly = false)
    {
        var inventory = db.InventoryResources.AsNoTracking();
        var locations = await inventory.Select(item => item.Location).Distinct().OrderBy(name => name).ToListAsync();
        var categories = await inventory.Select(item => item.Category).Distinct().OrderBy(name => name).ToListAsync();
        var accountId = int.Parse(users.GetUserId(User)!);
        var projects = access.For(User).AsNoTracking();
        var projectList = await projects.OrderBy(project => project.ProjectName).ToListAsync();
        if (!string.IsNullOrWhiteSpace(search))
        {
            search = search.Trim();
            inventory = inventory.Where(item => item.Name.Contains(search) || item.Category.Contains(search));
        }
        if (!string.IsNullOrWhiteSpace(location))
            inventory = inventory.Where(item => item.Location == location);
        if (!string.IsNullOrWhiteSpace(category))
            inventory = inventory.Where(item => item.Category == category);
        var requests = VisibleRequests(accountId).AsNoTracking();
        if (projectId.HasValue)
        {
            requests = requests.Where(request => request.ProjectId == projectId.Value);
            inventory = inventory.Where(item => requests.Any(request => request.ResourceId == item.Id &&
                request.ProjectId == projectId.Value));
        }

        if (availableOnly)
            inventory = inventory.Where(item => item.Stock - item.Allocated - item.InUse > 0);
        var items = await inventory.OrderBy(item => item.Name).ThenBy(item => item.Location).ToListAsync();
        var movements = await db.StockMovements.AsNoTracking().Include(movement => movement.Resource)
            .Where(movement => movement.DeletedAt == null && inventory.Any(item => item.Id == movement.ResourceId))
            .OrderByDescending(movement => movement.RecordedAt).ThenByDescending(movement => movement.Id).Take(4).ToListAsync();

        var issued = requests.Where(request => request.Status == ResourceRequestStatus.Issued);
        var formationStock = await issued.GroupBy(request => request.Project.Division)
            .OrderBy(group => group.Key)
            .Select(group => new { Formation = group.Key, Units = group.Sum(request => (long)request.Quantity) }).ToListAsync();
        var returnsDue = await ReturnsDue(requests).CountAsync();
        var allocationTotals = await ActiveAllocations(requests)
            .GroupBy(request => request.AllocationType)
            .Select(group => new { Type = group.Key, Units = group.Sum(request => (long)request.Quantity) })
            .ToDictionaryAsync(row => row.Type, row => row.Units);
        var pending = await requests.CountAsync(request => request.Status == ResourceRequestStatus.Pending);
        var recentRequests = await requests.Include(request => request.Project).Include(request => request.Resource)
            .OrderByDescending(request => request.RequestedAt).ThenByDescending(request => request.Id).Take(4).ToListAsync();

        ViewData["Category"] = category;
        ViewData["Search"] = search;
        ViewData["Location"] = location;
        ViewData["ProjectId"] = projectId;
        ViewData["InventoryOnly"] = inventoryOnly;
        ViewData["AvailableOnly"] = availableOnly;
        var visibleItems = inventoryOnly ? items : items.OrderByDescending(item => item.Id).ToList();
        var visibleResourceIds = visibleItems.Select(item => item.Id).ToArray();
        var unitsByResource = await ActiveAllocations(db.ResourceRequests.AsNoTracking())
            .Where(request => visibleResourceIds.Contains(request.ResourceId))
            .GroupBy(request => request.ResourceId)
            .Select(group => new
            {
                ResourceId = group.Key,
                Permanent = group.Sum(request => request.AllocationType == ResourceAllocationType.Permanent ? (long)request.Quantity : 0L),
                Temporary = group.Sum(request => request.AllocationType == ResourceAllocationType.Temporary ? (long)request.Quantity : 0L)
            }).ToDictionaryAsync(row => row.ResourceId, row => (row.Permanent, row.Temporary));
        return View(new InventoryViewModel(visibleItems, items.Count, locations, categories, projectList, movements,
            items.Sum(item => (long)item.Stock), items.Sum(item => (long)item.Available),
            unitsByResource,
            formationStock.Select(row => (row.Formation, row.Units)).ToArray(), recentRequests, returnsDue, pending,
            allocationTotals.GetValueOrDefault(ResourceAllocationType.Temporary),
            allocationTotals.GetValueOrDefault(ResourceAllocationType.Permanent)));
    }

    [Authorize(Roles = Role.InventoryManagers)]
    public async Task<IActionResult> Movements(bool receipts = false, DateOnly? fromDate = null, DateOnly? toDate = null,
        string? location = null, string? moveTo = null, int? projectId = null, StockMovementType? movementType = null, int page = 1)
    {
        ViewData["Receipts"] = receipts;
        var requests = VisibleRequests(int.Parse(users.GetUserId(User)!));
        var movements = db.StockMovements.AsNoTracking()
            .Where(movement => movement.RequestId == null || requests.Any(request => request.Id == movement.RequestId))
            .Include(movement => movement.Resource).Include(movement => movement.Request).ThenInclude(request => request!.Project)
            .AsQueryable();
        if (receipts)
            movements = movements.Where(movement => movement.Type == StockMovementType.Receipt);
        var stockRoutes = movements.Select(movement => new
        {
            Movement = movement,
            From = movement.Type == StockMovementType.Receipt ? "Supplier not recorded"
                : movement.Type == StockMovementType.Return && movement.Request != null
                    ? movement.Request.Project.Division : movement.Resource.Location,
            To = movement.Type == StockMovementType.Issue && movement.Request != null
                ? movement.Request.Project.Division : movement.Resource.Location
        });
        var locations = await movements.Select(movement => movement.Resource.Location).Distinct().OrderBy(value => value).ToListAsync();
        var destinations = await stockRoutes.Select(row => row.To).Distinct().OrderBy(value => value).ToListAsync();
        var projects = await access.For(User).AsNoTracking()
            .Where(project => movements.Any(movement => movement.Request != null && movement.Request.ProjectId == project.ProjectID))
            .OrderBy(project => project.ProjectName).ToListAsync();

        if (fromDate is { } start)
        {
            var startTime = JamaicaTime.UtcStartOfDay(start);
            stockRoutes = stockRoutes.Where(row => row.Movement.RecordedAt >= startTime);
        }
        if (toDate is { } end && end < DateOnly.MaxValue)
        {
            var endTime = JamaicaTime.UtcStartOfDay(end.AddDays(1));
            stockRoutes = stockRoutes.Where(row => row.Movement.RecordedAt < endTime);
        }
        if (!string.IsNullOrWhiteSpace(location))
            stockRoutes = stockRoutes.Where(row => row.Movement.Resource.Location == location);
        if (!string.IsNullOrWhiteSpace(moveTo))
            stockRoutes = stockRoutes.Where(row => row.To == moveTo);
        if (projectId.HasValue)
            stockRoutes = stockRoutes.Where(row => row.Movement.Request != null && row.Movement.Request.ProjectId == projectId.Value);
        if (!receipts && movementType.HasValue)
            stockRoutes = stockRoutes.Where(row => row.Movement.Type == movementType.Value);
        if (fromDate > toDate)
            ModelState.AddModelError("", "The end date must be on or after the start date.");
        var pagination = new ListPagination(page, ModelState.IsValid ? await stockRoutes.CountAsync() : 0, 8,
            nameof(Movements), "stock movements", new()
            {
                ["receipts"] = receipts ? "true" : null, ["fromDate"] = fromDate?.ToString("yyyy-MM-dd"),
                ["toDate"] = toDate?.ToString("yyyy-MM-dd"), ["location"] = location, ["moveTo"] = moveTo,
                ["projectId"] = projectId?.ToString(), ["movementType"] = movementType?.ToString()
            });
        ViewData["Pagination"] = pagination;
        var rows = ModelState.IsValid
            ? await stockRoutes.OrderByDescending(row => row.Movement.RecordedAt).ThenByDescending(row => row.Movement.Id)
                .Skip(pagination.Offset).Take(pagination.PageSize)
                .Select(row => new StockHistoryRow(row.Movement, row.From, row.To)).ToListAsync()
            : [];
        return View(new StockHistoryViewModel(rows, locations, destinations, projects, fromDate, toDate, location, moveTo, projectId));
    }

    public async Task<IActionResult> Requests(bool returns = false, string? filter = null, int? projectId = null,
        string? search = null, string? location = null, ResourceAllocationType? allocationType = null,
        ResourceRequestStatus? status = null, DateOnly? fromDate = null, DateOnly? toDate = null, int page = 1)
    {
        var accountId = int.Parse(users.GetUserId(User)!);
        ViewData["Returns"] = returns || filter == "due";
        ViewData["RequestFilterTitle"] = filter switch
        {
            "temporary" => "Temporary Allocations",
            "permanent" => "Permanent Allocations",
            "due" => "Returns Due",
            "pending" => "Pending Requests",
            _ => null
        };
        var visible = VisibleRequests(accountId).AsNoTracking();
        if (returns)
            visible = visible.Where(request => request.Status == ResourceRequestStatus.Issued &&
                request.AllocationType == ResourceAllocationType.Temporary);
        visible = filter switch
        {
            "temporary" => ActiveAllocations(visible).Where(request => request.AllocationType == ResourceAllocationType.Temporary),
            "permanent" => ActiveAllocations(visible).Where(request => request.AllocationType == ResourceAllocationType.Permanent),
            "due" => ReturnsDue(visible),
            "pending" => visible.Where(request => request.Status == ResourceRequestStatus.Pending),
            _ => visible
        };
        ViewData["RequestProjects"] = await visible.Select(request => new { request.ProjectId, request.Project.ProjectName })
            .Distinct().OrderBy(project => project.ProjectName).ThenBy(project => project.ProjectId)
            .Select(project => new SelectListItem(project.ProjectName, project.ProjectId.ToString())).ToListAsync();
        ViewData["RequestLocations"] = await visible.Select(request => request.Resource.Location)
            .Distinct().OrderBy(value => value).ToListAsync();
        if (projectId.HasValue)
            visible = visible.Where(request => request.ProjectId == projectId.Value);
        if (!string.IsNullOrWhiteSpace(search))
        {
            search = search.Trim();
            visible = visible.Where(request => request.Resource.Name.Contains(search));
        }
        if (!string.IsNullOrWhiteSpace(location))
            visible = visible.Where(request => request.Resource.Location == location);
        if (allocationType.HasValue)
            visible = visible.Where(request => request.AllocationType == allocationType.Value);
        if (status.HasValue)
            visible = visible.Where(request => request.Status == status.Value);
        if (fromDate is { } start)
        {
            var startTime = JamaicaTime.UtcStartOfDay(start);
            visible = visible.Where(request => request.UpdatedAt >= startTime);
        }
        if (toDate is { } end && end < DateOnly.MaxValue)
        {
            var endTime = JamaicaTime.UtcStartOfDay(end.AddDays(1));
            visible = visible.Where(request => request.UpdatedAt < endTime);
        }
        if (fromDate > toDate)
            ModelState.AddModelError("", "The end date must be on or after the start date.");
        var pagination = new ListPagination(page, ModelState.IsValid ? await visible.CountAsync() : 0, 8, nameof(Requests),
            returns || filter == "due" ? "returns" : "requests", new()
            {
                ["returns"] = returns ? "true" : null, ["filter"] = filter, ["projectId"] = projectId?.ToString(),
                ["search"] = search, ["location"] = location, ["allocationType"] = allocationType?.ToString(),
                ["status"] = status?.ToString(), ["fromDate"] = fromDate?.ToString("yyyy-MM-dd"),
                ["toDate"] = toDate?.ToString("yyyy-MM-dd")
            });
        ViewData["Pagination"] = pagination;
        var requests = !ModelState.IsValid ? [] : await visible
            .Include(request => request.Resource).Include(request => request.Project).Include(request => request.RequestedBy)
            .OrderBy(request => request.Id)
            .Skip(pagination.Offset).Take(pagination.PageSize).ToListAsync();
        var requestIds = requests.Select(request => request.Id).ToArray();
        ViewData["ReversedRequests"] = (await db.StockMovements.AsNoTracking()
            .Where(movement => movement.RequestId.HasValue && requestIds.Contains(movement.RequestId.Value) &&
                movement.DeletedAt != null && db.ResourceRequests.Any(request =>
                    request.Id == movement.RequestId && request.UpdatedAt == movement.DeletedAt))
            .Select(movement => movement.RequestId!.Value).ToListAsync()).ToHashSet();
        return View(requests);
    }

    private static IQueryable<ResourceRequest> ActiveAllocations(IQueryable<ResourceRequest> requests) =>
        requests.Where(request => request.Status == ResourceRequestStatus.Approved || request.Status == ResourceRequestStatus.Issued);

    private static IQueryable<ResourceRequest> ReturnsDue(IQueryable<ResourceRequest> requests)
    {
        var today = JamaicaTime.FromUtc(DateTime.UtcNow).Date;
        var dueDate = DateOnly.FromDateTime(today);
        return requests.Where(request => request.Status == ResourceRequestStatus.Issued &&
            request.AllocationType == ResourceAllocationType.Temporary &&
            (request.ReturnDueDate.HasValue ? request.ReturnDueDate.Value <= dueDate : request.Project.EndDate < today));
    }

    [HttpPost, Authorize(Roles = Role.InventoryManagers)]
    public async Task<IActionResult> SetReceiptDeleted(int id, bool deleted, bool receipts = false)
    {
        var query = db.StockMovements.Where(item => item.Id == id && item.RequestId == null &&
            (item.Type == StockMovementType.Receipt || item.Type == StockMovementType.AdjustmentIncrease ||
             item.Type == StockMovementType.AdjustmentDecrease));
        var receipt = await query.AsNoTracking().SingleOrDefaultAsync();
        if (receipt == null)
            return NotFound();

        if (receipt.DeletedAt.HasValue == deleted)
            return RedirectToAction(nameof(Movements), new { receipts });

        await using var transaction = await db.Database.BeginTransactionAsync();
        var stock = db.InventoryResources.Where(item => item.Id == receipt.ResourceId);
        var quantity = receipt.Quantity;
        var originalDelta = receipt.Type == StockMovementType.AdjustmentDecrease ? -quantity : quantity;
        var delta = deleted ? -originalDelta : originalDelta;
        stock = delta < 0
            ? stock.Where(item => item.Stock - item.Allocated - item.InUse >= quantity)
            : stock.Where(item => item.Stock <= int.MaxValue - quantity);

        var adjusted = await stock.ExecuteUpdateAsync(update => update.SetProperty(item => item.Stock, item => item.Stock + delta));
        if (adjusted != 1)
        {
            TempData["Error"] = delta < 0
                ? "This change would remove more units than are available."
                : "This change would exceed the stock limit.";
            return RedirectToAction(nameof(Movements), new { receipts });
        }

        DateTime? deletedAt = deleted ? DateTime.UtcNow : null;
        var changed = await query.Where(item => item.DeletedAt == receipt.DeletedAt)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.DeletedAt, deletedAt));
        if (changed != 1)
        {
            TempData["Error"] = "The movement changed. Review its current status before trying again.";
            return RedirectToAction(nameof(Movements), new { receipts });
        }

        await transaction.CommitAsync();
        TempData["Notice"] = deleted ? "Movement deleted and stock adjusted." : "Movement restored and stock adjusted.";
        return RedirectToAction(nameof(Movements), new { receipts });
    }

    [HttpPost, Authorize(Roles = Role.InventoryManagers)]
    public async Task<IActionResult> DeleteRequestMovement(int id)
    {
        var requests = VisibleRequests(int.Parse(users.GetUserId(User)!));
        var movement = await db.StockMovements.AsNoTracking().SingleOrDefaultAsync(item =>
            item.Id == id && item.DeletedAt == null && requests.Any(request => request.Id == item.RequestId));
        if (movement?.RequestId is not int requestId) return NotFound();
        var transition = movement.Type switch
        {
            StockMovementType.Allocation => (ResourceRequestStatus.Approved, ResourceRequestStatus.Pending),
            StockMovementType.Issue => (ResourceRequestStatus.Issued, ResourceRequestStatus.Approved),
            StockMovementType.Return => (ResourceRequestStatus.Returned, ResourceRequestStatus.Issued),
            StockMovementType.Release => (ResourceRequestStatus.Cancelled, ResourceRequestStatus.Approved),
            _ => ((ResourceRequestStatus, ResourceRequestStatus)?)null
        };
        if (transition is not { } states) return BadRequest();

        IActionResult Blocked(string message)
        {
            TempData["Error"] = message;
            return RedirectToAction(nameof(Movements));
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        var now = DateTime.UtcNow;
        var requestChanged = await requests.Where(request => request.Id == requestId && request.Status == states.Item1 &&
                request.ResourceId == movement.ResourceId && request.Quantity == movement.Quantity &&
                !db.StockMovements.Any(later => later.RequestId == requestId && later.Id > id && later.DeletedAt == null))
            .ExecuteUpdateAsync(update => update.SetProperty(request => request.Status, states.Item2)
                .SetProperty(request => request.UpdatedAt, now));
        if (requestChanged != 1)
            return Blocked("Delete the latest active movement for this request first.");

        var quantity = movement.Quantity;
        var stock = db.InventoryResources.Where(item => item.Id == movement.ResourceId);
        var adjusted = movement.Type switch
        {
            StockMovementType.Allocation => await stock.Where(item => item.Allocated >= quantity)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.Allocated, item => item.Allocated - quantity)),
            StockMovementType.Issue => await stock.Where(item => item.InUse >= quantity)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.InUse, item => item.InUse - quantity)
                    .SetProperty(item => item.Allocated, item => item.Allocated + quantity)),
            StockMovementType.Return => await stock.Where(item => item.Stock - item.Allocated - item.InUse >= quantity)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.InUse, item => item.InUse + quantity)),
            _ => await stock.Where(item => item.Stock - item.Allocated - item.InUse >= quantity)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.Allocated, item => item.Allocated + quantity))
        };
        if (adjusted != 1)
            return Blocked("Current stock quantities do not allow this movement to be reversed.");
        var deleted = await db.StockMovements.Where(item => item.Id == id && item.DeletedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.DeletedAt, (DateTime?)now));
        if (deleted != 1)
            return Blocked("The movement changed. Refresh Stock History before trying again.");

        await transaction.CommitAsync();
        TempData["Notice"] = "Movement deleted. The request and stock quantities were updated.";
        return RedirectToAction(nameof(Movements));
    }

    [HttpGet, Authorize(Roles = Role.InventoryManagers)]
    public Task<IActionResult> Create(int? resourceId = null) =>
        ResourceEntry(new InventoryResourceForm(), new StockReceiptForm { ResourceId = resourceId.GetValueOrDefault() });

    [HttpPost, Authorize(Roles = Role.InventoryManagers)]
    public async Task<IActionResult> Create(InventoryResourceForm form)
    {
        if (!ModelState.IsValid)
            return await ResourceEntry(form, new StockReceiptForm());

        var resource = new InventoryResource
        {
            Name = form.Name.Trim(),
            Category = form.Category.Trim(),
            Location = form.Location.Trim(),
            Stock = form.OpeningQuantity
        };
        db.InventoryResources.Add(resource);
        if (form.OpeningQuantity > 0)
            db.StockMovements.Add(new StockMovement
            {
                Resource = resource,
                Type = StockMovementType.Receipt,
                Quantity = form.OpeningQuantity,
                RecordedAt = DateTime.UtcNow,
                Note = form.OpeningReceiptNote?.Trim()
            });
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            ModelState.AddModelError(nameof(form.Name), "This resource already exists at the selected location.");
            return await ResourceEntry(form, new StockReceiptForm());
        }

        TempData["Notice"] = form.OpeningQuantity > 0 ? "Resource added and opening receipt recorded." : "Resource added.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet, Authorize(Roles = Role.InventoryManagers)]
    public IActionResult Receipt(int? resourceId) =>
        RedirectToAction(nameof(Create), null, new { resourceId }, "record-receipt");

    [HttpPost, Authorize(Roles = Role.InventoryManagers)]
    public async Task<IActionResult> Receipt(StockReceiptForm form)
    {
        if (ModelState.IsValid)
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var changed = await db.InventoryResources.Where(item => item.Id == form.ResourceId &&
                    item.Stock <= int.MaxValue - form.Quantity)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.Stock, item => item.Stock + form.Quantity));
            if (changed == 1)
            {
                db.StockMovements.Add(new StockMovement
                {
                    ResourceId = form.ResourceId,
                    Type = StockMovementType.Receipt,
                    Quantity = form.Quantity,
                    RecordedAt = DateTime.UtcNow,
                    Note = form.Note?.Trim()
                });
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
                TempData["Notice"] = "Stock receipt recorded.";
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddModelError(nameof(form.ResourceId), "This resource is unavailable or the receipt would exceed its stock limit.");
        }

        return await ResourceEntry(new InventoryResourceForm(), form, receiptSubmitted: true);
    }

    private async Task<IActionResult> ResourceEntry(InventoryResourceForm resource, StockReceiptForm receipt, bool receiptSubmitted = false)
    {
        await LoadResourceOptions();
        ViewData["StockReceipt"] = receipt;
        ViewData["ReceiptSubmitted"] = receiptSubmitted;
        return View(nameof(Create), resource);
    }

    [HttpGet, Authorize(Roles = Role.InventoryManagers)]
    public async Task<IActionResult> AdjustStock(int id)
    {
        var resource = await db.InventoryResources.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id);
        if (resource is null) return NotFound();
        ViewData["Resource"] = resource;
        return View(new StockAdjustmentForm { Available = resource.Available, ExpectedAvailable = resource.Available });
    }

    [HttpPost, Authorize(Roles = Role.InventoryManagers)]
    public async Task<IActionResult> AdjustStock(int id, StockAdjustmentForm form)
    {
        var resource = await db.InventoryResources.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id);
        if (resource is null) return NotFound();
        ViewData["Resource"] = resource;
        if (!string.IsNullOrEmpty(form.Reason) && !StockAdjustmentForm.Reasons.Contains(form.Reason))
            ModelState.AddModelError(nameof(form.Reason), "Choose a reason from the list.");
        if (!ModelState.IsValid) return View(form);
        if (form.ExpectedAvailable != resource.Available)
            return Conflict("Available stock changed. Reopen Adjust stock and check the new quantity.");

        var delta = form.Available!.Value - resource.Available;
        if (delta == 0 || Math.Abs(delta) > 1_000_000 || (long)resource.Stock + delta > int.MaxValue)
        {
            ModelState.AddModelError(nameof(form.Available), delta == 0
                ? "Enter a quantity different from the current available quantity."
                : "The adjustment exceeds the inventory limit.");
            return View(form);
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        var changed = await db.InventoryResources.Where(item => item.Id == id && item.Stock == resource.Stock &&
                item.Allocated == resource.Allocated && item.InUse == resource.InUse)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.Stock, resource.Stock + delta));
        if (changed != 1)
            return Conflict("Stock changed while you were editing. Reopen Adjust stock.");
        db.StockMovements.Add(new StockMovement
        {
            ResourceId = id,
            Type = delta > 0 ? StockMovementType.AdjustmentIncrease : StockMovementType.AdjustmentDecrease,
            Quantity = Math.Abs(delta),
            RecordedAt = DateTime.UtcNow,
            Note = $"{form.Reason.Trim()} (Account {users.GetUserId(User)})"
        });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        TempData["Notice"] = "Stock adjusted. The adjustment is recorded in Stock history.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet, Authorize(Roles = Role.Manager)]
    public async Task<IActionResult> NewRequest(int? resourceId, int? projectId)
    {
        var account = await users.GetUserAsync(User);
        if (account is null) return Challenge();
        ViewData["Requester"] = account.AssignmentLabel;
        await LoadResourceOptions(showLocation: false);
        await LoadProjectOptions(account.Id);
        var projects = (IReadOnlyList<Project>)ViewData["Projects"]!;
        return View(new ResourceRequestForm
        {
            ResourceId = resourceId.GetValueOrDefault(), ProjectId = projectId.GetValueOrDefault(),
            Formation = projects.FirstOrDefault(project => project.ProjectID == projectId)?.Division
        });
    }

    [HttpPost, Authorize(Roles = Role.Manager)]
    public async Task<IActionResult> NewRequest(ResourceRequestForm form)
    {
        var account = await users.GetUserAsync(User);
        if (account is null) return Challenge();
        var project = await RequestableProjects(account.Id).SingleOrDefaultAsync(project => project.ProjectID == form.ProjectId &&
                (form.Formation == null || project.Division == form.Formation));
        if (project is null)
            ModelState.AddModelError(nameof(form.ProjectId), "Choose a project you manage within the selected formation.");
        ViewData["Requester"] = account.AssignmentLabel;
        if (!await db.InventoryResources.AnyAsync(item => item.Id == form.ResourceId))
            ModelState.AddModelError(nameof(form.ResourceId), "Choose a resource from the inventory.");
        if (form.AllocationType == ResourceAllocationType.Temporary &&
            (form.ReturnDueDate is not DateOnly due || due < DateOnly.FromDateTime(DateTime.Today)))
            ModelState.AddModelError(nameof(form.ReturnDueDate), "Enter a return due date of today or later.");

        if (!ModelState.IsValid)
        {
            await LoadResourceOptions(showLocation: false);
            await LoadProjectOptions(account.Id);
            return View(form);
        }

        var now = DateTime.UtcNow;
        project!.Version = Guid.NewGuid();
        db.ResourceRequests.Add(new ResourceRequest
        {
            ResourceId = form.ResourceId,
            ProjectId = form.ProjectId,
            RequestedById = account.Id,
            ManagerName = account.DisplayName,
            ManagerPersonnelType = account.PersonnelType,
            ManagerPersonnelNumber = account.PersonnelNumber,
            Quantity = form.Quantity,
            Purpose = form.Purpose.Trim(),
            AllocationType = form.AllocationType!.Value,
            ReturnDueDate = form.AllocationType == ResourceAllocationType.Temporary ? form.ReturnDueDate : null,
            Status = ResourceRequestStatus.Pending,
            RequestedAt = now,
            UpdatedAt = now
        });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Conflict("The project changed. Refresh the request form."); }
        TempData["Notice"] = "Resource request submitted for review.";
        return RedirectToAction(nameof(Requests));
    }

    [HttpPost, Authorize(Roles = Role.InventoryManagers)]
    public async Task<IActionResult> Review(int id, ResourceRequestStatus? next, bool returns = false)
    {
        var accountId = int.Parse(users.GetUserId(User)!);
        var visible = VisibleRequests(accountId);
        var request = await visible.AsNoTracking().SingleOrDefaultAsync(request => request.Id == id);
        if (request == null)
            return NotFound();

        var transition = (request.Status, next) switch
        {
            (ResourceRequestStatus.Pending, ResourceRequestStatus.Approved) => (true, (StockMovementType?)StockMovementType.Allocation),
            (ResourceRequestStatus.Pending, ResourceRequestStatus.Rejected or ResourceRequestStatus.Cancelled) => (true, null),
            (ResourceRequestStatus.Approved, ResourceRequestStatus.Issued) => (true, StockMovementType.Issue),
            (ResourceRequestStatus.Approved, ResourceRequestStatus.Cancelled) => (true, StockMovementType.Release),
            (ResourceRequestStatus.Issued, ResourceRequestStatus.Returned) when request.AllocationType == ResourceAllocationType.Temporary => (true, StockMovementType.Return),
            _ => (false, null)
        };
        if (!transition.Item1 || !next.HasValue)
            return RequestError("This request already changed. Review its current status and try again.");

        var now = DateTime.UtcNow;
        await using var transaction = await db.Database.BeginTransactionAsync();
        var changed = await visible.Where(item => item.Id == id && item.Status == request.Status)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.Status, next.Value)
                .SetProperty(item => item.UpdatedAt, now));
        if (changed != 1)
            return RequestError("This request already changed. Review its current status and try again.");

        if (transition.Item2 is { } movement)
        {
            var quantity = request.Quantity;
            var stock = db.InventoryResources.Where(item => item.Id == request.ResourceId);
            var adjusted = movement switch
            {
                StockMovementType.Allocation => await stock.Where(item => item.Stock - item.Allocated - item.InUse >= quantity)
                    .ExecuteUpdateAsync(update => update.SetProperty(item => item.Allocated, item => item.Allocated + quantity)),
                StockMovementType.Issue => await stock.Where(item => item.Allocated >= quantity)
                    .ExecuteUpdateAsync(update => update.SetProperty(item => item.Allocated, item => item.Allocated - quantity)
                        .SetProperty(item => item.InUse, item => item.InUse + quantity)),
                StockMovementType.Return => await stock.Where(item => item.InUse >= quantity)
                    .ExecuteUpdateAsync(update => update.SetProperty(item => item.InUse, item => item.InUse - quantity)),
                StockMovementType.Release => await stock.Where(item => item.Allocated >= quantity)
                    .ExecuteUpdateAsync(update => update.SetProperty(item => item.Allocated, item => item.Allocated - quantity)),
                _ => throw new InvalidOperationException($"Unsupported request movement: {movement}.")
            };
            if (adjusted != 1)
                return RequestError(movement == StockMovementType.Allocation
                    ? "There is not enough available stock to approve this request. It remains pending."
                    : "The stock totals no longer support this change. Review the inventory and try again.");

            db.StockMovements.Add(new StockMovement
            {
                ResourceId = request.ResourceId, RequestId = id, Quantity = quantity, Type = movement, RecordedAt = now
            });
            await db.SaveChangesAsync();
        }
        await transaction.CommitAsync();
        TempData["Notice"] = $"Request {next.Value.ToString().ToLowerInvariant()}.";
        return RedirectToAction(nameof(Requests), new { returns = returns ? (bool?)true : null });
    }

    private IQueryable<ResourceRequest> VisibleRequests(int accountId)
    {
        var projects = access.For(User);
        var requests = db.ResourceRequests.Where(request => projects.Any(project => project.ProjectID == request.ProjectId));
        return Role.InventoryManagers.Split(',').Any(User.IsInRole)
            ? requests : requests.Where(request => request.RequestedById == accountId);
    }

    private async Task LoadResourceOptions(bool showLocation = true)
    {
        var items = await db.InventoryResources.AsNoTracking().OrderBy(item => item.Name).ThenBy(item => item.Location).ToListAsync();
        ViewData["Resources"] = new SelectList(items.Select(item => new
        {
            item.Id,
            Label = showLocation
                ? $"{item.Name} · {item.Location} ({item.Available} available)"
                : $"{item.Name} ({item.Available} available)"
        }), "Id", "Label");
        ViewData["HasResources"] = items.Count > 0;
    }

    private IQueryable<Project> RequestableProjects(int accountId) =>
        access.InFormation(accountId).Where(project => project.ManagerID == accountId &&
            (project.ProjectStatus == "Active" || project.ProjectStatus == "Upcoming" || project.ProjectStatus == "Delayed"));

    private async Task LoadProjectOptions(int accountId)
    {
        var projects = await RequestableProjects(accountId).AsNoTracking().OrderBy(project => project.ProjectName).ToListAsync();
        ViewData["Projects"] = projects;
        ViewData["HasProjects"] = projects.Count > 0;
    }

    private RedirectToActionResult RequestError(string message)
    {
        TempData["Error"] = message;
        return RedirectToAction(nameof(Requests));
    }
}
