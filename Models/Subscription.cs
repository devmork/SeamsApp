namespace SeamsApp.Models
{
    /// <summary>
    /// The billing record of one school. Status is bookkeeping the super admin maintains by hand:
    /// there is no payment provider, plan tier, amount, or scheduled expiry.
    /// </summary>
    public class Subscription
    {
        public int SubscriptionId { get; set; }
        public int SchoolId { get; set; }
        public string Status { get; set; } = SubscriptionStatuses.Active;
        public DateTime StatusChangedAt { get; set; } = DateTime.UtcNow;

        public virtual School? School { get; set; }
    }

    /// <summary>The four subscription states. "suspended" refuses login for the school's accounts.</summary>
    public static class SubscriptionStatuses
    {
        public const string Active = "active";
        public const string Trial = "trial";
        public const string PastDue = "past_due";
        public const string Suspended = "suspended";

        public static readonly string[] All = { Active, Trial, PastDue, Suspended };

        public static bool IsValid(string status) =>
            All.Contains(status, StringComparer.OrdinalIgnoreCase);
    }
}
