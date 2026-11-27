using System.Text.RegularExpressions;

namespace Cheque.Core;

// A person's profile. Their sign-in name and role come from the key file and do not change here.
public class UserProfile
{
    public string UserName { get; set; } = "";
    public string? JobTitle { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public byte[]? Photo { get; set; }          // a small JPEG made by the program, or null
}

public static class ProfileRules
{
    public const int PhotoSize = 256;            // pixels, square
    public const int MaxPhotoBytes = 200_000;    // a 256 x 256 JPEG is normally 15-30 KB

    private static readonly Regex EmailPattern = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);
    private static readonly Regex PhonePattern = new(@"^\+?[0-9 ()\-]{7,20}$", RegexOptions.Compiled);

    // Trims the fields; empty ones become null
    public static void Clean(UserProfile p)
    {
        static string? C(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        p.JobTitle = C(p.JobTitle);
        p.Email = C(p.Email)?.ToLowerInvariant();
        p.Phone = C(p.Phone);
        if (p.Photo is { Length: 0 }) p.Photo = null;
    }

    // What is wrong, in words for the person, or null if all is well
    public static string? Problem(UserProfile p)
    {
        if (p.JobTitle?.Length > 60) return "The job title is too long (60 letters at most).";
        if (p.Email != null && (p.Email.Length > 100 || !EmailPattern.IsMatch(p.Email)))
            return "The email address does not look right. Example: nimal@company.lk";
        if (p.Phone != null && !PhonePattern.IsMatch(p.Phone))
            return "The phone number does not look right. Use digits, for example 077 123 4567.";
        if (p.Photo?.Length > MaxPhotoBytes) return "The photo is too large. Please choose another picture.";
        return null;
    }

    public static string? DisplayNameProblem(string? name)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0) return "Please enter the name.";
        if (n.Length > 60) return "The name is too long (60 letters at most).";
        return null;
    }
}
