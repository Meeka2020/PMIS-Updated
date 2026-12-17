using System.ComponentModel.DataAnnotations;

namespace PMIS.Models;

public class LoginForm
{
    [Required]
    public string Username { get; set; } = "";

    [Required, DataType(DataType.Password)]
    public string Password { get; set; } = "";

    public string? ReturnUrl { get; set; }
}

public class PasswordForm
{
    [Required, DataType(DataType.Password), Display(Name = "Current password")]
    public string CurrentPassword { get; set; } = "";

    [Required, DataType(DataType.Password), Display(Name = "New password")]
    public string NewPassword { get; set; } = "";

    [Required, DataType(DataType.Password), Compare(nameof(NewPassword)), Display(Name = "Confirm new password")]
    public string ConfirmPassword { get; set; } = "";
}

public class ResetPasswordForm
{
    [Required, DataType(DataType.Password), Display(Name = "New temporary password")]
    public string Password { get; set; } = "";

    [Required, DataType(DataType.Password), Compare(nameof(Password)), Display(Name = "Confirm temporary password")]
    public string ConfirmPassword { get; set; } = "";
}

public class EditUserForm
{
    [StringLength(150), Display(Name = "Full name")]
    public string? FullName { get; set; }

    [Required, StringLength(100)]
    public string Username { get; set; } = "";

    [EmailAddress, StringLength(256)]
    public string? Email { get; set; }

    [EnumDataType(typeof(PersonnelType)), Display(Name = "Personnel type")]
    public PersonnelType? PersonnelType { get; set; }

    [EnumDataType(typeof(JcfRank)), Display(Name = "JCF rank")]
    public JcfRank? PoliceRank { get; set; }

    [StringLength(50), Display(Name = "Personnel number")]
    public string? PersonnelNumber { get; set; }

    [Required, Display(Name = "PMIS role")]
    public string RoleName { get; set; } = "";

    [StringLength(150), Display(Name = "Formation")]
    public string? Division { get; set; }

    [Required]
    public string? Version { get; set; }
}

public class NewUserForm
{
    [Required, StringLength(150), Display(Name = "Full name")]
    public string? FullName { get; set; }

    [Required, StringLength(100)]
    public string Username { get; set; } = "";

    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Choose a formation."), StringLength(150), Display(Name = "Formation")]
    public string? Division { get; set; }

    [Required, EnumDataType(typeof(PersonnelType)), Display(Name = "Personnel type")]
    public PersonnelType? PersonnelType { get; set; }

    [EnumDataType(typeof(JcfRank)), Display(Name = "JCF rank")]
    public JcfRank? PoliceRank { get; set; }

    [Required, StringLength(50), Display(Name = "Personnel number")]
    public string? PersonnelNumber { get; set; }

    [Required, Display(Name = "PMIS role")]
    public string RoleName { get; set; } = "";

    [Required, DataType(DataType.Password), Display(Name = "Temporary password")]
    public string Password { get; set; } = "";
}
