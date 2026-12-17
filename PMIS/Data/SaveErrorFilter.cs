using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;

namespace PMIS.Data;

public class SaveErrorFilter(ILogger<SaveErrorFilter> logger) : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (!HttpMethods.IsPost(context.HttpContext.Request.Method))
            return;

        var response = context.Exception switch
        {
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict,
                "The record changed or was deleted. Reopen the record before submitting your changes again."),
            DbUpdateException or SqlException => (StatusCodes.Status503ServiceUnavailable,
                "PMIS could not confirm the save. Reopen the page and check the record before retrying."),
            _ => (0, "")
        };
        if (response.Item1 == 0)
            return;

        logger.LogWarning(context.Exception, "PMIS request could not be saved");
        context.Result = new ViewResult
        {
            ViewName = "SaveError",
            StatusCode = response.Item1,
            ViewData = new Microsoft.AspNetCore.Mvc.ViewFeatures.ViewDataDictionary<string>(
                new Microsoft.AspNetCore.Mvc.ModelBinding.EmptyModelMetadataProvider(),
                context.ModelState) { Model = response.Item2 }
        };
        context.ExceptionHandled = true;
    }
}
