using Microsoft.AspNetCore.Mvc;

namespace PMIS.Controllers;

public class PMISProjectsController : Controller
{
    public IActionResult Index() => RedirectToAction("Index", "Projects");
    [Microsoft.AspNetCore.Authorization.Authorize(Roles = PMIS.Models.Role.DepartmentManagers)]
    public IActionResult Create() => RedirectToAction("Create", "Projects");
    public IActionResult Edit(int id) => RedirectToAction("Edit", "Projects", new { id });
    public IActionResult Details(int id, string? view) => RedirectToAction("Details", "Projects", new { id, view });
}
