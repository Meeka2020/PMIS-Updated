using System.ComponentModel.DataAnnotations;

namespace PMIS.Models;

public class ProjectUpdate : IValidatableObject
{
    [ConcurrencyCheck]
    public Guid Version { get; set; } = Guid.NewGuid();

    public int Id { get; set; }
    public int ProjectId { get; set; }
    public int? SubmittedById { get; set; }

    [Display(Name = "Linked task")]
    public int? TaskId { get; set; }

    [Display(Name = "Linked milestone")]
    public int? MilestoneId { get; set; }

    [DataType(DataType.Date), Display(Name = "Date updated")]
    [Microsoft.AspNetCore.Mvc.ModelBinder(BinderType = typeof(ProjectDateBinder))]
    public DateTime UpdatedOn { get; set; }

    [Required, StringLength(4000), Display(Name = "Highlights and completed activities")]
    public string Highlights { get; set; } = "";

    [StringLength(4000), Display(Name = "Key risks")]
    public string? Risks { get; set; }

    [StringLength(4000), Display(Name = "Next steps")]
    public string? NextSteps { get; set; }

    [StringLength(4000), Display(Name = "Key issues")]
    public string? Issues { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (UpdatedOn == default)
            yield return new ValidationResult("Provide the date of this update.", [nameof(UpdatedOn)]);
    }
}
