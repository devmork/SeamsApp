namespace SeamsApp.Utilities
{
    /// <summary>
    /// A new or changed record points at a program or year level that is deactivated or does not exist.
    /// </summary>
    public class UnavailableReferenceException : Exception
    {
        public UnavailableReferenceException(string message) : base(message)
        {
        }
    }
}
