using System;
using MediaBrowser.Model.SyncPlay;

namespace MediaBrowser.Controller.SyncPlay.Requests
{
    /// <summary>
    /// Class JoinGroupRequest.
    /// </summary>
    public class JoinGroupRequest : ISyncPlayRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="JoinGroupRequest"/> class.
        /// </summary>
        /// <param name="groupId">The identifier of the group to join.</param>
        /// <param name="pin">Optional join PIN for private groups.</param>
        public JoinGroupRequest(Guid groupId, string? pin = null)
        {
            GroupId = groupId;
            Pin = pin;
        }

        /// <summary>
        /// Gets the group identifier.
        /// </summary>
        /// <value>The identifier of the group to join.</value>
        public Guid GroupId { get; }

        /// <summary>
        /// Gets the optional join PIN.
        /// </summary>
        public string? Pin { get; }

        /// <inheritdoc />
        public RequestType Type { get; } = RequestType.JoinGroup;
    }
}
