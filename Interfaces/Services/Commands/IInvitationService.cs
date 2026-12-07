using SeamsApp.Models;

namespace SeamsApp.Interfaces.Services.Commands
{
    public interface IInvitationService
    {
        /// <summary>Creates (or replaces) the school admin invitation and emails the link.</summary>
        Task IssueAsync(School school, string email);

        /// <summary>Consumes the token: creates the school admin account with the chosen password.</summary>
        Task AcceptAsync(string token, string password);

        /// <summary>Super admin re-invite: replaces any outstanding invitation for the school and emails a new link.</summary>
        Task ReissueAsync(int schoolId, string email);
    }
}
