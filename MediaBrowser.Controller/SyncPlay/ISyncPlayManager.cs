#nullable disable

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.SyncPlay.Requests;
using MediaBrowser.Model.SyncPlay;

namespace MediaBrowser.Controller.SyncPlay
{
    /// <summary>
    /// Interface ISyncPlayManager.
    /// </summary>
    public interface ISyncPlayManager
    {
        /// <summary>
        /// Creates a new group.
        /// </summary>
        /// <param name="session">The session that's creating the group.</param>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The newly created group.</returns>
        GroupInfoDto NewGroup(SessionInfo session, NewGroupRequest request, CancellationToken cancellationToken);

        /// <summary>
        /// Whether the user is shut out of a group for a while after too many wrong PINs.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="groupId">The group.</param>
        /// <returns><c>true</c> if locked out.</returns>
        bool IsJoinLocked(SessionInfo session, Guid groupId);

        /// <summary>
        /// Adds the session to a group.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if joined or already handled without a PIN error; <c>false</c> if the PIN was invalid.</returns>
        bool JoinGroup(SessionInfo session, JoinGroupRequest request, CancellationToken cancellationToken);

        /// <summary>
        /// Updates the group settings when requested by the host.
        /// </summary>
        /// <param name="session">The requesting session.</param>
        /// <param name="groupName">Optional new group name.</param>
        /// <param name="isPrivate">Optional privacy flag.</param>
        /// <param name="pin">Optional PIN.</param>
        /// <param name="allowAllPlaybackControl">Optional playback control permission.</param>
        /// <param name="allowAllQueueControl">Optional queue edit permission.</param>
        /// <param name="allowAllReactions">Optional reaction permission.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if updated; <c>false</c> if unauthorized or invalid.</returns>
        bool UpdateGroupSettings(
            SessionInfo session,
            string groupName,
            bool? isPrivate,
            string pin,
            bool? allowAllPlaybackControl,
            bool? allowAllQueueControl,
            bool? allowAllReactions,
            CancellationToken cancellationToken);

        /// <summary>
        /// Removes the session from a group.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        void LeaveGroup(SessionInfo session, LeaveGroupRequest request, CancellationToken cancellationToken);

        /// <summary>
        /// Gets list of available groups for a session.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The request.</param>
        /// <returns>The list of available groups.</returns>
        List<GroupInfoDto> ListGroups(SessionInfo session, ListGroupsRequest request);

        /// <summary>
        /// Gets available groups for a session by id.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="groupId">The group id.</param>
        /// <returns>The groups or null.</returns>
        GroupInfoDto GetGroup(SessionInfo session, Guid groupId);

        /// <summary>
        /// Handle a request by a session in a group.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        void HandleRequest(SessionInfo session, IGroupPlaybackRequest request, CancellationToken cancellationToken);

        /// <summary>
        /// Shows a reaction to everyone in the group of a session, the sender included.
        /// </summary>
        /// <param name="session">The session that reacts.</param>
        /// <param name="emoji">One of <see cref="SyncPlayReaction.Allowed"/>.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>false</c> if the session is in no group.</returns>
        Task<bool> SendReaction(SessionInfo session, string emoji, CancellationToken cancellationToken);

        /// <summary>
        /// Checks whether a user has an active session using SyncPlay.
        /// </summary>
        /// <param name="userId">The user identifier to check.</param>
        /// <returns><c>true</c> if the user is using SyncPlay; <c>false</c> otherwise.</returns>
        bool IsUserActive(Guid userId);
    }
}
