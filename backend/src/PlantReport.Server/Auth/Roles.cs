namespace PlantReport.Server.Auth;

public static class Roles
{
    public const string Admin = "Admin";
    public const string Viewer = "Viewer";
    public static readonly string[] All = [Admin, Viewer];
    public static bool IsValid(string role) => All.Contains(role);
}
