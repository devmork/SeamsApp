namespace SeamsApp.Utilities
{
    /// <summary>
    /// Canonical Identity role names. Keep these lowercase; they are stored in AspNetRoles
    /// and used verbatim by [Authorize(Roles = ...)].
    /// </summary>
    public static class Roles
    {
        public const string SuperAdmin = "super_admin";
        public const string DepartmentAdmin = "department_admin";
        public const string DepartmentOfficer = "department_officer";
        public const string Student = "student";
    }
}
