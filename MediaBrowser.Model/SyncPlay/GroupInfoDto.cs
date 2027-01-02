using System;
using System.Collections.Generic;

namespace MediaBrowser.Model.SyncPlay
{
    /// <summary>
    /// Class GroupInfoDto.
    /// </summary>
    public class GroupInfoDto
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="GroupInfoDto"/> class.
        /// </summary>
        /// <param name="groupId">The group identifier.</param>
        /// <param name="groupName">The group name.</param>
        /// <param name="state">The group state.</param>
        /// <param name="participants">The participants.</param>
        /// <param name="lastUpdatedAt">The date when this DTO has been created.</param>
        public GroupInfoDto(Guid groupId, string groupName, GroupStateType state, IReadOnlyList<string> participants, DateTime lastUpdatedAt)
            : this(groupId, groupName, state, participants, lastUpdatedAt, Guid.Empty, false, true, true, true)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="GroupInfoDto"/> class.
        /// </summary>
        /// <param name="groupId">The group identifier.</param>
        /// <param name="groupName">The group name.</param>
        /// <param name="state">The group state.</param>
        /// <param name="participants">The participants.</param>
        /// <param name="lastUpdatedAt">The date when this DTO has been created.</param>
        /// <param name="hostUserId">The user identifier of the group host.</param>
        /// <param name="isPrivate">Whether joining requires a PIN.</param>
        /// <param name="allowAllPlaybackControl">Whether all participants may control play, pause, and seek.</param>
        /// <param name="allowAllQueueControl">Whether all participants may change the video or queue.</param>
        /// <param name="allowAllReactions">Whether all participants may send reactions.</param>
        public GroupInfoDto(
            Guid groupId,
            string groupName,
            GroupStateType state,
            IReadOnlyList<string> participants,
            DateTime lastUpdatedAt,
            Guid hostUserId,
            bool isPrivate,
            bool allowAllPlaybackControl,
            bool allowAllQueueControl,
            bool allowAllReactions)
        {
            GroupId = groupId;
            GroupName = groupName;
            State = state;
            Participants = participants;
            LastUpdatedAt = lastUpdatedAt;
            HostUserId = hostUserId;
            IsPrivate = isPrivate;
            AllowAllPlaybackControl = allowAllPlaybackControl;
            AllowAllQueueControl = allowAllQueueControl;
            AllowAllReactions = allowAllReactions;
        }

        /// <summary>
        /// Gets the group identifier.
        /// </summary>
        /// <value>The group identifier.</value>
        public Guid GroupId { get; }

        /// <summary>
        /// Gets the group name.
        /// </summary>
        /// <value>The group name.</value>
        public string GroupName { get; }

        /// <summary>
        /// Gets the group state.
        /// </summary>
        /// <value>The group state.</value>
        public GroupStateType State { get; }

        /// <summary>
        /// Gets the participants.
        /// </summary>
        /// <value>The participants.</value>
        public IReadOnlyList<string> Participants { get; }

        /// <summary>
        /// Gets the date when this DTO has been created.
        /// </summary>
        /// <value>The date when this DTO has been created.</value>
        public DateTime LastUpdatedAt { get; }

        /// <summary>
        /// Gets the user identifier of the group host.
        /// </summary>
        /// <value>The host user identifier.</value>
        public Guid HostUserId { get; }

        /// <summary>
        /// Gets a value indicating whether joining requires a PIN.
        /// </summary>
        /// <value><c>true</c> if private; otherwise <c>false</c>.</value>
        public bool IsPrivate { get; }

        /// <summary>
        /// Gets a value indicating whether all participants may control play, pause, and seek.
        /// </summary>
        /// <value><c>true</c> if everyone can control playback; <c>false</c> if host only.</value>
        public bool AllowAllPlaybackControl { get; }

        /// <summary>
        /// Gets a value indicating whether all participants may change the video or queue.
        /// </summary>
        /// <value><c>true</c> if everyone can change the queue; <c>false</c> if host only.</value>
        public bool AllowAllQueueControl { get; }

        /// <summary>
        /// Gets a value indicating whether all participants may send reactions.
        /// </summary>
        /// <value><c>true</c> if everyone can react; <c>false</c> if host only.</value>
        public bool AllowAllReactions { get; }
    }
}
