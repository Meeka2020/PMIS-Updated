using Microsoft.AspNetCore.Identity;
using System.ComponentModel.DataAnnotations;

namespace PMIS.Models;

public enum PersonnelType
{
    Civilian = 1,
    [Display(Name = "Police Officer")]
    PoliceOfficer = 2
}

public enum JcfRank
{
    Constable = 1,
    Corporal = 2,
    Sergeant = 3,
    Inspector = 4,
    [Display(Name = "Assistant Superintendent of Police")]
    AssistantSuperintendent = 5,
    [Display(Name = "Deputy Superintendent of Police")]
    DeputySuperintendent = 6,
    [Display(Name = "Superintendent of Police")]
    Superintendent = 7,
    [Display(Name = "Senior Superintendent of Police")]
    SeniorSuperintendent = 8,
    [Display(Name = "Assistant Commissioner of Police")]
    AssistantCommissioner = 9,
    [Display(Name = "Deputy Commissioner of Police")]
    DeputyCommissioner = 10,
    [Display(Name = "Commissioner of Police")]
    Commissioner = 11
}

public class User : IdentityUser<int>
{
    [MaxLength(150)]
    public string? Division { get; set; }
    public PersonnelType? PersonnelType { get; set; }
    public JcfRank? PoliceRank { get; set; }
    [MaxLength(50)]
    public string? PersonnelNumber { get; set; }
    [MaxLength(150)]
    public string? FullName { get; set; }

    public string DisplayName => string.IsNullOrWhiteSpace(FullName) ? UserName ?? $"Account {Id}" : FullName;

    public string AssignmentLabel
    {
        get
        {
            if (string.IsNullOrWhiteSpace(PersonnelNumber))
                return string.IsNullOrWhiteSpace(FullName) ? DisplayName : $"{DisplayName} ({UserName})";
            if (PersonnelType == PMIS.Models.PersonnelType.Civilian)
                return $"{DisplayName} Emp# {PersonnelNumber}";
            var label = PersonnelType switch
            {
                PMIS.Models.PersonnelType.PoliceOfficer => "Regulation no.",
                _ => "Personnel no."
            };
            return $"{DisplayName} ({label} {PersonnelNumber})";
        }
    }

    public bool MustChangePassword { get; set; } = true;
    public bool IsDeactivated { get; set; }
}
