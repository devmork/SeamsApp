namespace SeamsApp.Utilities
{
    /// <summary>
    /// Canonical Identity role names. Keep these lowercase; they are stored in AspNetRoles
    /// and used verbatim by [Authorize(Roles = ...)].
    /// </summary>
    public static class Roles
    {
        public const string Ceo = "ceo";
        public const string SchoolAdmin = "school_admin";
        public const string DepartmentAdmin = "department_admin";
        public const string Headmaster = "headmaster";
        public const string President = "president";
        public const string Officer = "officer";
        public const string Student = "student";
    }
}
