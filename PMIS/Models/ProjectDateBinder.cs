using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace PMIS.Models;

public sealed class ProjectDateBinder : IModelBinder
{
    private static readonly string[] Formats = ["d/M/yyyy", "yyyy-MM-dd"];

    public Task BindModelAsync(ModelBindingContext context)
    {
        var value = context.ValueProvider.GetValue(context.ModelName);
        if (value == ValueProviderResult.None) return Task.CompletedTask;

        context.ModelState.SetModelValue(context.ModelName, value);
        if (DateTime.TryParseExact(value.FirstValue?.Trim(), Formats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date))
            context.Result = (Nullable.GetUnderlyingType(context.ModelType) ?? context.ModelType) == typeof(DateOnly)
                ? ModelBindingResult.Success(DateOnly.FromDateTime(date))
                : ModelBindingResult.Success(date);
        else
            context.ModelState.TryAddModelError(context.ModelName, "Enter a valid date in DD/MM/YYYY format.");

        return Task.CompletedTask;
    }
}
