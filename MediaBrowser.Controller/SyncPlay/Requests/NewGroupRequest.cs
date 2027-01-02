using MediaBrowser.Model.SyncPlay;

namespace MediaBrowser.Controller.SyncPlay.Requests
{
    /// <summary>
    /// Class NewGroupRequest.
    /// </summary>
    public class NewGroupRequest : ISyncPlayRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NewGroupRequest"/> class.
        /// </summary>
        /// <param name="groupName">The name of the new group.</param>
        /// <param name="isPrivate">Whether joining requires a PIN.</param>
        /// <param name="pin">Optional PIN when private.</param>
        /// <param name="allowAllPlaybackControl">Whether all participants may control playback.</param>
        /// <param name="allowAllQueueControl">Whether all participants may edit the queue.</param>
        /// <param name="allowAllReactions">Whether all participants may send reactions.</param>
        public NewGroupRequest(
            string groupName,
            bool isPrivate = false,
            string? pin = null,
            bool allowAllPlaybackControl = true,
            bool allowAllQueueControl = true,
            bool allowAllReactions = true)
        {
            GroupName = groupName;
            IsPrivate = isPrivate;
            Pin = pin;
            AllowAllPlaybackControl = allowAllPlaybackControl;
            AllowAllQueueControl = allowAllQueueControl;
            AllowAllReactions = allowAllReactions;
        }

        /// <summary>
        /// Gets the group name.
        /// </summary>
        /// <value>The name of the new group.</value>
        public string GroupName { get; }

        /// <summary>
        /// Gets a value indicating whether joining requires a PIN.
        /// </summary>
        public bool IsPrivate { get; }

        /// <summary>
        /// Gets the optional join PIN.
        /// </summary>
        public string? Pin { get; }

        /// <summary>
        /// Gets a value indicating whether all participants may control playback.
        /// </summary>
        public bool AllowAllPlaybackControl { get; }

        /// <summary>
        /// Gets a value indicating whether all participants may edit the queue.
        /// </summary>
        public bool AllowAllQueueControl { get; }

        /// <summary>
        /// Gets a value indicating whether all participants may send reactions.
        /// </summary>
        public bool AllowAllReactions { get; }

        /// <inheritdoc />
        public RequestType Type { get; } = RequestType.NewGroup;
    }
}
